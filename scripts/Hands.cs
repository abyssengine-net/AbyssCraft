using System.Numerics;
using Abyss.Core;

namespace AbyssCraft;

/// <summary>A block the player looks at, and the side of it looked at: where a placed block goes.</summary>
/// <param name="X">The block, across.</param>
/// <param name="Y">Up.</param>
/// <param name="Z">Along.</param>
/// <param name="Nx">The side looked at, as the way out of it: -1, 0 or 1 on each axis.</param>
/// <param name="Ny">Up.</param>
/// <param name="Nz">Along.</param>
public readonly record struct Target(int X, int Y, int Z, int Nx, int Ny, int Nz);

/// <summary>
/// What the player's hands do: find the block looked at within reach, outline it, dig at it with
/// Attack until it breaks and place the block held against it with Use, again and again while the
/// button is held, as the genre does. What is broken drops as an item to be picked up (<see cref="Drops"/>)
/// and what is placed comes out of the hotbar slot held, which 1 to 9 and the wheel pick, and the
/// middle button picks the block looked at; in Creative any block breaks at once, nothing drops and
/// nothing is used up (<see cref="Modes"/>).
/// </summary>
/// <remarks>
/// A block breaks once Attack has been held on it for as long as it takes
/// (<see cref="Blocks.BreakSecondsOf"/>), knocked at as it is and cracking through ten stages drawn
/// over it; looking away, letting go or the block changing starts it over.
/// </remarks>
public static class Hands
{
    /// <summary>How far the hands reach, in meters from the eyes.</summary>
    public const float Reach = 5f;

    /// <summary>Seconds between blocks placed while Use is held: the genre's four ticks.</summary>
    public const float PlaceEvery = 0.2f;

    /// <summary>Seconds after a block breaks before the next is dug at while Attack is held: the genre's five ticks.</summary>
    public const float BreakEvery = 0.25f;

    /// <summary>Seconds between the knocks heard as a block is dug at: the genre's four ticks.</summary>
    public const float HitEvery = 0.2f;

    /// <summary>A block's cracks a stage at a time, from the first to the last before it breaks: drawn into the atlas.</summary>
    public static IReadOnlyList<ImageAddress> Cracks { get; } =
    [
        Addresses.Blocks.Crack0, Addresses.Blocks.Crack1, Addresses.Blocks.Crack2, Addresses.Blocks.Crack3, Addresses.Blocks.Crack4,
        Addresses.Blocks.Crack5, Addresses.Blocks.Crack6, Addresses.Blocks.Crack7, Addresses.Blocks.Crack8, Addresses.Blocks.Crack9,
    ];

    private static ulong s_outline;
    private static bool s_shown;
    private static bool s_breaking;
    private static bool s_placing;
    private static float s_breakWait;
    private static float s_placeWait;

    private static ulong s_crack;
    private static MeshId[] s_stages = [];
    private static MaterialId s_crackMaterial;
    private static int s_stageShown;
    private static (int X, int Y, int Z, Block Block)? s_dug;
    private static float s_dugFor;
    private static float s_hitWait;

    /// <summary>The block held, or air where the slot held is empty.</summary>
    public static Block Holding => Inventory.Held.IsEmpty ? Block.Air : Inventory.Held.Block;

    /// <summary>The block looked at, or none.</summary>
    public static Target? Looked { get; private set; }

    /// <summary>
    /// Makes the outline the looked-at block is shown by, its twelve edges, dark, and what its cracks
    /// are drawn on as it is dug at, a box a hair outside it, each stage's from the atlas: both hidden
    /// until there is one.
    /// </summary>
    public static void Start(World world, BlockAtlas atlas)
    {
        // As a game on its own starts, whatever the editor's last play left here.
        (s_shown, s_breaking, s_placing, s_breakWait, s_placeWait, Looked) = (false, false, false, 0f, 0f, null);
        (s_dug, s_dugFor, s_hitWait, s_stageShown) = (null, 0f, 0f, -1);
        MeshId edges = world.CreateMesh(Outline().Data);
        MaterialSpec dark = MaterialSpec.Colored(0.03f, 0.03f, 0.04f);
        dark.Unlit = 1;
        s_stages = [.. Cracks.Select(stage => world.CreateMesh(Cracked(atlas.Rect(stage)).Data))];
        s_crackMaterial = atlas.Crack;

        CommandBuffer commands = world.CreateCommandBuffer();
        SpawnBatch batch = commands.Spawn(world.CreateArchetype(world.Transform().Id, world.GlobalTransform().Id), 2);
        batch.GetSpan<Transform>(0)[0] = Transform.Identity;
        batch.GetSpan<Transform>(0)[1] = Transform.Identity;
        (s_outline, s_crack) = (batch.Entities[0], batch.Entities[1]);
        commands.SetMesh(s_outline, edges, world.CreateMaterial(dark));
        commands.SetMesh(s_crack, s_stages[0], s_crackMaterial);
        world.Apply(commands);
        world.SetVisibility(s_outline, EntityVisibility.Hidden);
        world.SetVisibility(s_crack, EntityVisibility.Hidden);
        world.Release(edges);
    }

    /// <summary>Hides the outline and the cracks, as the world is left.</summary>
    public static void Hide(World world)
    {
        if (s_shown)
        {
            world.SetVisibility(s_outline, EntityVisibility.Hidden);
            s_shown = false;
        }

        (s_dug, s_dugFor) = (null, 0f);
        Crack(world);
        Looked = null;
    }

    /// <summary>A frame of the hands: the block looked at found and outlined, and what was pressed done to it.</summary>
    public static void Step(World world, Streamer streamer)
    {
        PlayerInput input = world.Input;
        float elapsed = world.Time.UnscaledDeltaTime;
        Choose(input);
        Hold(input, elapsed);

        Looked = Players.Looking ? Cast(streamer, Players.Eye, Players.Facing, Reach) : null;
        if (Looked is Target looked)
        {
            world.WriteTransform(s_outline, Transform.Identity with { TranslationX = looked.X, TranslationY = looked.Y, TranslationZ = looked.Z });
        }

        if (s_shown != Looked.HasValue)
        {
            s_shown = Looked.HasValue;
            world.SetVisibility(s_outline, s_shown ? EntityVisibility.Visible : EntityVisibility.Hidden);
        }

        // A rocket held is shot, not placed, whether a block is looked at or not; in Creative none is
        // used up.
        if (Holding == Block.Rocket && s_placing && s_placeWait <= 0f && (Modes.Creative || Inventory.TakeHeld()))
        {
            Rockets.Fire(world, Players.Eye, Players.Facing);
            s_placeWait = Rockets.FireEvery;
        }

        if (Looked is not Target target)
        {
            s_dug = null;
            Crack(world);
            return;
        }

        if (Players.Looking && input.Pressed(Actions.Player.Pick))
        {
            Pick(streamer.BlockAt(target.X, target.Y, target.Z));
        }

        // Use on a door opens or shuts it, once a press, and puts nothing against it (Place).
        if (Players.Looking && input.Pressed(Actions.Player.Use) && Doors.Toggle(world, streamer, target.X, target.Y, target.Z))
        {
            s_placeWait = PlaceEvery;
        }

        // A block broken or placed waits its time before the next; one that could not be, as a block
        // placed under the player while it is still in the way, waits for nothing.
        if (s_breaking)
        {
            if (s_breakWait <= 0f)
            {
                Dig(world, streamer, target, elapsed);
            }
        }
        else if (s_placing && s_placeWait <= 0f && Place(world, streamer, target))
        {
            s_placeWait = PlaceEvery;
        }

        Crack(world);
    }

    // Attack held on a block a frame longer: knocked at every so often, and broken once it has been
    // dug at for as long as it takes. Another block, or this one changed, starts over.
    private static void Dig(World world, Streamer streamer, Target at, float elapsed)
    {
        Block block = streamer.BlockAt(at.X, at.Y, at.Z);
        if (s_dug != (at.X, at.Y, at.Z, block))
        {
            (s_dug, s_dugFor, s_hitWait) = ((at.X, at.Y, at.Z, block), 0f, 0f);
        }

        s_dugFor += elapsed;
        if (s_dugFor >= BreakSeconds(block))
        {
            (s_dug, s_dugFor) = (null, 0f);
            if (Break(world, streamer, at))
            {
                s_breakWait = BreakEvery;
            }

            return;
        }

        s_hitWait -= elapsed;
        if (s_hitWait <= 0f)
        {
            Sounds.Hit(world, block, at.X, at.Y, at.Z);
            s_hitWait = HitEvery;
        }
    }

    // How long a block takes to break: as long as its kind takes in Survival, and at once in
    // Creative, bedrock too; air and water never.
    private static float BreakSeconds(Block block) =>
        !Modes.Creative ? Blocks.BreakSecondsOf(block)
        : block is Block.Air or Block.Water ? float.PositiveInfinity
        : 0f;

    // The cracks of the block dug at, at the stage its digging has reached; hidden where none is.
    private static void Crack(World world)
    {
        int stage = s_dug is { } dug && BreakSeconds(dug.Block) is var seconds && float.IsFinite(seconds) && seconds > 0f
            ? Math.Min((int)(s_dugFor / seconds * Cracks.Count), Cracks.Count - 1)
            : -1;
        if (stage >= 0 && s_dug is { } at)
        {
            world.WriteTransform(s_crack, Transform.Identity with { TranslationX = at.X, TranslationY = at.Y, TranslationZ = at.Z });
        }

        if (stage == s_stageShown)
        {
            return;
        }

        if (stage >= 0)
        {
            CommandBuffer commands = world.CreateCommandBuffer();
            commands.SetMesh(s_crack, s_stages[stage], s_crackMaterial);
            world.Apply(commands);
        }

        if ((stage >= 0) != (s_stageShown >= 0))
        {
            world.SetVisibility(s_crack, stage >= 0 ? EntityVisibility.Visible : EntityVisibility.Hidden);
        }

        s_stageShown = stage;
    }

    // A button held from a press made while looking repeats; one let go of acts at once when pressed
    // again. The click that locks the cursor is no press made while looking.
    private static void Hold(PlayerInput input, float elapsed)
    {
        s_breaking = (s_breaking || (Players.Looking && input.Pressed(Actions.Player.Attack))) && input.Held(Actions.Player.Attack) && Players.Looking;
        s_placing = (s_placing || (Players.Looking && input.Pressed(Actions.Player.Use))) && input.Held(Actions.Player.Use) && Players.Looking;
        s_breakWait = s_breaking ? s_breakWait - elapsed : 0f;
        s_placeWait = s_placing ? s_placeWait - elapsed : 0f;
        if (!s_breaking)
        {
            (s_dug, s_dugFor) = (null, 0f);
        }
    }

    // Bedrock stays but in Creative; a plant, a torch or a door standing on what is broken, or a torch
    // or a ladder on its side, goes with it, having nothing to hold it; and in Survival what each gives
    // drops where it was, to be picked up. A door's upper half is broken as its lower is, the door
    // whole. It is heard, and flies apart in bits shaded as deep under the sky as it was.
    private static bool Break(World world, Streamer streamer, Target at)
    {
        Block broken = streamer.BlockAt(at.X, at.Y, at.Z);
        if (broken == Block.Bedrock && !Modes.Creative)
        {
            return false;
        }

        if (broken == Block.DoorTop && streamer.BlockAt(at.X, at.Y - 1, at.Z) == Block.Door)
        {
            (at, broken) = (at with { Y = at.Y - 1 }, Block.Door);
        }

        streamer.SetBlock(at.X, at.Y, at.Z, Block.Air);
        Sounds.Broken(world, broken, at.X, at.Y, at.Z);
        Bits.Burst(world, broken, at.X, at.Y, at.Z, streamer.LightAround(at.X, at.Y, at.Z));
        Sea.Opened(at.X, at.Y, at.Z);
        var fell = new List<(int X, int Y, int Z, Block Block)>();
        streamer.LetFall(at.X, at.Y, at.Z, fell);
        if (!Modes.Creative)
        {
            Drops.Burst(world, Blocks.DropOf(broken), at.X, at.Y, at.Z);
            foreach ((int x, int y, int z, Block held) in fell)
            {
                Drops.Burst(world, Blocks.DropOf(held), x, y, z);
            }
        }

        return true;
    }

    // The middle button on a block: the hotbar slot holding it held; in Creative, where none does, a
    // stack of it given, into an empty slot of the hotbar or else the one held.
    private static void Pick(Block block)
    {
        Block item = Blocks.ItemOf(block);
        if (item != Block.Air && !Inventory.SelectHolding(item) && Modes.Creative)
        {
            Inventory.Give(item);
        }
    }

    // The block held, against the side looked at, into air, water or a plant, and never into the
    // player; one fewer held for it but in Creative, and heard. An item, which is no block, is never
    // placed, and nothing is against a door. A torch stands on a block's top or leans out from its
    // side, and a ladder goes on its side, on a block that is solid and whole, and never under one or in
    // water. A door stands two blocks tall on solid ground, facing the way the player looks. A bomb put
    // down is armed.
    private static bool Place(World world, Streamer streamer, Target at)
    {
        BlockKind on = Blocks.Of(streamer.BlockAt(at.X, at.Y, at.Z));
        if (Holding == Block.Air || Blocks.Of(Holding).Shape == BlockShape.Item || on.Shape == BlockShape.Door)
        {
            return false;
        }

        (int x, int y, int z) = (at.X + at.Nx, at.Y + at.Ny, at.Z + at.Nz);
        BlockKind there = Blocks.Of(streamer.BlockAt(x, y, z));
        bool room = Room(there);
        Block placed = Holding;
        if (Blocks.Of(Holding).Shape == BlockShape.Torch)
        {
            if (at.Ny < 0 || there.Id == Block.Water || !on.Solid || !on.Opaque)
            {
                return false;
            }

            placed = Blocks.TorchLeaning(at.Nx, at.Nz);
        }

        if (Holding == Block.Ladder)
        {
            if (at.Ny != 0 || there.Id == Block.Water || !on.Solid || !on.Opaque || Blocks.LadderFacing(at.Nx, at.Nz) is not Block ladder)
            {
                return false;
            }

            placed = ladder;
        }

        if (Holding == Block.Door)
        {
            if (!room || !Room(Blocks.Of(streamer.BlockAt(x, y + 1, z))) || !Blocks.Of(streamer.BlockAt(x, y - 1, z)).Solid
                || Players.Overlaps(x, y, z) || Players.Overlaps(x, y + 1, z)
                || !Doors.Place(streamer, x, y, z, Facing()))
            {
                return false;
            }

            Sounds.Placed(world, Block.Door, x, y, z);
            if (!Modes.Creative)
            {
                Inventory.TakeHeld();
            }

            return true;
        }

        if (!room || (Blocks.Of(placed).Solid && Players.Overlaps(x, y, z)) || !streamer.SetBlock(x, y, z, placed))
        {
            return false;
        }

        Sounds.Placed(world, placed, x, y, z);
        if (!Modes.Creative)
        {
            Inventory.TakeHeld();
        }

        if (placed == Block.Nuke)
        {
            Nukes.Arm(x, y, z);
        }

        return true;
    }

    // Whether a block can be put where `there` is: air, water or a plant, which it takes the place of.
    private static bool Room(BlockKind there) => there.Id is Block.Air or Block.Water || there.Shape == BlockShape.Cross;

    // Which way the player looks, along whichever of the four ways round is nearest: the way a door put
    // down faces.
    private static (int X, int Z) Facing()
    {
        Vector3 facing = Players.Facing;
        return MathF.Abs(facing.X) > MathF.Abs(facing.Z) ? (MathF.Sign(facing.X), 0) : (0, facing.Z < 0f ? -1 : 1);
    }

    // The digits pick a block, the wheel steps through them.
    private static void Choose(PlayerInput input)
    {
        var slots = new[] { Actions.Player.Slot1, Actions.Player.Slot2, Actions.Player.Slot3, Actions.Player.Slot4, Actions.Player.Slot5, Actions.Player.Slot6, Actions.Player.Slot7, Actions.Player.Slot8, Actions.Player.Slot9 };
        for (int slot = 0; slot < slots.Length; slot++)
        {
            if (input.Pressed(slots[slot]))
            {
                Inventory.Select(slot);
            }
        }

        float wheel = input.Vector(Actions.Player.Hotbar).Y;
        if (wheel != 0f)
        {
            Inventory.Select(Inventory.Selected + (wheel < 0f ? 1 : -1));
        }

        Inventory.Select(Inventory.Selected + (input.Pressed(Actions.Player.HotbarNext) ? 1 : 0) - (input.Pressed(Actions.Player.HotbarPrevious) ? 1 : 0));
    }

    /// <summary>
    /// The first block a ray from <paramref name="from"/> along <paramref name="way"/> meets within
    /// <paramref name="reach"/> — anything drawn but water — and the side it enters by: the ray stepped
    /// from block to block through the grid (Amanatides and Woo), so no block is skipped or doubled.
    /// </summary>
    public static Target? Cast(Streamer streamer, Vector3 from, Vector3 way, float reach)
    {
        (int x, int y, int z) = ((int)MathF.Floor(from.X), (int)MathF.Floor(from.Y), (int)MathF.Floor(from.Z));
        (int stepX, float nextX, float eachX) = Axis(from.X, way.X, x);
        (int stepY, float nextY, float eachY) = Axis(from.Y, way.Y, y);
        (int stepZ, float nextZ, float eachZ) = Axis(from.Z, way.Z, z);
        (int nx, int ny, int nz) = (0, 0, 0);
        float travelled = 0f;
        while (travelled <= reach)
        {
            // A door is met only where its panel is, so what is past an open one can be reached through it.
            BlockKind kind = Blocks.Of(streamer.BlockAt(x, y, z));
            if (kind.Shape != BlockShape.None && kind.Id != Block.Water
                && !(kind.Shape == BlockShape.Door && Doors.BoxAt(x, y, z) is Doors.Box panel && !Meets(from, way, reach, panel)))
            {
                return new Target(x, y, z, nx, ny, nz);
            }

            if (nextX < nextY && nextX < nextZ)
            {
                (x, travelled, nextX, nx, ny, nz) = (x + stepX, nextX, nextX + eachX, -stepX, 0, 0);
            }
            else if (nextY < nextZ)
            {
                (y, travelled, nextY, nx, ny, nz) = (y + stepY, nextY, nextY + eachY, 0, -stepY, 0);
            }
            else
            {
                (z, travelled, nextZ, nx, ny, nz) = (z + stepZ, nextZ, nextZ + eachZ, 0, 0, -stepZ);
            }
        }

        return null;
    }

    // Whether a ray from `from` along `way` meets `box` within `reach`: where it is inside the box
    // along all three axes at once.
    private static bool Meets(Vector3 from, Vector3 way, float reach, Doors.Box box)
    {
        float enter = 0f, leave = reach;
        for (int axis = 0; axis < 3; axis++)
        {
            if (MathF.Abs(way[axis]) < 1e-6f)
            {
                if (from[axis] < box.Min[axis] || from[axis] > box.Max[axis])
                {
                    return false;
                }

                continue;
            }

            float a = (box.Min[axis] - from[axis]) / way[axis], b = (box.Max[axis] - from[axis]) / way[axis];
            (enter, leave) = (MathF.Max(enter, MathF.Min(a, b)), MathF.Min(leave, MathF.Max(a, b)));
        }

        return enter <= leave;
    }

    // Along one axis: which way the ray steps, how far it goes to the first line of the grid, and how
    // far between lines.
    internal static (int Step, float Next, float Each) Axis(float from, float way, int cell)
    {
        if (way == 0f)
        {
            return (0, float.PositiveInfinity, float.PositiveInfinity);
        }

        float each = MathF.Abs(1f / way);
        float next = way > 0f ? (cell + 1 - from) * each : (from - cell) * each;
        return (way > 0f ? 1 : -1, next, each);
    }

    // A block's twelve edges, each a thin bar a little outside it so the faces never cover it.
    private static MeshBuilder Outline()
    {
        const float Out = 0.004f, Thick = 0.025f;
        var builder = new MeshBuilder();
        float lo = -Out, hi = 1f + Out;
        for (int axis = 0; axis < 3; axis++)
        {
            for (int corner = 0; corner < 4; corner++)
            {
                // The edge along `axis` at one of the four corners across it.
                Vector3 min = default, max = default;
                for (int other = 0; other < 3; other++)
                {
                    if (other == axis)
                    {
                        (min[other], max[other]) = (lo, hi);
                        continue;
                    }

                    bool far = ((other == (axis + 1) % 3) ? corner & 1 : (corner >> 1) & 1) == 1;
                    (min[other], max[other]) = far ? (hi - Thick, hi) : (lo, lo + Thick);
                }

                Box(builder, min, max);
            }
        }

        return builder;
    }

    // A block's six faces a hair outside it, inside the outline's bars, each showing the atlas's tile
    // at `tile`: what a stage of its cracks is drawn on.
    private static MeshBuilder Cracked(TileRect tile)
    {
        const float Out = 0.002f;
        var builder = new MeshBuilder();
        Box(builder, new Vector3(-Out), new Vector3(1f + Out), tile);
        return builder;
    }

    // A box's six faces, each showing the whole of `tile` — the whole texture where none is said.
    private static void Box(MeshBuilder builder, Vector3 min, Vector3 max, TileRect tile = default)
    {
        Span<float> corners = stackalloc float[12];
        TileRect uv = tile == default ? new TileRect(0f, 1f, 1f, 0f) : tile;
        ReadOnlySpan<float> uvs = [uv.U0, uv.V1, uv.U1, uv.V1, uv.U1, uv.V0, uv.U0, uv.V0];
        ReadOnlySpan<float> shades = [1f, 1f, 1f, 1f];
        for (int axis = 0; axis < 3; axis++)
        {
            int u = (axis + 1) % 3, v = (axis + 2) % 3;
            for (int sign = -1; sign <= 1; sign += 2)
            {
                float plane = sign > 0 ? max[axis] : min[axis];
                ReadOnlySpan<(bool U, bool V)> round = [(false, false), (true, false), (true, true), (false, true)];
                for (int i = 0; i < 4; i++)
                {
                    // Counterclockwise seen from outside: u then v faces +axis, so the other way round faces -axis.
                    int at = sign > 0 ? i : 3 - i;
                    Span<float> corner = corners.Slice(at * 3, 3);
                    corner[axis] = plane;
                    corner[u] = round[i].U ? max[u] : min[u];
                    corner[v] = round[i].V ? max[v] : min[v];
                }

                builder.Quad(corners, axis == 0 ? sign : 0, axis == 1 ? sign : 0, axis == 2 ? sign : 0, uvs, shades);
            }
        }
    }
}
