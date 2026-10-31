using System.Numerics;
using Abyss.Core;

namespace AbyssCraft;

/// <summary>
/// Nuclear bombs. One put down is armed at once: it counts <see cref="Fuse"/> seconds down on its
/// display, the digits glowing red and blinking, a beep a second and two a second for the last three,
/// flashing white for the last two, and goes off where it is, unless it is broken first. While its
/// column is not made it waits.
/// </summary>
/// <remarks>
/// <para>
/// <b>The blast</b> clears every block within <see cref="Radius"/> of it but bedrock and water,
/// sweeping out from it over half a second, its last two blocks ragged, one in three of them left;
/// plants left standing on nothing go too, and the sea floods in where it can. A bomb it reaches goes
/// off a moment after, as one a rocket reaches does. A fireball sweeps out with it, a cloud rises in a
/// column over it for five seconds and spreads at the top, the view whitens and the world's light
/// flares the nearer it is seen, and it is heard across the world. The player and the items lying near
/// are thrown away from it; in Survival the player dies within it and is hurt well past it. A few of
/// the blocks cleared drop, and the bits of two dozen kinds fly.
/// </para>
/// <para>
/// A bomb armed is saved with the world, with the seconds it has left; a blast going is not.
/// </para>
/// </remarks>
public static class Nukes
{
    /// <summary>Seconds a bomb counts down before it goes off.</summary>
    public const float Fuse = 10f;

    /// <summary>How far round it a blast clears the blocks, in meters.</summary>
    public const float Radius = 24f;

    private const float Ragged = 2f;
    private const float SweepFor = 0.5f;
    private const float Chain = 0.6f;
    private const float PushReach = Radius * 2.5f;
    private const float Push = 45f;
    private const int MostHurt = 60;
    private const int DropOneIn = 300;
    private const int MostDrops = 48;
    private const int MostBits = 24;

    // Fire bursting along the front while it sweeps and a moment after, and the cloud: how many a
    // second, how long its column takes to rise and how tall, and how long and how wide its top spreads.
    private const float FireFor = 1.1f;
    private const float FireRate = 1200f;
    private const float CloudRate = 260f;
    private const float Rises = 5f;
    private const float Tall = 42f;
    private const float Spreads = 3f;
    private const float CapWide = 24f;
    private const int Emitters = 6;

    // How far a blast is seen: whitening the view and lighting the world less the further it is.
    private const float Seen = 480f;

    // A digit's texels, three across and five down, as the display shows them.
    private static readonly string[] Font =
    [
        "####.##.##.####", ".#.##..#..#.###", "###..#####..###", "###..####..####", "#.##.####..#..#",
        "####..###..####", "####..####.####", "###..#..#..#..#", "####.#####.####", "####.####..####",
    ];

    private static readonly List<Armed> s_armed = [];
    private static readonly List<Going> s_going = [];
    private static readonly ulong[] s_fires = new ulong[Emitters];
    private static readonly ulong[] s_clouds = new ulong[Emitters];
    private static (int X, int Y, int Z, float Away)[] s_reach = [];
    private static MaterialId[] s_digits = [];
    private static MaterialId s_flash;
    private static MaterialId s_blank;
    private static MeshId s_shell;
    private static Archetype? s_archetype;
    private static PrefabId s_fire;
    private static PrefabId s_cloud;
    private static GameRandom s_random = new(1945);

    /// <summary>The bombs armed, as a save keeps them.</summary>
    public static IReadOnlyList<ArmedState> Saved =>
        [.. s_armed.Where(bomb => bomb.Placed).Select(bomb => new ArmedState(bomb.X, bomb.Y, bomb.Z, bomb.Left))];

    /// <summary>
    /// Makes what a bomb is drawn and goes off with: its display's digits, each a material over its
    /// sides, and the white it flashes; the box they are drawn on; every block a blast reaches, nearest
    /// first; and starts loading its fire and its cloud. As the game starts.
    /// </summary>
    public static void Start(World world)
    {
        // As a game on its own starts, whatever the editor's last play left here.
        s_armed.Clear();
        s_going.Clear();
        Array.Clear(s_fires);
        Array.Clear(s_clouds);
        s_random = new GameRandom(1945);
        s_archetype = world.CreateArchetype(world.Transform().Id, world.GlobalTransform().Id);
        s_fire = world.LoadPrefab(Addresses.Effects.NukeFire);
        s_cloud = world.LoadPrefab(Addresses.Effects.NukeCloud);

        s_shell = world.CreateMesh(Shell().Data);
        s_digits = new MaterialId[(int)Fuse + 1];
        for (int number = 0; number < s_digits.Length; number++)
        {
            s_digits[number] = Made(world, Display(number), AlphaKind.Mask);
        }

        byte[] white = new byte[BlockAtlas.Tile * BlockAtlas.Tile * 4];
        for (int i = 0; i < white.Length; i += 4)
        {
            (white[i], white[i + 1], white[i + 2], white[i + 3]) = (255, 255, 255, 150);
        }

        s_flash = Made(world, white, AlphaKind.Blend);
        s_blank = Made(world, new byte[white.Length], AlphaKind.Mask);
        s_reach = Reach();
    }

    /// <summary>Arms a bomb just put down at (x, y, z).</summary>
    public static void Arm(int x, int y, int z) => s_armed.Add(new Armed(x, y, z, Fuse, placed: true));

    /// <summary>
    /// A blast reaching a bomb at (x, y, z), its block cleared: it goes off a moment later where it
    /// was, sooner than it would have where it was armed already.
    /// </summary>
    public static void Reached(int x, int y, int z)
    {
        float soon = Chain + s_random.Range(0f, 0.4f);
        int at = s_armed.FindIndex(bomb => (bomb.X, bomb.Y, bomb.Z) == (x, y, z));
        if (at >= 0)
        {
            s_armed[at].Left = MathF.Min(s_armed[at].Left, soon);
            s_armed[at].Placed = false;
            return;
        }

        s_armed.Add(new Armed(x, y, z, soon, placed: false));
    }

    /// <summary>Puts back the bombs a world was saved with, armed, as it starts.</summary>
    public static void Restore(IEnumerable<ArmedState> saved)
    {
        foreach (ArmedState bomb in saved)
        {
            s_armed.Add(new Armed(bomb.X, bomb.Y, bomb.Z, Math.Clamp(bomb.Left, 0f, Fuse), placed: true));
        }
    }

    /// <summary>Takes every bomb's display away and forgets every bomb and blast, as the world is left.</summary>
    public static void Clear(World world)
    {
        CommandBuffer? commands = null;
        foreach (Armed bomb in s_armed.Where(bomb => bomb.Entity != 0))
        {
            (commands ??= world.CreateCommandBuffer()).Despawn(bomb.Entity);
        }

        if (commands is not null)
        {
            world.Apply(commands);
        }

        s_armed.Clear();
        s_going.Clear();
    }

    /// <summary>A frame of the world played: each bomb's countdown shown and heard, those at nought gone off, and each blast swept on.</summary>
    /// <param name="world">The world.</param>
    /// <param name="streamer">The blocks.</param>
    /// <param name="elapsed">Seconds since the last, which a paused world gives none of.</param>
    public static void Step(World world, Streamer streamer, float elapsed)
    {
        CommandBuffer? commands = null;
        for (int i = s_armed.Count - 1; i >= 0; i--)
        {
            Armed bomb = s_armed[i];
            bool made = streamer.Made(bomb.X + 0.5f, bomb.Z + 0.5f);
            if (bomb.Placed && made && streamer.BlockAt(bomb.X, bomb.Y, bomb.Z) != Block.Nuke)
            {
                // Broken, or blown away by what does not set it off: it is no bomb any more.
                Forget(i, ref commands, world);
                continue;
            }

            if (bomb.Placed && !made)
            {
                continue;
            }

            float was = bomb.Left;
            bomb.Left -= elapsed;
            if (bomb.Left <= 0f)
            {
                Forget(i, ref commands, world);
                GoOff(world, new Vector3(bomb.X + 0.5f, bomb.Y + 0.5f, bomb.Z + 0.5f));
                continue;
            }

            if (bomb.Placed)
            {
                Show(world, ref commands, bomb, was);
            }
        }

        if (commands is not null)
        {
            world.Apply(commands);
        }

        for (int i = s_going.Count - 1; i >= 0; i--)
        {
            if (Sweep(world, streamer, s_going[i], elapsed))
            {
                s_going.RemoveAt(i);
            }
        }
    }

    // Its display: its seconds left as digits, lit for the first seven tenths of each second; for the
    // last two, its sides flashing white eight times a second over them. Beeping each second, and each
    // half for the last three, higher.
    private static void Show(World world, ref CommandBuffer? commands, Armed bomb, float was)
    {
        int second = Math.Clamp((int)MathF.Ceiling(bomb.Left), 0, (int)Fuse);
        bool flashing = bomb.Left <= 2f && ((int)(bomb.Left * 8f) % 2) == 0;
        bool lit = second - bomb.Left < 0.7f;
        MaterialId wanted = flashing ? s_flash : lit ? s_digits[second] : s_blank;
        Vector3 middle = new(bomb.X + 0.5f, bomb.Y + 0.5f, bomb.Z + 0.5f);

        if (bomb.Entity == 0 && s_archetype is Archetype archetype)
        {
            commands ??= world.CreateCommandBuffer();
            SpawnBatch batch = commands.Spawn(archetype, 1);
            batch.GetSpan<Transform>(0)[0] = Transform.Identity with { TranslationX = bomb.X, TranslationY = bomb.Y, TranslationZ = bomb.Z };
            bomb.Entity = batch.Entities[0];
            commands.SetMesh(bomb.Entity, s_shell, wanted);
            bomb.Shown = wanted;
        }
        else if (bomb.Entity != 0 && wanted.Value != bomb.Shown.Value)
        {
            (commands ??= world.CreateCommandBuffer()).SetMesh(bomb.Entity, s_shell, wanted);
            bomb.Shown = wanted;
        }


        float halves = bomb.Left < 3f ? 2f : 1f;
        if (MathF.Ceiling(was * halves) != MathF.Ceiling(bomb.Left * halves))
        {
            Sounds.Beeped(world, middle, bomb.Left < 3f ? 1.3f : 1f);
        }
    }

    // Its display taken away and the bomb forgotten.
    private static void Forget(int at, ref CommandBuffer? commands, World world)
    {
        if (s_armed[at].Entity != 0)
        {
            (commands ??= world.CreateCommandBuffer()).Despawn(s_armed[at].Entity);
        }

        s_armed.RemoveAt(at);
    }

    // A bomb gone off at `at`: its blast begun, heard and seen, and everything near thrown and hurt.
    private static void GoOff(World world, Vector3 at)
    {
        s_going.Add(new Going(at));
        Sounds.Nuked(world, at);

        // Seen, the view whitens and the world lights, the nearer the more, and less looked away from.
        Vector3 toBlast = at - Players.Eye;
        float away = toBlast.Length();
        float seen = Math.Clamp(1f - (away / Seen), 0f, 1f);
        float looked = away > 0.01f && Vector3.Dot(Players.Facing, toBlast / away) < 0f && away > Radius ? 0.4f : 1f;
        world.Ui.Find<Hud>()?.Dazzle(seen * looked);
        Sky.Flare(seen);

        // The player thrown away from it, harder the nearer, and up; the items lying near too.
        Vector3 fromBlast = Players.Feet + new Vector3(0f, Players.Height / 2f, 0f) - at;
        float distance = fromBlast.Length();
        if (distance < PushReach)
        {
            Vector3 way = distance > 0.01f ? fromBlast / distance : Vector3.UnitY;
            float strength = Push * (1f - (distance / PushReach));
            Players.Push((way * strength) + new Vector3(0f, strength * 0.5f, 0f));
        }

        Drops.Blast(at, PushReach, Push);
        Health.Blasted(world, at, PushReach, MostHurt);
    }

    // A frame of a blast: the blocks the front has passed cleared, fire burst along it, and once it has
    // gone all the way what is left settled; the cloud rising and spreading. True once all of it is done.
    private static bool Sweep(World world, Streamer streamer, Going blast, float elapsed)
    {
        blast.Age += elapsed;
        float front = Radius * MathF.Min(1f, blast.Age / SweepFor);
        (int cx, int cy, int cz) = ((int)MathF.Floor(blast.At.X), (int)MathF.Floor(blast.At.Y), (int)MathF.Floor(blast.At.Z));
        while (blast.Next < s_reach.Length && s_reach[blast.Next].Away <= front)
        {
            (int dx, int dy, int dz, float reach) = s_reach[blast.Next++];
            if (reach > Radius - Ragged && s_random.Range(0, 3) == 0)
            {
                continue;
            }

            (int x, int y, int z) = (cx + dx, cy + dy, cz + dz);
            Block block = streamer.BlockAt(x, y, z);
            if (block is not (Block.Air or Block.Water or Block.Bedrock) && streamer.SetBlock(x, y, z, Block.Air))
            {
                blast.Cleared.Add((x, y, z, block));
                // Another bomb reached; its own block is where it went off.
                if (block == Block.Nuke && (dx, dy, dz) != (0, 0, 0))
                {
                    Reached(x, y, z);
                }
            }
        }

        if (blast.Age < FireFor)
        {
            blast.Fire += FireRate * elapsed;
            Burst(world, s_fires, s_fire, ref blast.Fire, () =>
            {
                Vector3 way = new(s_random.Range(-1f, 1f), s_random.Range(-0.4f, 1f), s_random.Range(-1f, 1f));
                way = way.LengthSquared() > 1e-4f ? Vector3.Normalize(way) : Vector3.UnitY;
                return blast.At + (way * MathF.Max(2f, front * s_random.Range(0.5f, 1f)));
            });
        }

        if (blast.Next >= s_reach.Length && !blast.Settled)
        {
            blast.Settled = true;
            Settle(world, streamer, blast);
        }

        // The cloud: a column rising over it, its head billowing wider than its stem as it goes, and
        // once it is up a wide top spreading round the head, most of what is made then.
        blast.Cloud += CloudRate * elapsed * (blast.Age < Rises ? 1f : 1.6f);
        float risen = Tall * MathF.Min(1f, blast.Age / Rises);
        float spread = MathF.Max(0f, blast.Age - Rises) / Spreads;
        Burst(world, s_clouds, s_cloud, ref blast.Cloud, () =>
        {
            int pick = s_random.Range(0, 5);
            if (pick == 0 || (spread <= 0f && pick < 3))
            {
                float up = s_random.Range(0f, risen);
                return blast.At + new Vector3(s_random.Range(-3f, 3f), up, s_random.Range(-3f, 3f));
            }

            float angle = s_random.Range(0f, MathF.Tau);
            float wide = (spread <= 0f ? 8f : CapWide * MathF.Min(1f, 0.4f + spread)) * MathF.Sqrt(s_random.Range(0f, 1f));
            return blast.At + new Vector3(MathF.Cos(angle) * wide, risen + s_random.Range(-5f, 5f), MathF.Sin(angle) * wide);
        });

        return blast.Age >= Rises + Spreads;
    }

    // What is left once the front has passed: plants and torches at the edge with nothing to hold them
    // gone with it, the sea let in, a few of the blocks dropped, and the bits of two dozen kinds flying.
    private static void Settle(World world, Streamer streamer, Going blast)
    {
        List<(int X, int Y, int Z, Block Block)> cleared = blast.Cleared;
        int under = cleared.Count;
        for (int i = 0; i < under; i++)
        {
            (int x, int y, int z, _) = cleared[i];
            streamer.LetFall(x, y, z, cleared);
        }

        int dropped = 0;
        foreach ((int x, int y, int z, Block block) in cleared)
        {
            if (y < Terrain.SeaLevel)
            {
                Sea.Opened(x, y, z);
            }

            if (dropped < MostDrops && s_random.Range(0, DropOneIn) == 0)
            {
                Drops.Burst(world, Blocks.DropOf(block), x, y, z);
                dropped++;
            }
        }

        var burst = new HashSet<Block>();
        for (int i = 0; i < cleared.Count && burst.Count < MostBits; i++)
        {
            int pick = s_random.Range(i, cleared.Count);
            (cleared[i], cleared[pick]) = (cleared[pick], cleared[i]);
            (int x, int y, int z, Block block) = cleared[i];
            if (burst.Add(block))
            {
                Bits.Burst(world, block, x, y, z, streamer.LightAround(x, y, z));
            }
        }

        Log.Info($"a bomb cleared {cleared.Count} blocks");
    }

    // As many particles as are owed, from the emitters of `prefab` in turn, each put where `where`
    // says first; none while it is still loading.
    private static void Burst(World world, ulong[] emitters, PrefabId prefab, ref float owed, Func<Vector3> where)
    {
        int count = (int)owed;
        if (count <= 0 || world.StateOf(prefab) != AssetState.Loaded)
        {
            return;
        }

        owed -= count;
        int each = Math.Max(1, count / emitters.Length);
        for (int slot = 0; slot < emitters.Length && count > 0; slot++)
        {
            Vector3 at = where();
            if (emitters[slot] == 0)
            {
                emitters[slot] = world.Instantiate(prefab, at, Quaternion.Identity);
            }

            world.WriteTransform(emitters[slot], Transform.Identity with { TranslationX = at.X, TranslationY = at.Y, TranslationZ = at.Z });
            int now = Math.Min(each, count);
            world.Particles.Emit(emitters[slot], now);
            count -= now;
        }
    }

    // Every block within a blast's radius, as steps from the block it goes off in, nearest first.
    private static (int X, int Y, int Z, float Away)[] Reach()
    {
        int reach = (int)MathF.Ceiling(Radius);
        var found = new List<(int, int, int, float)>();
        for (int y = -reach; y <= reach; y++)
        {
            for (int z = -reach; z <= reach; z++)
            {
                for (int x = -reach; x <= reach; x++)
                {
                    float away = MathF.Sqrt((x * x) + (y * y) + (z * z));
                    if (away <= Radius)
                    {
                        found.Add((x, y, z, away));
                    }
                }
            }
        }

        return [.. found.OrderBy(step => step.Item4)];
    }

    // A material over a bomb's sides showing `rgba`, its own whatever lights it, point sampled.
    private static MaterialId Made(World world, byte[] rgba, AlphaKind alpha)
    {
        ImageId image = world.CreateImage(BlockAtlas.Tile, BlockAtlas.Tile, rgba);
        world.SetImageSampling(image, new ImageSampling { Filter = ImportFilter.Point, Wrap = ImportWrap.Clamp });
        MaterialSpec spec = MaterialSpec.Default.WithTexture(image.Value);
        spec.Unlit = 1;
        spec.AlphaMode = (uint)alpha;
        MaterialId made = world.CreateMaterial(spec);
        world.Release(image);
        return made;
    }

    // The display showing `number`: its digits glowing red where the side's unlit segments are
    // (tools/BlockTextures.cs's NukeSide), the tens at x 4 and the ones at x 8, from y 6; none of the
    // rest of the side.
    private static byte[] Display(int number)
    {
        const int Size = BlockAtlas.Tile;
        byte[] rgba = new byte[Size * Size * 4];
        void Digit(int digit, int left)
        {
            for (int texel = 0; texel < 15; texel++)
            {
                if (Font[digit][texel] == '#')
                {
                    int at = (((6 + (texel / 3)) * Size) + left + (texel % 3)) * 4;
                    (rgba[at], rgba[at + 1], rgba[at + 2], rgba[at + 3]) = (255, 58, 36, 255);
                }
            }
        }

        if (number >= 10)
        {
            Digit(number / 10, 4);
        }

        Digit(number % 10, 8);
        return rgba;
    }

    // A box's four sides a hair outside a block, each showing the whole texture the right way up and
    // the right way round seen from outside: what a bomb's display is drawn on.
    private static MeshBuilder Shell()
    {
        const float Out = 0.003f;
        (float x0, float y0, float z0, float x1, float y1, float z1) = (-Out, 0f, -Out, 1f + Out, 1f, 1f + Out);
        var builder = new MeshBuilder();
        ReadOnlySpan<float> uvs = [0f, 1f, 1f, 1f, 1f, 0f, 0f, 0f];
        ReadOnlySpan<float> shades = [1f, 1f, 1f, 1f];

        // Each side's corners counterclockwise seen from outside: its bottom left, bottom right, top
        // right and top left.
        builder.Quad([x0, y0, z1, x1, y0, z1, x1, y1, z1, x0, y1, z1], 0f, 0f, 1f, uvs, shades);
        builder.Quad([x1, y0, z0, x0, y0, z0, x0, y1, z0, x1, y1, z0], 0f, 0f, -1f, uvs, shades);
        builder.Quad([x1, y0, z1, x1, y0, z0, x1, y1, z0, x1, y1, z1], 1f, 0f, 0f, uvs, shades);
        builder.Quad([x0, y0, z0, x0, y0, z1, x0, y1, z1, x0, y1, z0], -1f, 0f, 0f, uvs, shades);
        return builder;
    }

    // A bomb armed: where, how long it has left, whether it is still a block put down or one a blast
    // reached, and its display: the entity, and the material it shows.
    private sealed class Armed(int x, int y, int z, float left, bool placed)
    {
        public int X { get; } = x;

        public int Y { get; } = y;

        public int Z { get; } = z;

        public float Left { get; set; } = left;

        public bool Placed { get; set; } = placed;

        public ulong Entity { get; set; }

        public MaterialId Shown { get; set; }
    }

    // A blast going: where, for how long, how far through the blocks it reaches it has got, what it
    // cleared, whether what is left has settled, and the fire and cloud owed since the last frame.
    private sealed class Going(Vector3 at)
    {
        public Vector3 At { get; } = at;

        public float Age { get; set; }

        public int Next { get; set; }

        public List<(int X, int Y, int Z, Block Block)> Cleared { get; } = new(65536);

        public bool Settled { get; set; }

        public float Fire;

        public float Cloud;
    }
}
