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
/// What the player's hands do: find the block looked at within reach, outline it, break it with
/// Attack and place the block held against it with Use, again and again while the button is held,
/// as the genre does. What is broken goes into the inventory and what is placed comes out of the
/// hotbar slot held, which 1 to 9 and the wheel pick.
/// </summary>
public static class Hands
{
    /// <summary>How far the hands reach, in meters from the eyes.</summary>
    public const float Reach = 5f;

    /// <summary>Seconds between blocks placed while Use is held: the genre's four ticks.</summary>
    public const float PlaceEvery = 0.2f;

    /// <summary>Seconds between blocks broken while Attack is held.</summary>
    public const float BreakEvery = 0.25f;

    private static ulong s_outline;
    private static bool s_shown;
    private static bool s_breaking;
    private static bool s_placing;
    private static float s_breakWait;
    private static float s_placeWait;

    /// <summary>The block held, or air where the slot held is empty.</summary>
    public static Block Holding => Inventory.Held.IsEmpty ? Block.Air : Inventory.Held.Block;

    /// <summary>The block looked at, or none.</summary>
    public static Target? Looked { get; private set; }

    /// <summary>Makes the outline the looked-at block is shown by: its twelve edges, dark, hidden until there is one.</summary>
    public static void Start(World world)
    {
        // As a game on its own starts, whatever the editor's last play left here.
        (s_shown, s_breaking, s_placing, s_breakWait, s_placeWait, Looked) = (false, false, false, 0f, 0f, null);
        MeshId edges = world.CreateMesh(Outline().Data);
        MaterialSpec dark = MaterialSpec.Colored(0.03f, 0.03f, 0.04f);
        dark.Unlit = 1;
        CommandBuffer commands = world.CreateCommandBuffer();
        SpawnBatch batch = commands.Spawn(world.CreateArchetype(world.Transform().Id, world.GlobalTransform().Id), 1);
        batch.GetSpan<Transform>(0)[0] = Transform.Identity;
        s_outline = batch.Entities[0];
        commands.SetMesh(s_outline, edges, world.CreateMaterial(dark));
        world.Apply(commands);
        world.SetVisibility(s_outline, EntityVisibility.Hidden);
        world.Release(edges);
    }

    /// <summary>Hides the outline, as the world is left.</summary>
    public static void Hide(World world)
    {
        if (s_shown)
        {
            world.SetVisibility(s_outline, EntityVisibility.Hidden);
            s_shown = false;
        }

        Looked = null;
    }

    /// <summary>A frame of the hands: the block looked at found and outlined, and what was pressed done to it.</summary>
    public static void Step(World world, Streamer streamer)
    {
        PlayerInput input = world.Input;
        Choose(input);
        Hold(input, world.Time.UnscaledDeltaTime);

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

        if (Looked is not Target target)
        {
            return;
        }

        // A block broken or placed waits its time before the next; one that could not be, as a block
        // placed under the player while it is still in the way, waits for nothing.
        if (s_breaking && s_breakWait <= 0f && Break(world, streamer, target))
        {
            s_breakWait = BreakEvery;
        }
        else if (s_placing && s_placeWait <= 0f && Place(world, streamer, target))
        {
            s_placeWait = PlaceEvery;
        }
    }

    // A button held from a press made while looking repeats; one let go of acts at once when pressed
    // again. The click that locks the cursor is no press made while looking.
    private static void Hold(PlayerInput input, float elapsed)
    {
        s_breaking = (s_breaking || (Players.Looking && input.Pressed(Actions.Player.Attack))) && input.Held(Actions.Player.Attack) && Players.Looking;
        s_placing = (s_placing || (Players.Looking && input.Pressed(Actions.Player.Use))) && input.Held(Actions.Player.Use) && Players.Looking;
        s_breakWait = s_breaking ? s_breakWait - elapsed : 0f;
        s_placeWait = s_placing ? s_placeWait - elapsed : 0f;
    }

    // Bedrock stays; a plant standing on what is broken goes with it, having nothing to stand on;
    // and what each gives goes into the inventory. It is heard, and flies apart in bits shaded as
    // deep under the sky as it was.
    private static bool Break(World world, Streamer streamer, Target at)
    {
        Block broken = streamer.BlockAt(at.X, at.Y, at.Z);
        if (broken == Block.Bedrock)
        {
            return false;
        }

        streamer.SetBlock(at.X, at.Y, at.Z, Block.Air);
        Inventory.Add(Blocks.DropOf(broken));
        Sounds.Broken(world, broken, at.X, at.Y, at.Z);
        Bits.Burst(world, broken, at.X, at.Y, at.Z, streamer.SkyLightAt(at.X, at.Y, at.Z));
        Sea.Opened(at.X, at.Y, at.Z);
        Block above = streamer.BlockAt(at.X, at.Y + 1, at.Z);
        if (Blocks.Of(above).Shape == BlockShape.Cross)
        {
            streamer.SetBlock(at.X, at.Y + 1, at.Z, Block.Air);
            Inventory.Add(Blocks.DropOf(above));
        }

        return true;
    }

    // The block held, against the side looked at, into air, water or a plant, and never into the
    // player; one fewer held for it, and heard.
    private static bool Place(World world, Streamer streamer, Target at)
    {
        if (Holding == Block.Air)
        {
            return false;
        }

        (int x, int y, int z) = (at.X + at.Nx, at.Y + at.Ny, at.Z + at.Nz);
        BlockKind there = Blocks.Of(streamer.BlockAt(x, y, z));
        bool room = there.Id is Block.Air or Block.Water || there.Shape == BlockShape.Cross;
        if (!room || (Blocks.Of(Holding).Solid && Players.Overlaps(x, y, z)) || !streamer.SetBlock(x, y, z, Holding))
        {
            return false;
        }

        Sounds.Placed(world, Holding, x, y, z);
        Inventory.TakeHeld();
        return true;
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
            BlockKind kind = Blocks.Of(streamer.BlockAt(x, y, z));
            if (kind.Shape != BlockShape.None && kind.Id != Block.Water)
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

    // Along one axis: which way the ray steps, how far it goes to the first line of the grid, and how
    // far between lines.
    private static (int Step, float Next, float Each) Axis(float from, float way, int cell)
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

    private static void Box(MeshBuilder builder, Vector3 min, Vector3 max)
    {
        Span<float> corners = stackalloc float[12];
        ReadOnlySpan<float> uvs = [0f, 0f, 1f, 0f, 1f, 1f, 0f, 1f];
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
