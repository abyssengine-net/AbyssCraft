using System.Numerics;
using System.Runtime.Intrinsics;
using Abyss.Core;

namespace AbyssCraft;

/// <summary>
/// Doors: two blocks tall, a panel three sixteenths thick along the far side of its cell, put down
/// facing the way the player looks, its hinge on their left. Use opens one and shuts it, the panel
/// swinging a quarter turn about its hinge into the cell over a quarter second, easing in and out,
/// the latch knocking and the hinge creaking as it opens and a thud as it shuts.
/// </summary>
/// <remarks>
/// <para>
/// Its two blocks (<see cref="Block.Door"/>, <see cref="Block.DoorTop"/>) are what the columns keep
/// and what is broken; which way it faces and whether it is open are kept here and saved with the
/// world. The panel is drawn not with the blocks but as an entity of its own, turned about the
/// hinge, its window cut out, and lit by the light in its cell as an item lying there is.
/// </para>
/// <para>
/// The player bumps into the panel where it is, shut or open (<see cref="BoxAt"/>), and walks
/// through the rest of the cell. A door whose half has gone — broken, blown away — goes whole.
/// </para>
/// </remarks>
public static class Doors
{
    /// <summary>How thick a door is, in meters.</summary>
    public const float Thick = 3f / 16f;

    /// <summary>Seconds a door takes to swing open or shut.</summary>
    public const float Swing = 0.25f;

    private static readonly Dictionary<(int X, int Y, int Z), Door> s_doors = [];

    // Each door's cells and the box its panel fills, shut or open: what the player's steps, which may
    // run beside the frame, read, made again whole as a door changes and never changed in place.
    private static Dictionary<(int X, int Y, int Z), Box> s_boxes = [];

    private static MeshId s_panel;
    private static Archetype? s_archetype;
    private static BlockAtlas? s_atlas;

    /// <summary>The doors, as a save keeps them.</summary>
    public static IReadOnlyList<DoorState> Saved =>
        [.. s_doors.Values.Select(door => new DoorState(door.X, door.Y, door.Z, door.Facing.X, door.Facing.Z, door.Open))];

    /// <summary>Makes the panel every door is drawn as, out of the atlas, and forgets every door: as the game starts.</summary>
    public static void Start(World world, BlockAtlas atlas)
    {
        // As a game on its own starts, whatever the editor's last play left here.
        s_doors.Clear();
        Publish();
        s_atlas = atlas;
        s_archetype = world.CreateArchetype(world.Transform().Id, world.GlobalTransform().Id);
        s_panel = world.CreateMesh(Panel(atlas).Data);
    }

    /// <summary>
    /// Puts a door at (x, y, z) and the block above, shut, facing along (fx, fz) the way the player
    /// looked; false, and nothing changed, where its blocks cannot both be set.
    /// </summary>
    public static bool Place(Streamer streamer, int x, int y, int z, (int X, int Z) facing)
    {
        if (!streamer.SetBlock(x, y, z, Block.Door))
        {
            return false;
        }

        if (!streamer.SetBlock(x, y + 1, z, Block.DoorTop))
        {
            streamer.SetBlock(x, y, z, Block.Air);
            return false;
        }

        s_doors[(x, y, z)] = new Door(x, y, z, facing, open: false);
        Publish();
        return true;
    }

    /// <summary>Opens the door one of whose halves is at (x, y, z), or shuts it, heard; false where no door is.</summary>
    public static bool Toggle(World world, Streamer streamer, int x, int y, int z)
    {
        int bottom = streamer.BlockAt(x, y, z) == Block.DoorTop ? y - 1 : y;
        if (!s_doors.TryGetValue((x, bottom, z), out Door? door))
        {
            return false;
        }

        door.Open = !door.Open;
        Publish();
        var middle = new Vector3(x + 0.5f, bottom + 1f, z + 0.5f);
        if (door.Open)
        {
            Sounds.DoorOpened(world, middle);
        }
        else
        {
            Sounds.DoorShut(world, middle);
        }

        return true;
    }

    /// <summary>The box a door's panel fills in the cell (x, y, z), shut or open as it is going to be; none where no door is. From any thread.</summary>
    public static Box? BoxAt(int x, int y, int z) =>
        Volatile.Read(ref s_boxes).TryGetValue((x, y, z), out Box box) ? box : null;

    /// <summary>Puts back the doors a world was saved with, as it starts.</summary>
    public static void Restore(IEnumerable<DoorState> saved)
    {
        foreach (DoorState door in saved)
        {
            s_doors[(door.X, door.Y, door.Z)] = new Door(door.X, door.Y, door.Z, (door.FacingX, door.FacingZ), door.Open) { Turned = door.Open ? 1f : 0f };
        }

        Publish();
    }

    /// <summary>Takes every door's panel away and forgets every door, as the world is left.</summary>
    public static void Clear(World world)
    {
        CommandBuffer? commands = null;
        foreach (Door door in s_doors.Values.Where(door => door.Entity != 0))
        {
            (commands ??= world.CreateCommandBuffer()).Despawn(door.Entity);
        }

        if (commands is not null)
        {
            world.Apply(commands);
        }

        s_doors.Clear();
        Publish();
    }

    /// <summary>
    /// A frame of the world played: a door missing a half taken away whole, and each panel swung on
    /// toward open or shut, put where it is and lit as its cell is.
    /// </summary>
    /// <param name="world">The world.</param>
    /// <param name="streamer">The blocks.</param>
    /// <param name="elapsed">Seconds since the last, which a paused world gives none of.</param>
    public static void Step(World world, Streamer streamer, float elapsed)
    {
        CommandBuffer? commands = null;
        bool gone = false;
        foreach (Door door in s_doors.Values.ToArray())
        {
            if (streamer.Made(door.X + 0.5f, door.Z + 0.5f)
                && (streamer.BlockAt(door.X, door.Y, door.Z) != Block.Door || streamer.BlockAt(door.X, door.Y + 1, door.Z) != Block.DoorTop))
            {
                Take(streamer, door);
                if (door.Entity != 0)
                {
                    (commands ??= world.CreateCommandBuffer()).Despawn(door.Entity);
                }

                s_doors.Remove((door.X, door.Y, door.Z));
                gone = true;
                continue;
            }

            door.Turned = Math.Clamp(door.Turned + ((door.Open ? 1f : -1f) * elapsed / Swing), 0f, 1f);
            Draw(world, streamer, door, ref commands);
        }

        if (commands is not null)
        {
            world.Apply(commands);
        }

        if (gone)
        {
            Publish();
        }
    }

    // What is left of a door missing a half: the other half taken away too, dropping nothing.
    private static void Take(Streamer streamer, Door door)
    {
        if (streamer.BlockAt(door.X, door.Y, door.Z) == Block.Door)
        {
            streamer.SetBlock(door.X, door.Y, door.Z, Block.Air);
        }

        if (streamer.BlockAt(door.X, door.Y + 1, door.Z) == Block.DoorTop)
        {
            streamer.SetBlock(door.X, door.Y + 1, door.Z, Block.Air);
        }
    }

    // A door's panel: made where it first is, turned about its hinge as far as it has swung, eased in
    // and out, and its material changed only as the light in its cell does.
    private static void Draw(World world, Streamer streamer, Door door, ref CommandBuffer? commands)
    {
        if (s_atlas is not BlockAtlas atlas || s_archetype is not Archetype archetype)
        {
            return;
        }

        MaterialId lit = atlas.Lit(world, BlockLayer.Cutout, streamer.LightAt(door.X, door.Y, door.Z).Max(streamer.LightAt(door.X, door.Y + 1, door.Z)), false);
        if (door.Entity == 0)
        {
            commands ??= world.CreateCommandBuffer();
            SpawnBatch batch = commands.Spawn(archetype, 1);
            batch.GetSpan<Transform>(0)[0] = Placed(door);
            door.Entity = batch.Entities[0];
            commands.SetMesh(door.Entity, s_panel, lit);
            (door.Material, door.Drawn) = (lit, door.Turned);
            return;
        }

        if (lit != door.Material)
        {
            (commands ??= world.CreateCommandBuffer()).SetMesh(door.Entity, s_panel, lit);
            door.Material = lit;
        }

        if (door.Turned != door.Drawn)
        {
            world.WriteTransform(door.Entity, Placed(door));
            door.Drawn = door.Turned;
        }
    }

    // Where a door's panel is: its hinge, at the corner of the cell where the panel shut and the panel
    // open meet, and turned from the way it faces by as far as it has swung, a quarter turn at most.
    private static Transform Placed(Door door)
    {
        float yaw = MathF.Atan2(door.Facing.X, door.Facing.Z);
        float swung = door.Turned * door.Turned * (3f - (2f * door.Turned));
        (float x, float z) = Turn(0.5f - (Thick / 2f), 0.5f - (Thick / 2f), yaw);
        Quaternion turned = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw - (MathF.PI / 2f * swung));
        Transform placed = Transform.Identity with { TranslationX = door.X + 0.5f + x, TranslationY = door.Y, TranslationZ = door.Z + 0.5f + z };
        placed.Rotation = Vector128.Create(turned.X, turned.Y, turned.Z, turned.W);
        return placed;
    }

    // (x, z) turned by `angle` about the up axis, as Quaternion.CreateFromAxisAngle turns it.
    private static (float X, float Z) Turn(float x, float z, float angle)
    {
        (float sin, float cos) = MathF.SinCos(angle);
        return ((x * cos) + (z * sin), (-x * sin) + (z * cos));
    }

    // Each door's cells and the box its panel fills there, made again whole: shut, along the far side
    // of the cell from the way it faces; open, along the side its hinge is on.
    private static void Publish()
    {
        var boxes = new Dictionary<(int X, int Y, int Z), Box>();
        foreach (Door door in s_doors.Values)
        {
            float yaw = MathF.Atan2(door.Facing.X, door.Facing.Z);
            (Vector2 low, Vector2 high) = door.Open
                ? (new Vector2(1f - Thick, 0f), new Vector2(1f, 1f))
                : (new Vector2(0f, 1f - Thick), new Vector2(1f, 1f));
            (float ax, float az) = Turn(low.X - 0.5f, low.Y - 0.5f, yaw);
            (float bx, float bz) = Turn(high.X - 0.5f, high.Y - 0.5f, yaw);
            for (int half = 0; half < 2; half++)
            {
                var min = new Vector3(door.X + 0.5f + MathF.Min(ax, bx), door.Y + half, door.Z + 0.5f + MathF.Min(az, bz));
                var max = new Vector3(door.X + 0.5f + MathF.Max(ax, bx), door.Y + half + 1f, door.Z + 0.5f + MathF.Max(az, bz));
                boxes[(door.X, door.Y + half, door.Z)] = new Box(min, max);
            }
        }

        Volatile.Write(ref s_boxes, boxes);
    }

    // The panel about its hinge: a meter wide back from it, two tall and a door's thickness through,
    // its faces the door's halves, each the right way round from its side, the handle away from the
    // hinge; its edges the frame's wood.
    private static MeshBuilder Panel(BlockAtlas atlas)
    {
        const float Half = Thick / 2f;
        (float x0, float x1, float z0, float z1) = (-(1f - Half), Half, -Half, Half);
        TileRect bottom = atlas.Rect(Addresses.Blocks.DoorBottom);
        TileRect top = atlas.Rect(Addresses.Blocks.DoorTop);
        TileRect edge = new(bottom.U0, bottom.V0, bottom.U0 + ((bottom.U1 - bottom.U0) / BlockAtlas.Tile), bottom.V1);
        var builder = new MeshBuilder();
        ReadOnlySpan<float> shades = [1f, 1f, 1f, 1f];
        for (int half = 0; half < 2; half++)
        {
            TileRect face = half == 0 ? bottom : top;
            (float y0, float y1) = (half, half + 1f);

            // In front its handle is on the left as it is seen, away from the hinge; behind, on the right.
            builder.Quad([x0, y0, z1, x1, y0, z1, x1, y1, z1, x0, y1, z1], 0f, 0f, 1f, [face.U0, face.V1, face.U1, face.V1, face.U1, face.V0, face.U0, face.V0], shades);
            builder.Quad([x1, y0, z0, x0, y0, z0, x0, y1, z0, x1, y1, z0], 0f, 0f, -1f, [face.U1, face.V1, face.U0, face.V1, face.U0, face.V0, face.U1, face.V0], shades);
        }

        ReadOnlySpan<float> wood = [edge.U0, edge.V1, edge.U1, edge.V1, edge.U1, edge.V0, edge.U0, edge.V0];
        builder.Quad([x1, 0f, z1, x1, 0f, z0, x1, 2f, z0, x1, 2f, z1], 1f, 0f, 0f, wood, shades);
        builder.Quad([x0, 0f, z0, x0, 0f, z1, x0, 2f, z1, x0, 2f, z0], -1f, 0f, 0f, wood, shades);
        builder.Quad([x0, 2f, z0, x0, 2f, z1, x1, 2f, z1, x1, 2f, z0], 0f, 1f, 0f, wood, shades);
        builder.Quad([x1, 0f, z0, x1, 0f, z1, x0, 0f, z1, x0, 0f, z0], 0f, -1f, 0f, wood, shades);
        return builder;
    }

    /// <summary>The box a door's panel fills in one of its cells, from its least corner to its greatest.</summary>
    /// <param name="Min">Its least corner.</param>
    /// <param name="Max">Its greatest.</param>
    public readonly record struct Box(Vector3 Min, Vector3 Max);

    // A door: its lower half's cell, the way it faces, whether it is open and how far it has swung, and
    // its panel: the entity, its material and how far it was last drawn swung.
    private sealed class Door(int x, int y, int z, (int X, int Z) facing, bool open)
    {
        public int X { get; } = x;

        public int Y { get; } = y;

        public int Z { get; } = z;

        public (int X, int Z) Facing { get; } = facing;

        public bool Open { get; set; } = open;

        public float Turned { get; set; }

        public ulong Entity { get; set; }

        public MaterialId Material { get; set; }

        public float Drawn { get; set; } = -1f;
    }
}
