using System.Collections.Concurrent;
using System.Diagnostics;
using System.Numerics;
using Abyss.Core;
using Abyss.Physics3D;

namespace AbyssCraft;

/// <summary>
/// Keeps the world around the player made, meshed and drawn: columns generated a ring beyond what is
/// seen, meshed once the eight around them are generated, handed to the engine a few a frame, and
/// dropped once far behind. The columns round the player's are solid too, with a collider a section
/// for what the physics engine moves there; the player walks the blocks themselves. Generating,
/// meshing and colliders' shapes run on worker threads; everything that touches the engine happens
/// in <see cref="Step"/>, on the engine's thread.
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

    /// <summary>How many columns out from the player's have colliders, each way.</summary>
    private const int Near = 1;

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
    private readonly ConcurrentQueue<(Loaded Column, int Job, int[] Changes, List<SectionShape> Sections)> _shaped = new();
    private readonly HashSet<(Loaded Column, int Section)> _changed = [];

    // The sea's changes, meshed a frame's share at a time (Remesh): each section once, whether its
    // collider is made again too, and the order they came in.
    private readonly Dictionary<(Loaded Column, int Section), bool> _later = [];
    private readonly Queue<(Loaded Column, int Section)> _laterOrder = new();
    private readonly MeshScratch _scratch = new();
    private readonly Column[] _around = new Column[9];

    // How long a frame meshes the sea's sections for, at least one: two milliseconds of a 60 fps
    // frame's sixteen, a few sections, which keeps up with a flood front of dozens a quarter second.
    private static readonly TimeSpan LaterShare = TimeSpan.FromMilliseconds(2);
    private readonly List<ulong> _toHide = [];
    private readonly Sight _sight = new();
    private readonly int _workers = Math.Max(1, Environment.ProcessorCount - 2);
    private int _busy;
    private (int X, int Z) _center = (int.MinValue, int.MinValue);
    private List<(int X, int Z)> _byDistance = [];
    private (int X, int Y, int Z) _eyeSection;
    private bool _seen;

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

    /// <summary>Of <see cref="Sections"/>' entities, how many are hidden as the eye cannot see into them.</summary>
    public int Unseen { get; private set; }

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
            _seen = false;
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
        any |= Shape(commands);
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

    /// <summary>
    /// Shows the sections the eye at <paramref name="eye"/> can see into and hides the rest (see
    /// <see cref="Sight"/>), searched again as the eye goes into another section or the sections
    /// drawn change. Each column's roof (<see cref="Column.Roof"/>) is shown wherever the eye is: a
    /// section not drawn casts no shadow, and without the ground over it a cave is in the sun.
    /// </summary>
    public void See(Vector3 eye)
    {
        (int X, int Y, int Z) here = (FloorDiv((int)MathF.Floor(eye.X), Column.Size), (int)MathF.Floor(eye.Y / Column.SectionHeight), FloorDiv((int)MathF.Floor(eye.Z), Column.Size));
        if (_seen && here == _eyeSection)
        {
            return;
        }

        (_seen, _eyeSection) = (true, here);
        _sight.Look(eye, _center, ViewDistance + 2, (x, z) => _columns.TryGetValue((x, z), out Loaded? loaded) ? loaded.Openings : null);
        Unseen = 0;
        foreach (Loaded column in _columns.Values)
        {
            for (int at = 0; at < column.Pieces.Length; at++)
            {
                ref Piece piece = ref column.Pieces[at];
                int section = at / Blocks.Layers;
                bool sees = _sight.Sees(column.X, column.Z, section)
                    || (column.Data is Column data && section >= data.Roof.Low && section <= data.Roof.High);
                if (piece.Entity != 0 && piece.Hidden == sees)
                {
                    _world.SetVisibility(piece.Entity, sees ? EntityVisibility.Inherited : EntityVisibility.Hidden);
                    piece.Hidden = !sees;
                }

                Unseen += piece.Entity != 0 && piece.Hidden ? 1 : 0;
            }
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

    /// <summary>
    /// How much of the sky's light reaches the block at a world position, as the blocks are shaded:
    /// all of it above where the sky reaches down to, a sixth less a block below, never less than
    /// <see cref="SectionLight.Darkest"/>; all of it where no column is generated.
    /// </summary>
    public float SkyLightAt(int x, int y, int z)
    {
        (int X, int Z) at = (FloorDiv(x, Column.Size), FloorDiv(z, Column.Size));
        if (!_columns.TryGetValue(at, out Loaded? loaded) || loaded.Data is not Column column)
        {
            return 1f;
        }

        int sky = column.SkyAt(x - (at.X * Column.Size), z - (at.Z * Column.Size));
        return y > sky ? 1f : MathF.Max(SectionLight.Darkest, 1f - ((sky - y) / 6f));
    }

    /// <summary>
    /// How much light there is at (x, y, z): the sky's as it reaches down (<see cref="SkyLightAt"/>),
    /// and the lamps' as its section was last lit; all the sky and no lamp where nothing is made.
    /// </summary>
    public Light LightAt(int x, int y, int z)
    {
        float sky = SkyLightAt(x, y, z);
        (int X, int Z) at = (FloorDiv(x, Column.Size), FloorDiv(z, Column.Size));
        if ((uint)y >= Column.Height || !_columns.TryGetValue(at, out Loaded? loaded) || loaded.Lamps[y / Column.SectionHeight] is not byte[] lamps)
        {
            return new Light(sky, 0f, 0f);
        }

        int cell = ((((y % Column.SectionHeight) * Column.Size) + (z - (at.Z * Column.Size))) * Column.Size) + x - (at.X * Column.Size);
        return new Light(sky, (lamps[cell] >> 4) / (float)Blocks.Brightest, (lamps[cell] & 15) / (float)Blocks.Brightest);
    }

    /// <summary>
    /// The light round (x, y, z) at its brightest, its own and the six cells' beside it: for a block
    /// just broken, whose cell was solid, and so unlit, when its section was last lit.
    /// </summary>
    public Light LightAround(int x, int y, int z)
    {
        Light light = LightAt(x, y, z);
        foreach ((int dx, int dy, int dz) in Beside)
        {
            light = light.Max(LightAt(x + dx, y + dy, z + dz));
        }

        return light;
    }

    private static readonly (int X, int Y, int Z)[] Beside = [(1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1)];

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

    /// <summary>
    /// Changes the block at a world position, the sections it shows in marked to be meshed again
    /// this frame, or where <paramref name="now"/> is false in the frames after, a few a frame, as the
    /// sea's are; false where no column is generated there, or above or below the world.
    /// </summary>
    public bool SetBlock(int x, int y, int z, Block block, bool now = true)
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

        Block was = column[x - (at.X * Column.Size), y, z - (at.Z * Column.Size)];
        column[x - (at.X * Column.Size), y, z - (at.Z * Column.Size)] = block;

        // A collider is made of solid blocks alone: water flooding air leaves it as it was.
        bool shapes = Blocks.Of(was).Solid != Blocks.Of(block).Solid;
        loaded.Edited = true;
        (int skyWas, int skyNow) = column.SkyChanged(x - (at.X * Column.Size), y, z - (at.Z * Column.Size));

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
                        Mark(near, (y + dy) / Column.SectionHeight, now, shapes);
                    }
                }
            }
        }

        // A lamp put down or taken away, or where a lamp's light may reach, a block it stops at put or
        // taken: the lamps' light changed as far round as it goes. It stops at opaque blocks alone, so
        // one of those for another, or air for water, leaves it as it was.
        if (Blocks.Shines(was) || Blocks.Shines(block) || (Blocks.Of(was).Opaque != Blocks.Of(block).Opaque && LampsNear(x, y, z)))
        {
            int reach = Blocks.Brightest + 1;
            for (int cz = FloorDiv(z - reach, Column.Size); cz <= FloorDiv(z + reach, Column.Size); cz++)
            {
                for (int cx = FloorDiv(x - reach, Column.Size); cx <= FloorDiv(x + reach, Column.Size); cx++)
                {
                    if (_columns.TryGetValue((cx, cz), out Loaded? near) && near.Version != 0)
                    {
                        for (int section = Math.Max(0, y - reach) / Column.SectionHeight; section <= Math.Min(Column.Height - 1, y + reach) / Column.SectionHeight; section++)
                        {
                            Mark(near, section, now, shape: false);
                        }
                    }
                }
            }
        }

        // Where the sky reaches down to moved: the light under it changed as deep as it fades, and as
        // far beside it as it spreads; and the roof may have, which is always drawn.
        if (skyWas != skyNow)
        {
            _seen = false;
            int from = Math.Max(0, Math.Min(skyWas, skyNow) - 7), to = Math.Min(Column.Height - 1, Math.Max(skyWas, skyNow) + 1);
            for (int dz = -2; dz <= 2; dz++)
            {
                for (int dx = -2; dx <= 2; dx++)
                {
                    (int X, int Z) beside = (FloorDiv(x + dx, Column.Size), FloorDiv(z + dz, Column.Size));
                    if (_columns.TryGetValue(beside, out Loaded? near) && near.Version != 0)
                    {
                        for (int section = from / Column.SectionHeight; section <= to / Column.SectionHeight; section++)
                        {
                            Mark(near, section, now, shape: false);
                        }
                    }
                }
            }
        }

        return true;
    }

    /// <summary>
    /// Takes away what the block at (x, y, z), gone, held up — a plant, a torch or a door standing on
    /// it, a torch or a ladder on its side (<see cref="Blocks.HolderOf"/>) — and what those held up in
    /// turn, a door's upper half on its lower, and adds each to <paramref name="fell"/> with what it
    /// was, for its drop.
    /// </summary>
    public void LetFall(int x, int y, int z, List<(int X, int Y, int Z, Block Block)> fell)
    {
        int from = fell.Count;
        Fall(x, y, z, fell);
        for (int i = from; i < fell.Count; i++)
        {
            Fall(fell[i].X, fell[i].Y, fell[i].Z, fell);
        }
    }

    // What the block at (x, y, z), gone, held up itself, taken away.
    private void Fall(int x, int y, int z, List<(int X, int Y, int Z, Block Block)> fell)
    {
        foreach ((int dx, int dy, int dz) in Held)
        {
            Block there = BlockAt(x + dx, y + dy, z + dz);
            if (Blocks.HolderOf(there) is { } holder && holder == (-dx, -dy, -dz) && SetBlock(x + dx, y + dy, z + dz, Block.Air))
            {
                fell.Add((x + dx, y + dy, z + dz, there));
            }
        }
    }

    // Where what a block holds up can be: on it, and on its four sides.
    private static readonly (int X, int Y, int Z)[] Held = [(0, 1, 0), (1, 0, 0), (-1, 0, 0), (0, 0, 1), (0, 0, -1)];

    // Whether a lamp is near enough to (x, y, z) for its light to reach it or a block beside it: one
    // fewer steps away, block to block, than the brightest light goes, as light loses a level a step.
    private bool LampsNear(int x, int y, int z)
    {
        (int X, int Z) middle = (FloorDiv(x, Column.Size), FloorDiv(z, Column.Size));
        int low = Math.Max(0, y - Blocks.Brightest) / Column.SectionHeight, high = Math.Min(Column.Height - 1, y + Blocks.Brightest) / Column.SectionHeight;
        for (int dz = -1; dz <= 1; dz++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                if (!_columns.TryGetValue((middle.X + dx, middle.Z + dz), out Loaded? near) || near.Data is not Column column)
                {
                    continue;
                }

                for (int section = low; section <= high; section++)
                {
                    foreach (int at in column.LampsIn(section))
                    {
                        int lx = (column.X * Column.Size) + (at % Column.Size), lz = (column.Z * Column.Size) + (at / Column.Size % Column.Size), ly = at / (Column.Size * Column.Size);
                        if (Math.Abs(lx - x) + Math.Abs(ly - y) + Math.Abs(lz - z) <= Blocks.Brightest + 1)
                        {
                            return true;
                        }
                    }
                }
            }
        }

        return false;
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

                    column.FindSky();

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

    // A section to mesh again: this frame, or among the sea's, its collider too where `shape`.
    private void Mark(Loaded column, int section, bool now, bool shape)
    {
        if (now)
        {
            _changed.Add((column, section));
        }
        else if (_later.TryGetValue((column, section), out bool shaped))
        {
            _later[(column, section)] = shaped || shape;
        }
        else
        {
            _later[(column, section)] = shape;
            _laterOrder.Enqueue((column, section));
        }
    }

    // The column and its eight neighbors, each generated, or null while one is not; in `into`, where
    // given, rather than a new array.
    private Column[]? Neighbors((int X, int Z) at, Column[]? into = null)
    {
        Column[] around = into ?? new Column[9];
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
    // under a millisecond, and the change shows the frame it was made. Then the sea's, oldest first,
    // until this frame's share of time is spent: a flood front meshes dozens of sections a step, and
    // all of them in one frame was a frame that long. The sea moves a quarter of a second apart, so
    // what waits a frame or two for its turn is not seen to.
    private bool Remesh(CommandBuffer commands)
    {
        if (_changed.Count == 0 && _laterOrder.Count == 0)
        {
            return false;
        }

        foreach ((Loaded column, int section) in _changed)
        {
            _later.Remove((column, section));
            Redraw(column, section, collides: true, commands);
        }

        _changed.Clear();

        long start = Stopwatch.GetTimestamp();
        while (_laterOrder.TryDequeue(out (Loaded Column, int Section) next))
        {
            // Gone already where a change of the player's meshed it this frame.
            if (!_later.Remove(next, out bool shapes))
            {
                continue;
            }

            Redraw(next.Column, next.Section, shapes, commands);
            if (Stopwatch.GetElapsedTime(start) >= LaterShare)
            {
                break;
            }
        }

        return true;
    }

    // One section meshed again, in the kept scratch, and drawn; its collider made again too where
    // `collides` and its column has colliders.
    private void Redraw(Loaded column, int section, bool collides, CommandBuffer commands)
    {
        if (column.Dropped || Neighbors((column.X, column.Z), _around) is not Column[] around)
        {
            return;
        }

        column.Changes[section]++;
        var neighborhood = new Neighborhood(around);
        Put(column, Mesher.MeshSection(neighborhood, _atlas, section, _scratch), commands);
        if (collides && column.Collides)
        {
            Collide(column, Mesher.Shape(neighborhood, section, _scratch), commands);
        }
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
                    continue;
                }

                Put(column, section, commands);
                any = true;
            }
        }

        return any;
    }

    // One section's meshes: each layer's entity made, its mesh replaced, or both let go of when it
    // has nothing.
    private void Put(Loaded column, SectionMeshes meshes, CommandBuffer commands)
    {
        column.Lamps[meshes.Section] = meshes.Lamps;
        if (column.Openings[meshes.Section] != meshes.Openings)
        {
            column.Openings[meshes.Section] = meshes.Openings;
            _seen = false;
        }

        for (int layer = 0; layer < meshes.Layers.Length; layer++)
        {
            Draw(column, meshes.Section, layer, meshes.Layers[layer], commands);
        }
    }

    // Colliders for the columns round the player's: a worker asked to shape each column come near,
    // what workers finished made into colliders, and those of each column gone two past let go of.
    private bool Shape(CommandBuffer commands)
    {
        bool any = false;
        for (int dz = -Near; dz <= Near; dz++)
        {
            for (int dx = -Near; dx <= Near; dx++)
            {
                (int X, int Z) at = (_center.X + dx, _center.Z + dz);
                if (!_columns.TryGetValue(at, out Loaded? loaded) || loaded.Collides || Neighbors(at) is not Column[] around)
                {
                    continue;
                }

                // Wanted from now: a section changed before the worker is done is shaped as it is meshed again.
                loaded.Collides = true;
                int job = ++loaded.ShapeJob;
                int[] changes = (int[])loaded.Changes.Clone();
                Interlocked.Increment(ref _busy);
                Task.Run(() =>
                {
                    var shapes = new List<SectionShape>(Column.Sections);
                    try
                    {
                        var neighborhood = new Neighborhood(around);
                        for (int section = 0; section < Column.Sections; section++)
                        {
                            shapes.Add(Mesher.Shape(neighborhood, section));
                        }
                    }
                    catch (Exception failed)
                    {
                        Log.Error($"column ({at.X}, {at.Z}) could not be shaped: {failed}");
                    }

                    _shaped.Enqueue((loaded, job, changes, shapes));
                });
            }
        }

        while (_shaped.TryDequeue(out var done))
        {
            Interlocked.Decrement(ref _busy);
            foreach (SectionShape shape in done.Sections)
            {
                if (done.Column.Dropped || done.Job != done.Column.ShapeJob || done.Column.Changes[shape.Section] != done.Changes[shape.Section])
                {
                    shape.Shape?.Dispose();
                    continue;
                }

                Collide(done.Column, shape, commands);
                any = true;
            }
        }

        foreach (Loaded column in _columns.Values)
        {
            if (!column.Collides || Distance((column.X, column.Z)) <= Near + 1)
            {
                continue;
            }

            column.Collides = false;
            column.ShapeJob++;
            for (int section = 0; section < Column.Sections; section++)
            {
                ref Piece collider = ref column.Colliders[section];
                if (collider.Entity != 0)
                {
                    commands.Despawn(collider.Entity);
                    _world.Release(collider.Mesh);
                    collider = default;
                    any = true;
                }
            }
        }

        return any;
    }

    // One section's collider made, its mesh replaced, or both let go of when it has nothing solid.
    private void Collide(Loaded column, SectionShape meshes, CommandBuffer commands)
    {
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
        ref Piece drawn = ref column.Pieces[(section * Blocks.Layers) + layer];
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
        _seen = false;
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
        _later.Clear();
        _laterOrder.Clear();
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

        /// <summary>Whether it is near enough the player for colliders: made, or being made.</summary>
        public bool Collides { get; set; }

        /// <summary>Which asking for its colliders is the one wanted: one a worker finishes after another, or after they were let go of, is thrown away.</summary>
        public int ShapeJob { get; set; }

        public bool Dropped { get; set; }

        /// <summary>Whether a block of it changed since it was made or last saved.</summary>
        public bool Edited { get; set; }

        /// <summary>How many times each section has been changed and meshed again here.</summary>
        public int[] Changes { get; } = new int[Column.Sections];

        /// <summary>Each section's layer's entity and mesh, section by section, a layer each of <see cref="Blocks.Layers"/>.</summary>
        public Piece[] Pieces { get; } = new Piece[Column.Sections * Blocks.Layers];

        /// <summary>Each section's lamps' light as it was last meshed: see <see cref="SectionLight.Lamps"/>.</summary>
        public byte[]?[] Lamps { get; } = new byte[]?[Column.Sections];

        /// <summary>Which of each section's faces lead to which through it, all of them until it is meshed.</summary>
        public ulong[] Openings { get; } = Enumerable.Repeat(AbyssCraft.Openings.All, Column.Sections).ToArray();

        /// <summary>Each section's collider's entity and mesh.</summary>
        public Piece[] Colliders { get; } = new Piece[Column.Sections];
    }

    // An entity and its mesh; hidden where the eye cannot see into its section.
    private record struct Piece(ulong Entity, MeshId Mesh, bool Hidden = false);
}
