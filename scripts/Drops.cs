using System.Numerics;
using System.Runtime.Intrinsics;
using Abyss.Core;

namespace AbyssCraft;

/// <summary>
/// What a broken block leaves: its item, a small cube of the block (a plant's crossed planes) popping
/// out of where it was, falling, sliding to rest and floating up through water, turning and bobbing
/// as it lies; picked up as the player comes near, flying to them with a pop, as the genre does.
/// </summary>
/// <remarks>
/// <para>
/// <b>Moved against the blocks themselves</b>, as the player is, its box a quarter block across
/// stopped at the first solid face along each axis; one shut inside a block, as one placed over it,
/// is put on top of it. One whose column is not made yet waits.
/// </para>
/// <para>
/// <b>Lit as the blocks round it are</b>: its layer's look on the terrain's shader, lit by the sky and
/// the lamps where it lies (<see cref="BlockAtlas.Lit"/>), so one in a cave is as dark as the cave and
/// one by a torch as warm.
/// </para>
/// <para>
/// <b>Picked up</b> half a second after it falls, within a block of the player's body, where the
/// inventory has room for it; items of a block lying together become one; one left five minutes
/// goes. They are saved with the world (<see cref="DropState"/>).
/// </para>
/// </remarks>
public static class Drops
{
    /// <summary>How far across an item's cube is, in meters.</summary>
    public const float Size = 0.25f;

    /// <summary>Seconds after an item falls before it can be picked up.</summary>
    public const float PickUpAfter = 0.5f;

    /// <summary>Seconds an item lies before it goes.</summary>
    public const float Lifetime = 300f;

    /// <summary>How many items lie about at most: past it, the one that has lain longest goes.</summary>
    public const int Most = 256;

    private const float Half = Size / 2f;
    private const float PlantSize = 0.4f;
    private const float Gravity = 16f;
    private const float FastestFall = 20f;
    private const float Skin = 1e-3f;

    // How far round the player's body an item is picked up from: across, below its feet, so one in a
    // hole dug beside it is, and above its head.
    private const float Reach = 1f;
    private const float ReachDown = 1f;
    private const float ReachUp = 0.5f;

    // Seconds an item takes flying to the player as it is picked up.
    private const float Flight = 0.15f;

    // How near two items of a block come to be made one, and how often that is looked for.
    private const float MergeReach = 0.6f;
    private const float MergeEvery = 0.25f;

    private static readonly List<Drop> s_drops = [];
    private static readonly Dictionary<Block, MeshId> s_meshes = [];
    private static BlockAtlas? s_atlas;
    private static Archetype? s_archetype;
    private static GameRandom s_random = new(1);
    private static float s_sinceMerged;

    /// <summary>The items lying about, as a save keeps them.</summary>
    public static IReadOnlyList<DropState> Saved =>
        [.. s_drops.Select(drop => new DropState(drop.Block, drop.Count, drop.At, drop.Age))];

    /// <summary>How many items lie about.</summary>
    public static int Count => s_drops.Count;

    /// <summary>Remembers the atlas the items are drawn from: as the game starts.</summary>
    public static void Start(World world, BlockAtlas atlas)
    {
        // As a game on its own starts, whatever the editor's last play left here.
        s_drops.Clear();
        s_meshes.Clear();
        (s_atlas, s_archetype, s_random, s_sinceMerged) = (atlas, world.CreateArchetype(world.Transform().Id, world.GlobalTransform().Id), new GameRandom(20261030), 0f);
    }

    /// <summary>
    /// What breaking a block at (x, y, z) leaves: its item, popping out of its middle a little up and
    /// to one side; nothing for air.
    /// </summary>
    public static void Burst(World world, Block block, int x, int y, int z)
    {
        if (block == Block.Air)
        {
            return;
        }

        float angle = s_random.Range(0f, MathF.Tau);
        float outward = s_random.Range(0.3f, 1f);
        Spawn(world, block, 1, new Vector3(x + 0.5f, y + 0.5f, z + 0.5f), new Vector3(MathF.Cos(angle) * outward, s_random.Range(2f, 3f), MathF.Sin(angle) * outward), 0f);
    }

    /// <summary>A whole stack thrown down at <paramref name="at"/>, up and out to one side: what a player carried, as they die.</summary>
    public static void Scatter(World world, Stack stack, Vector3 at)
    {
        if (stack.IsEmpty)
        {
            return;
        }

        float angle = s_random.Range(0f, MathF.Tau);
        float outward = s_random.Range(0.5f, 2.5f);
        Spawn(world, stack.Block, stack.Count, at, new Vector3(MathF.Cos(angle) * outward, s_random.Range(2f, 4f), MathF.Sin(angle) * outward), 0f);
    }

    /// <summary>
    /// A blast at <paramref name="at"/>: every item lying within <paramref name="reach"/> of it thrown
    /// away from it, at up to <paramref name="strength"/> meters a second, harder the nearer, and up.
    /// </summary>
    public static void Blast(Vector3 at, float reach, float strength)
    {
        foreach (Drop drop in s_drops.Where(drop => drop.Flying < 0f))
        {
            Vector3 away = drop.At - at;
            float distance = away.Length();
            if (distance < reach)
            {
                float push = strength * (1f - (distance / reach));
                drop.Velocity += ((distance > 0.01f ? away / distance : Vector3.UnitY) * push) + new Vector3(0f, push * 0.5f, 0f);
            }
        }
    }

    /// <summary>Puts back the items a world was saved with, as it starts.</summary>
    public static void Restore(World world, IEnumerable<DropState> saved)
    {
        foreach (DropState drop in saved)
        {
            Spawn(world, drop.Block, drop.Count, drop.At, Vector3.Zero, drop.Age);
        }
    }

    /// <summary>Takes every item away, as the world is left.</summary>
    public static void Clear(World world)
    {
        if (s_drops.Count == 0)
        {
            return;
        }

        CommandBuffer commands = world.CreateCommandBuffer();
        foreach (Drop drop in s_drops)
        {
            commands.Despawn(drop.Entity);
        }

        world.Apply(commands);
        s_drops.Clear();
    }

    /// <summary>A frame of the world played: every item moved, picked up or made one with another, and drawn where it is.</summary>
    /// <param name="world">The world.</param>
    /// <param name="streamer">The blocks.</param>
    /// <param name="elapsed">Seconds since the last, which a paused world gives none of.</param>
    public static void Step(World world, Streamer streamer, float elapsed)
    {
        if (s_drops.Count == 0 || elapsed <= 0f)
        {
            return;
        }

        CommandBuffer? commands = null;
        Vector3 feet = Players.Feet;
        for (int i = s_drops.Count - 1; i >= 0; i--)
        {
            Drop drop = s_drops[i];
            drop.Age += elapsed;
            if (drop.Age >= Lifetime || (drop.Flying >= 0f && Fly(world, drop, elapsed)))
            {
                (commands ??= world.CreateCommandBuffer()).Despawn(drop.Entity);
                s_drops.RemoveAt(i);
                continue;
            }

            if (drop.Flying < 0f)
            {
                if (!streamer.Made(drop.At.X, drop.At.Z))
                {
                    continue;
                }

                Fall(streamer, drop, Math.Min(elapsed, 0.05f));
                if (drop.Age >= PickUpAfter && Near(drop.At, feet) && Inventory.RoomFor(drop.Block) > 0)
                {
                    (drop.Flying, drop.From) = (0f, drop.At);
                }
            }

            Draw(world, streamer, drop, ref commands);
        }

        s_sinceMerged += elapsed;
        if (s_sinceMerged >= MergeEvery)
        {
            s_sinceMerged = 0f;
            Merge(ref commands, world);
        }

        if (commands is not null)
        {
            world.Apply(commands);
        }
    }

    private static void Spawn(World world, Block block, int count, Vector3 at, Vector3 velocity, float age)
    {
        if (s_atlas is not BlockAtlas atlas || s_archetype is not Archetype archetype)
        {
            return;
        }

        BlockKind kind = Blocks.Of(block);
        if (!s_meshes.TryGetValue(block, out MeshId mesh))
        {
            mesh = world.CreateMesh(Mesher.Item(kind, atlas, kind.Shape is BlockShape.Cross or BlockShape.Torch ? PlantSize : Size).Data);
            s_meshes[block] = mesh;
        }

        CommandBuffer commands = world.CreateCommandBuffer();
        SpawnBatch batch = commands.Spawn(archetype, 1);
        batch.GetSpan<Transform>(0)[0] = Transform.Identity with { TranslationX = at.X, TranslationY = at.Y, TranslationZ = at.Z };
        ulong entity = batch.Entities[0];
        MaterialId lit = atlas.Lit(world, kind.Layer, new Light(1f, 0f, 0f), Blocks.Glows(block));
        commands.SetMesh(entity, mesh, lit);

        // Too many lying about: the one that has lain longest goes.
        if (s_drops.Count >= Most)
        {
            Drop oldest = s_drops.MaxBy(drop => drop.Age)!;
            commands.Despawn(oldest.Entity);
            s_drops.Remove(oldest);
        }

        world.Apply(commands);
        s_drops.Add(new Drop
        {
            Block = block,
            Count = count,
            At = at,
            Velocity = velocity,
            Age = age,
            Turn = s_random.Range(0f, MathF.Tau),
            Entity = entity,
            Material = lit,
        });
    }

    // Falls, or floats up through water, and slides to rest on what it lands on: up and down first,
    // then across, then along.
    private static void Fall(Streamer streamer, Drop drop, float step)
    {
        // Shut inside a block, as one placed over it: put on top of it.
        (int x, int y, int z) = Cell(drop.At);
        if (Solid(streamer, x, y, z))
        {
            drop.At.Y = y + 1f + Half + Skin;
            drop.Velocity = Vector3.Zero;
            return;
        }

        if (streamer.BlockAt(x, y, z) == Block.Water)
        {
            // Rising slowly to the surface, held back as water holds anything.
            drop.Velocity.Y = Math.Min(drop.Velocity.Y + (6f * step), 1f);
            drop.Velocity *= MathF.Exp(-3f * step);
        }
        else
        {
            drop.Velocity.Y = Math.Max(drop.Velocity.Y - (Gravity * step), -FastestFall);
        }

        // In steps no longer than a third of a block, so none passes through one.
        Vector3 by = drop.Velocity * step;
        int parts = Math.Max(1, (int)MathF.Ceiling(MathF.Max(MathF.Abs(by.X), MathF.Max(MathF.Abs(by.Y), MathF.Abs(by.Z))) / 0.3f));
        bool grounded = false;
        ReadOnlySpan<int> axes = [1, 0, 2];
        for (int part = 0; part < parts; part++)
        {
            foreach (int axis in axes)
            {
                float want = by[axis] / parts;
                float moved = Slide(streamer, drop.At, axis, want);
                drop.At[axis] += moved;
                if (moved != want)
                {
                    grounded |= axis == 1 && want < 0f;
                    drop.Velocity[axis] = 0f;
                }
            }
        }

        if (grounded)
        {
            float slowed = MathF.Exp(-10f * step);
            (drop.Velocity.X, drop.Velocity.Z) = (drop.Velocity.X * slowed, drop.Velocity.Z * slowed);
        }

    }

    // How far of `by` along `axis` the box round `at` goes before a solid block: all of it, or up
    // to the face it meets.
    private static float Slide(Streamer streamer, Vector3 at, int axis, float by)
    {
        if (by == 0f)
        {
            return 0f;
        }

        Vector3 to = at;
        to[axis] += by;
        Vector3 low = to - new Vector3(Half - Skin), high = to + new Vector3(Half - Skin);
        (low[axis], high[axis]) = (to[axis] - Half, to[axis] + Half);
        for (int x = (int)MathF.Floor(low.X); x <= (int)MathF.Floor(high.X); x++)
        {
            for (int y = (int)MathF.Floor(low.Y); y <= (int)MathF.Floor(high.Y); y++)
            {
                for (int z = (int)MathF.Floor(low.Z); z <= (int)MathF.Floor(high.Z); z++)
                {
                    if (Solid(streamer, x, y, z))
                    {
                        float face = by > 0f ? MathF.Floor(high[axis]) - Half - Skin : MathF.Floor(low[axis]) + 1f + Half + Skin;
                        float moved = face - at[axis];
                        return by > 0f ? Math.Clamp(moved, 0f, by) : Math.Clamp(moved, by, 0f);
                    }
                }
            }
        }

        return by;
    }

    // Whether an item's box round `at` comes within reach of the player's body standing at `feet`.
    private static bool Near(Vector3 at, Vector3 feet) =>
        MathF.Abs(at.X - feet.X) <= Players.HalfWidth + Reach + Half
        && MathF.Abs(at.Z - feet.Z) <= Players.HalfWidth + Reach + Half
        && at.Y + Half >= feet.Y - ReachDown && at.Y - Half <= feet.Y + Players.Height + ReachUp;

    // An item flying to the player as it is picked up; once there, into the inventory with a pop, and
    // whatever does not fit falling again. True once nothing of it is left.
    private static bool Fly(World world, Drop drop, float elapsed)
    {
        drop.Flying += elapsed / Flight;
        Vector3 to = Players.Feet + new Vector3(0f, Players.Height * 0.6f, 0f);
        drop.At = Vector3.Lerp(drop.From, to, Math.Min(drop.Flying, 1f));
        if (drop.Flying < 1f)
        {
            return false;
        }

        Sounds.PickedUp(world, to);
        int left = Inventory.Add(drop.Block, drop.Count);
        if (left == 0)
        {
            return true;
        }

        (drop.Count, drop.Flying, drop.Velocity, drop.Age) = (left, -1f, Vector3.Zero, 0f);
        return false;
    }

    // Items of a block lying together made one, as many as a stack holds.
    private static void Merge(ref CommandBuffer? commands, World world)
    {
        for (int i = 0; i < s_drops.Count; i++)
        {
            Drop kept = s_drops[i];
            if (kept.Flying >= 0f || kept.Count >= Inventory.Most)
            {
                continue;
            }

            for (int j = s_drops.Count - 1; j > i; j--)
            {
                Drop other = s_drops[j];
                if (other.Block == kept.Block && other.Flying < 0f && kept.Count + other.Count <= Inventory.Most
                    && Vector3.DistanceSquared(kept.At, other.At) <= MergeReach * MergeReach)
                {
                    kept.Count += other.Count;
                    kept.Age = Math.Min(kept.Age, other.Age);
                    (commands ??= world.CreateCommandBuffer()).Despawn(other.Entity);
                    s_drops.RemoveAt(j);
                }
            }
        }
    }

    // Where an item is drawn: a little above where it lies, bobbing and turning; and lit as the blocks
    // round it are, its material changed only as that changes.
    private static void Draw(World world, Streamer streamer, Drop drop, ref CommandBuffer? commands)
    {
        float bob = 0.06f + (0.05f * MathF.Sin(drop.Age * 2.4f));
        float angle = drop.Turn + (drop.Age * 1.3f);
        Transform placed = Transform.Identity with { TranslationX = drop.At.X, TranslationY = drop.At.Y + bob, TranslationZ = drop.At.Z };
        placed.Rotation = Vector128.Create(0f, MathF.Sin(angle / 2f), 0f, MathF.Cos(angle / 2f));
        world.WriteTransform(drop.Entity, placed);

        (int x, int y, int z) = Cell(drop.At);
        if (s_atlas is BlockAtlas atlas)
        {
            MaterialId lit = atlas.Lit(world, Blocks.Of(drop.Block).Layer, streamer.LightAt(x, y, z), Blocks.Glows(drop.Block));
            if (lit != drop.Material)
            {
                drop.Material = lit;
                (commands ??= world.CreateCommandBuffer()).SetMesh(drop.Entity, s_meshes[drop.Block], lit);
            }
        }
    }

    private static (int X, int Y, int Z) Cell(Vector3 at) => ((int)MathF.Floor(at.X), (int)MathF.Floor(at.Y), (int)MathF.Floor(at.Z));

    private static bool Solid(Streamer streamer, int x, int y, int z) => Blocks.Of(streamer.BlockAt(x, y, z)).Solid;

    // An item lying about: the middle of its box, how it moves, and how far through being picked up.
    private sealed class Drop
    {
        public Block Block;
        public int Count;
        public Vector3 At;
        public Vector3 Velocity;
        public float Age;
        public float Turn;
        public ulong Entity;
        public MaterialId Material;

        // How far through flying to the player, 0 to 1, from where it was; less than 0 where it lies.
        public float Flying = -1f;
        public Vector3 From;
    }
}
