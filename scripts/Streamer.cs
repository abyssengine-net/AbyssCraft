using System.Collections.Concurrent;
using Abyss.Core;

namespace AbyssCraft;

/// <summary>
/// Keeps the world around the player made, meshed and drawn: columns generated a ring beyond what is
/// seen, meshed once the eight around them are generated, handed to the engine a few a frame, and
/// dropped once far behind. Generating and meshing run on worker threads; everything that touches
/// the engine happens in <see cref="Step"/>, on the engine's thread.
/// </summary>
public sealed class Streamer
{
    /// <summary>How many finished columns are handed to the engine a frame, at most.</summary>
    private const int AppliedAFrame = 4;

    private readonly World _world;
    private readonly BlockAtlas _atlas;
    private readonly Terrain _terrain;
    private readonly Archetype _sectionArchetype;
    private readonly Dictionary<(int X, int Z), Loaded> _columns = [];
    private readonly ConcurrentQueue<Column> _generated = new();
    private readonly ConcurrentQueue<(Loaded Column, int Version, List<SectionMeshes> Sections)> _meshed = new();
    private readonly int _workers = Math.Max(1, Environment.ProcessorCount - 2);
    private int _busy;
    private (int X, int Z) _center = (int.MinValue, int.MinValue);
    private List<(int X, int Z)> _byDistance = [];

    /// <summary>A streamer of the world <paramref name="terrain"/> makes, drawn with <paramref name="atlas"/>.</summary>
    public Streamer(World world, BlockAtlas atlas, Terrain terrain)
    {
        _world = world;
        _atlas = atlas;
        _terrain = terrain;
        _sectionArchetype = world.CreateArchetype(world.Transform().Id, world.GlobalTransform().Id);
    }

    /// <summary>How many columns out from the player's are drawn, each way.</summary>
    public int ViewDistance { get; set; } = 8;

    /// <summary>Columns held, generated or not.</summary>
    public int Columns => _columns.Count;

    /// <summary>Sections drawn, each one to three entities.</summary>
    public int Sections { get; private set; }

    /// <summary>
    /// A frame's work: what is near <paramref name="x"/>, <paramref name="z"/> asked for, nearest
    /// first, and what workers finished handed to the engine.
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
                foreach ((int dx, int dz) in Around)
                {
                    // A neighbor meshed before this one was here drew its edge as if it were solid.
                    if (_columns.TryGetValue((column.X + dx, column.Z + dz), out Loaded? beside) && beside.Version > 0)
                    {
                        beside.Stale = true;
                    }
                }
            }

            Interlocked.Decrement(ref _busy);
        }

        Ask();
        Apply();
    }

    /// <summary>The block at a world position, air where no column is generated.</summary>
    public Block BlockAt(int x, int y, int z)
    {
        (int X, int Z) at = (FloorDiv(x, Column.Size), FloorDiv(z, Column.Size));
        return _columns.TryGetValue(at, out Loaded? loaded) && loaded.Data is Column column
            ? column[x - (at.X * Column.Size), y, z - (at.Z * Column.Size)]
            : Block.Air;
    }

    private static readonly (int X, int Z)[] Around = [(-1, -1), (0, -1), (1, -1), (-1, 0), (1, 0), (-1, 1), (0, 1), (1, 1)];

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
                    var column = new Column(at.X, at.Z);
                    _terrain.Fill(column);
                    _generated.Enqueue(column);
                });
                continue;
            }

            if (Distance(at) > ViewDistance || loaded.Data is null || loaded.Meshing || (loaded.Version > 0 && !loaded.Stale))
            {
                continue;
            }

            if (Neighbors(at) is not Column[] around)
            {
                continue;
            }

            loaded.Meshing = true;
            loaded.Stale = false;
            int version = ++loaded.Version;
            Interlocked.Increment(ref _busy);
            Task.Run(() =>
            {
                try
                {
                    _meshed.Enqueue((loaded, version, Mesher.Mesh(new Neighborhood(around), _atlas)));
                }
                catch (Exception failed)
                {
                    Log.Error($"column ({at.X}, {at.Z}) could not be meshed: {failed}");
                    _meshed.Enqueue((loaded, version, []));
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

    // Finished columns' meshes made into entities, or into the ones they had.
    private void Apply()
    {
        CommandBuffer? commands = null;
        for (int applied = 0; applied < AppliedAFrame && _meshed.TryDequeue(out var done); applied++)
        {
            Interlocked.Decrement(ref _busy);
            Loaded column = done.Column;
            column.Meshing = false;
            if (column.Dropped)
            {
                continue;
            }

            foreach (SectionMeshes section in done.Sections)
            {
                for (int layer = 0; layer < section.Layers.Length; layer++)
                {
                    commands ??= _world.CreateCommandBuffer();
                    Put(column, section.Section, layer, section.Layers[layer], commands);
                }
            }
        }

        if (commands is not null)
        {
            _world.Apply(commands);
        }
    }

    // One section's layer: its entity made, its mesh replaced, or both let go of when it has nothing.
    private void Put(Loaded column, int section, int layer, MeshBuilder? mesh, CommandBuffer commands)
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
        SpawnBatch batch = commands.Spawn(_sectionArchetype, 1);
        ulong entity = batch.Entities[0];
        batch.GetSpan<Transform>(0)[0] = Transform.Identity with
        {
            TranslationX = column.X * Column.Size,
            TranslationY = section * Column.SectionHeight,
            TranslationZ = column.Z * Column.Size,
        };
        commands.SetMesh(entity, made, _atlas.MaterialOf((BlockLayer)layer));
        drawn = new Piece(entity, made);
        Sections++;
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
            for (int i = 0; i < column.Pieces.Length; i++)
            {
                if (column.Pieces[i].Entity != 0)
                {
                    commands.Despawn(column.Pieces[i].Entity);
                    _world.Release(column.Pieces[i].Mesh);
                    column.Pieces[i] = default;
                    Sections--;
                }
            }

            _columns.Remove(at);
        }

        _world.Apply(commands);
    }

    private static int FloorDiv(int value, int by) => (int)MathF.Floor((float)value / by);

    /// <summary>A column the streamer holds: its blocks once generated, and what it draws.</summary>
    private sealed class Loaded(int x, int z)
    {
        public int X { get; } = x;

        public int Z { get; } = z;

        public Column? Data { get; set; }

        /// <summary>How many times it has been asked to be meshed: 0 for never.</summary>
        public int Version { get; set; }

        public bool Meshing { get; set; }

        /// <summary>Whether its meshes are out of date, a neighbor having arrived since.</summary>
        public bool Stale { get; set; }

        public bool Dropped { get; set; }

        /// <summary>Each section's layer's entity and mesh, section by section, three layers each.</summary>
        public Piece[] Pieces { get; } = new Piece[Column.Sections * 3];
    }

    private record struct Piece(ulong Entity, MeshId Mesh);
}
