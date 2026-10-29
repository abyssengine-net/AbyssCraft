using System.Collections.Concurrent;
using Abyss.Core;
using Abyss.Physics3D;

namespace AbyssCraft;

/// <summary>
/// Keeps the world around the player made, meshed, drawn and solid: columns generated a ring beyond
/// what is seen, meshed once the eight around them are generated, handed to the engine a few a
/// frame, and dropped once far behind. Generating and meshing run on worker threads; everything that
/// touches the engine happens in <see cref="Step"/>, on the engine's thread.
/// </summary>
/// <remarks>
/// A block changed (<see cref="SetBlock"/>) marks every section it touches — its own and those of
/// the blocks around it, whose faces and shading it changes — and each marked section is meshed
/// again once, in the frame, however many changes it had: an explosion of a hundred blocks remeshes
/// the few sections it hit. A section's own count of changes throws away what a worker meshed of it
/// before the last one.
///
/// A column changed is marked so, and saved as it is let go of, or when the world is saved; one a
/// save holds is read from it in place of being made from the seed.
/// </remarks>
public sealed class Streamer
{
    /// <summary>How many finished columns are handed to the engine a frame, at most.</summary>
    private const int AppliedAFrame = 4;

    private readonly World _world;
    private readonly BlockAtlas _atlas;
    private readonly Terrain _terrain;
    private readonly Physics3D _physics;
    private readonly WorldSave? _save;
    private readonly Archetype _sectionArchetype;
    private readonly Archetype _colliderArchetype;
    private readonly Dictionary<(int X, int Z), Loaded> _columns = [];
    private readonly ConcurrentQueue<Column> _generated = new();
    private readonly ConcurrentQueue<(Loaded Column, int[] Changes, List<SectionMeshes> Sections)> _meshed = new();
    private readonly HashSet<(Loaded Column, int Section)> _changed = [];
    private readonly List<ulong> _toHide = [];
    private readonly int _workers = Math.Max(1, Environment.ProcessorCount - 2);
    private int _busy;
    private (int X, int Z) _center = (int.MinValue, int.MinValue);
    private List<(int X, int Z)> _byDistance = [];

    /// <summary>A streamer of the world <paramref name="terrain"/> makes and <paramref name="save"/> keeps, drawn with <paramref name="atlas"/>.</summary>
    public Streamer(World world, BlockAtlas atlas, Terrain terrain, Physics3D physics, WorldSave? save)
    {
        _save = save;
        _world = world;
        _atlas = atlas;
        _terrain = terrain;
        _physics = physics;
        _sectionArchetype = world.CreateArchetype(world.Transform().Id, world.GlobalTransform().Id);
        _colliderArchetype = world.CreateArchetype(world.Transform().Id, world.GlobalTransform().Id, world.Component<MeshCollider3D>().Id);
    }

    /// <summary>The world's terrain.</summary>
    public Terrain Terrain => _terrain;

    /// <summary>How many columns out from the player's are drawn, each way.</summary>
    public int ViewDistance { get; set; } = 8;

    /// <summary>Columns held, generated or not.</summary>
    public int Columns => _columns.Count;

    /// <summary>Sections drawn, each one to three entities.</summary>
    public int Sections { get; private set; }

    /// <summary>
    /// A frame's work: what is near <paramref name="x"/>, <paramref name="z"/> asked for, nearest
    /// first; sections changed meshed again; and what workers finished handed to the engine.
    /// </summary>
    public void Step(float x, float z)
    {
        (int X, int Z) center = (FloorDiv((int)MathF.Floor(x), Column.Size), FloorDiv((int)MathF.Floor(z), Column.Size));
        if (center != _center)
        {
            _center = center;
            Order();
            DropFar();
        }

        while (_generated.TryDequeue(out Column? column))
        {
            if (_columns.TryGetValue((column.X, column.Z), out Loaded? loaded))
            {
                loaded.Data = column;
            }

            Interlocked.Decrement(ref _busy);
        }

        Ask();

        CommandBuffer commands = _world.CreateCommandBuffer();
        bool any = Remesh(commands);
        any |= Apply(commands);
        if (any)
        {
            _world.Apply(commands);
            foreach (ulong entity in _toHide)
            {
                _world.SetVisibility(entity, EntityVisibility.Hidden);
            }

            _toHide.Clear();
        }
    }

    /// <summary>The block at a world position, air where no column is generated.</summary>
    public Block BlockAt(int x, int y, int z)
    {
        (int X, int Z) at = (FloorDiv(x, Column.Size), FloorDiv(z, Column.Size));
        return _columns.TryGetValue(at, out Loaded? loaded) && loaded.Data is Column column
            ? column[x - (at.X * Column.Size), y, z - (at.Z * Column.Size)]
            : Block.Air;
    }

    /// <summary>The highest block that is not air at a world column, or -1 where none is generated.</summary>
    public int TopAt(int x, int z)
    {
        (int X, int Z) at = (FloorDiv(x, Column.Size), FloorDiv(z, Column.Size));
        return _columns.TryGetValue(at, out Loaded? loaded) && loaded.Data is Column column
            ? column.Top(x - (at.X * Column.Size), z - (at.Z * Column.Size))
            : -1;
    }

    /// <summary>Whether the column at a world position is generated: its blocks there to walk among.</summary>
    public bool Made(float x, float z)
    {
        (int X, int Z) at = (FloorDiv((int)MathF.Floor(x), Column.Size), FloorDiv((int)MathF.Floor(z), Column.Size));
        return _columns.TryGetValue(at, out Loaded? loaded) && loaded.Data is not null;
    }

    /// <summary>Whether the column at a world position is generated and its colliders are in place: somewhere to stand.</summary>
    public bool Solid(float x, float z)
    {
        (int X, int Z) at = (FloorDiv((int)MathF.Floor(x), Column.Size), FloorDiv((int)MathF.Floor(z), Column.Size));
        return _columns.TryGetValue(at, out Loaded? loaded) && loaded.Collides;
    }

    /// <summary>
    /// Changes the block at a world position, the sections it shows in marked to be meshed again
    /// this frame; false where no column is generated there, or above or below the world.
    /// </summary>
    public bool SetBlock(int x, int y, int z, Block block)
    {
        if ((uint)y >= Column.Height)
        {
            return false;
        }

        (int X, int Z) at = (FloorDiv(x, Column.Size), FloorDiv(z, Column.Size));
        if (!_columns.TryGetValue(at, out Loaded? loaded) || loaded.Data is not Column column)
        {
            return false;
        }

        column[x - (at.X * Column.Size), y, z - (at.Z * Column.Size)] = block;
        loaded.Edited = true;

        // Every section holding a block beside this one, diagonals too: their faces and their
        // corners' shading may change with it.
        for (int dz = -1; dz <= 1; dz++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                (int X, int Z) beside = (FloorDiv(x + dx, Column.Size), FloorDiv(z + dz, Column.Size));
                if (!_columns.TryGetValue(beside, out Loaded? near) || near.Version == 0)
                {
                    continue;
                }

                for (int dy = -1; dy <= 1; dy++)
                {
                    if ((uint)(y + dy) < Column.Height)
                    {
                        _changed.Add((near, (y + dy) / Column.SectionHeight));
                    }
                }
            }
        }

        return true;
    }

    // Every column within the view distance and a ring more, nearest the center first.
    private void Order()
    {
        int reach = ViewDistance + 1;
        _byDistance = [];
        for (int dz = -reach; dz <= reach; dz++)
        {
            for (int dx = -reach; dx <= reach; dx++)
            {
                _byDistance.Add((_center.X + dx, _center.Z + dz));
            }
        }

        _byDistance.Sort((a, b) => Distance(a).CompareTo(Distance(b)));
    }

    private int Distance((int X, int Z) column) => Math.Max(Math.Abs(column.X - _center.X), Math.Abs(column.Z - _center.Z));

    // Workers handed generating and meshing, nearest first, as many as there are workers.
    private void Ask()
    {
        foreach ((int X, int Z) at in _byDistance)
        {
            if (Volatile.Read(ref _busy) >= _workers)
            {
                return;
            }

            if (!_columns.TryGetValue(at, out Loaded? loaded))
            {
                _columns[at] = new Loaded(at.X, at.Z);
                Interlocked.Increment(ref _busy);
                Task.Run(() =>
                {
                    Column? column = _save?.ReadColumn(at.X, at.Z);
                    if (column is null)
                    {
                        column = new Column(at.X, at.Z);
                        _terrain.Fill(column);
                    }

                    _generated.Enqueue(column);
                });
                continue;
            }

            if (Distance(at) > ViewDistance || loaded.Data is null || loaded.Meshing || loaded.Version > 0)
            {
                continue;
            }

            if (Neighbors(at) is not Column[] around)
            {
                continue;
            }

            loaded.Meshing = true;
            loaded.Version++;
            int[] changes = (int[])loaded.Changes.Clone();
            Interlocked.Increment(ref _busy);
            Task.Run(() =>
            {
                try
                {
                    _meshed.Enqueue((loaded, changes, Mesher.Mesh(new Neighborhood(around), _atlas)));
                }
                catch (Exception failed)
                {
                    Log.Error($"column ({at.X}, {at.Z}) could not be meshed: {failed}");
                    _meshed.Enqueue((loaded, changes, []));
                }
            });
        }
    }

    // The column and its eight neighbors, each generated, or null while one is not.
    private Column[]? Neighbors((int X, int Z) at)
    {
        var around = new Column[9];
        for (int dz = -1; dz <= 1; dz++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                if (!_columns.TryGetValue((at.X + dx, at.Z + dz), out Loaded? beside) || beside.Data is not Column data)
                {
                    return null;
                }

                around[((dz + 1) * 3) + dx + 1] = data;
            }
        }

        return around;
    }

    // Each section changed meshed again here and now, on the engine's thread: one section is well
    // under a millisecond, and the change shows the frame it was made.
    private bool Remesh(CommandBuffer commands)
    {
        if (_changed.Count == 0)
        {
            return false;
        }

        foreach ((Loaded column, int section) in _changed)
        {
            if (column.Dropped || Neighbors((column.X, column.Z)) is not Column[] around)
            {
                continue;
            }

            column.Changes[section]++;
            Put(column, Mesher.MeshSection(new Neighborhood(around), _atlas, section), commands);
        }

        _changed.Clear();
        return true;
    }

    // Finished columns' meshes made into entities, or into the ones they had; a section changed
    // since its column was handed to a worker is left as the change made it.
    private bool Apply(CommandBuffer commands)
    {
        bool any = false;
        for (int applied = 0; applied < AppliedAFrame && _meshed.TryDequeue(out var done); applied++)
        {
            Interlocked.Decrement(ref _busy);
            Loaded column = done.Column;
            column.Meshing = false;
            foreach (SectionMeshes section in done.Sections)
            {
                if (column.Dropped || column.Changes[section.Section] != done.Changes[section.Section])
                {
                    section.Shape?.Dispose();
                    continue;
                }

                Put(column, section, commands);
                any = true;
            }

            column.Collides = !column.Dropped;
        }

        return any;
    }

    // One section's meshes: each layer's entity made, its mesh replaced, or both let go of when it
    // has nothing; and its collider likewise.
    private void Put(Loaded column, SectionMeshes meshes, CommandBuffer commands)
    {
        for (int layer = 0; layer < meshes.Layers.Length; layer++)
        {
            Draw(column, meshes.Section, layer, meshes.Layers[layer], commands);
        }

        ref Piece collider = ref column.Colliders[meshes.Section];
        if (meshes.Collision is null || meshes.Shape is null)
        {
            meshes.Shape?.Dispose();
            if (collider.Entity != 0)
            {
                commands.Despawn(collider.Entity);
                _world.Release(collider.Mesh);
                collider = default;
            }

            return;
        }

        if (collider.Entity != 0)
        {
            _physics.UpdateMesh(collider.Mesh, meshes.Collision.Data, meshes.Shape);
            return;
        }

        MeshId made = _physics.CreateMesh(meshes.Collision.Data, meshes.Shape);
        ulong entity = Spawn(_colliderArchetype, column, meshes.Section, commands);
        commands.SetMesh(entity, made, _atlas.Solid);
        _toHide.Add(entity);
        collider = new Piece(entity, made);
    }

    private void Draw(Loaded column, int section, int layer, MeshBuilder? mesh, CommandBuffer commands)
    {
        ref Piece drawn = ref column.Pieces[(section * 3) + layer];
        if (mesh is null)
        {
            if (drawn.Entity != 0)
            {
                commands.Despawn(drawn.Entity);
                _world.Release(drawn.Mesh);
                drawn = default;
                Sections--;
            }

            return;
        }

        if (drawn.Entity != 0)
        {
            _world.UpdateMesh(drawn.Mesh, mesh.Data);
            return;
        }

        MeshId made = _world.CreateMesh(mesh.Data);
        ulong entity = Spawn(_sectionArchetype, column, section, commands);
        commands.SetMesh(entity, made, _atlas.MaterialOf((BlockLayer)layer));
        drawn = new Piece(entity, made);
        Sections++;
    }

    // An entity at a section's corner.
    private static ulong Spawn(Archetype archetype, Loaded column, int section, CommandBuffer commands)
    {
        SpawnBatch batch = commands.Spawn(archetype, 1);
        batch.GetSpan<Transform>(0)[0] = Transform.Identity with
        {
            TranslationX = column.X * Column.Size,
            TranslationY = section * Column.SectionHeight,
            TranslationZ = column.Z * Column.Size,
        };
        return batch.Entities[0];
    }

    // Columns more than two past the view distance let go of, their entities and meshes with them.
    private void DropFar()
    {
        int keep = ViewDistance + 2;
        List<(int X, int Z)> far = [.. _columns.Keys.Where(at => Distance(at) > keep)];
        if (far.Count == 0)
        {
            return;
        }

        CommandBuffer commands = _world.CreateCommandBuffer();
        foreach ((int X, int Z) at in far)
        {
            Loaded column = _columns[at];
            column.Dropped = true;
            if (column.Edited && column.Data is Column data)
            {
                _save?.WriteColumn(data);
            }

            foreach (Piece[] pieces in new[] { column.Pieces, column.Colliders })
            {
                for (int i = 0; i < pieces.Length; i++)
                {
                    if (pieces[i].Entity != 0)
                    {
                        commands.Despawn(pieces[i].Entity);
                        _world.Release(pieces[i].Mesh);
                        pieces[i] = default;
                    }
                }
            }

            _columns.Remove(at);
        }

        Sections = _columns.Values.Sum(column => column.Pieces.Count(piece => piece.Entity != 0));
        _world.Apply(commands);
    }

    /// <summary>Saves every column changed since it was last saved: how many.</summary>
    public int SaveEdited()
    {
        int saved = 0;
        foreach (Loaded column in _columns.Values)
        {
            if (column.Edited && column.Data is Column data && _save is not null)
            {
                _save.WriteColumn(data);
                column.Edited = false;
                saved++;
            }
        }

        return saved;
    }

    /// <summary>Lets go of the whole world: every entity it drew despawned and every mesh released; what workers still make is let go of as it comes.</summary>
    public void Dispose()
    {
        CommandBuffer commands = _world.CreateCommandBuffer();
        foreach (Loaded column in _columns.Values)
        {
            column.Dropped = true;
            foreach (Piece[] pieces in new[] { column.Pieces, column.Colliders })
            {
                for (int i = 0; i < pieces.Length; i++)
                {
                    if (pieces[i].Entity != 0)
                    {
                        commands.Despawn(pieces[i].Entity);
                        _world.Release(pieces[i].Mesh);
                        pieces[i] = default;
                    }
                }
            }
        }

        _world.Apply(commands);
        _columns.Clear();
        _changed.Clear();
        Sections = 0;
    }

    private static int FloorDiv(int value, int by) => (int)MathF.Floor((float)value / by);

    /// <summary>A column the streamer holds: its blocks once generated, and what it draws.</summary>
    private sealed class Loaded(int x, int z)
    {
        public int X { get; } = x;

        public int Z { get; } = z;

        public Column? Data { get; set; }

        /// <summary>How many times it has been handed to a worker to mesh: 0 for never.</summary>
        public int Version { get; set; }

        public bool Meshing { get; set; }

        /// <summary>Whether its colliders are in place: what the player waits for to stand on it.</summary>
        public bool Collides { get; set; }

        public bool Dropped { get; set; }

        /// <summary>Whether a block of it changed since it was made or last saved.</summary>
        public bool Edited { get; set; }

        /// <summary>How many times each section has been changed and meshed again here.</summary>
        public int[] Changes { get; } = new int[Column.Sections];

        /// <summary>Each section's layer's entity and mesh, section by section, three layers each.</summary>
        public Piece[] Pieces { get; } = new Piece[Column.Sections * 3];

        /// <summary>Each section's collider's entity and mesh.</summary>
        public Piece[] Colliders { get; } = new Piece[Column.Sections];
    }

    private record struct Piece(ulong Entity, MeshId Mesh);
}
