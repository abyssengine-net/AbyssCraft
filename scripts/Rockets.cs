using System.Numerics;
using System.Runtime.Intrinsics;
using Abyss.Core;

namespace AbyssCraft;

/// <summary>
/// Rockets, shot from the hand with Use where blocks would be placed: each flies straight along the
/// way the player looks, trailing smoke, and goes off at the first thing it meets — or after
/// <see cref="Fuse"/> seconds, shot into the sky — clearing the blocks round it.
/// </summary>
/// <remarks>
/// <para>
/// <b>The blast</b> clears every block within <see cref="Radius"/> of it but bedrock and water, its
/// last block and a half ragged, one in three of them left; plants left standing on nothing go too.
/// One cleared block in eight drops its item; the sea floods in where it can; a bomb it reaches goes
/// off a moment after (<see cref="Nukes"/>). Fire and smoke burst out, the bits of a dozen of the
/// blocks fly, it is heard far off, and the player and the items lying near are thrown away from it,
/// the player hurt in Survival, up to eight hearts at its middle.
/// </para>
/// <para>
/// A rocket flying is two crossed planes of its own picture, as an item is, turned along its way.
/// What flies is not saved with the world.
/// </para>
/// </remarks>
public static class Rockets
{
    /// <summary>How fast a rocket flies, in meters a second.</summary>
    public const float Speed = 30f;

    /// <summary>Seconds a rocket flies before it goes off where it is.</summary>
    public const float Fuse = 4f;

    /// <summary>How far round it a blast clears the blocks, in meters.</summary>
    public const float Radius = 6.5f;

    /// <summary>Seconds between rockets shot while Use is held.</summary>
    public const float FireEvery = 0.5f;

    private const float Length = 0.7f;
    private const float Ragged = 1.5f;
    private const int DropOneIn = 8;
    private const int MostBits = 12;
    private const float PushReach = Radius * 1.5f;
    private const float Push = 16f;
    private const int MostHurt = 16;
    private const int FireCount = 90;
    private const int SmokeCount = 60;
    private const float SmokeLingers = 1.6f;

    private static readonly List<Flying> s_flying = [];
    private static readonly List<(ulong Emitter, float Left)> s_fading = [];
    private static MeshId s_mesh;
    private static BlockAtlas? s_atlas;
    private static Archetype? s_archetype;
    private static PrefabId s_smoke;
    private static PrefabId s_fire;
    private static PrefabId s_cloud;
    private static ulong s_fireEmitter;
    private static ulong s_cloudEmitter;
    private static GameRandom s_random = new(1);

    /// <summary>Makes what a rocket is drawn with and starts loading its smoke and its blast: as the game starts.</summary>
    public static void Start(World world, BlockAtlas atlas)
    {
        // As a game on its own starts, whatever the editor's last play left here.
        s_flying.Clear();
        s_fading.Clear();
        s_mesh = world.CreateMesh(Mesher.Item(Blocks.Of(Block.Rocket), atlas, Length).Data);
        s_atlas = atlas;
        s_archetype = world.CreateArchetype(world.Transform().Id, world.GlobalTransform().Id);
        s_smoke = world.LoadPrefab(Addresses.Effects.RocketSmoke);
        s_fire = world.LoadPrefab(Addresses.Effects.ExplosionFire);
        s_cloud = world.LoadPrefab(Addresses.Effects.ExplosionSmoke);
        (s_fireEmitter, s_cloudEmitter, s_random) = (0, 0, new GameRandom(20261031));
    }

    /// <summary>A rocket shot from <paramref name="from"/> along <paramref name="way"/>: heard, and flying from just in front.</summary>
    public static void Fire(World world, Vector3 from, Vector3 way)
    {
        if (s_archetype is not Archetype archetype || way == Vector3.Zero)
        {
            return;
        }

        way = Vector3.Normalize(way);
        Vector3 at = from + (way * 0.6f);
        CommandBuffer commands = world.CreateCommandBuffer();
        SpawnBatch batch = commands.Spawn(archetype, 1);
        batch.GetSpan<Transform>(0)[0] = Placed(at, way);
        ulong rocket = batch.Entities[0];
        MaterialId lit = s_atlas?.Lit(world, BlockLayer.Cutout, new Light(1f, 0f, 0f), glows: false) ?? default;
        commands.SetMesh(rocket, s_mesh, lit);
        world.Apply(commands);

        ulong smoke = world.StateOf(s_smoke) == AssetState.Loaded ? world.Instantiate(s_smoke, Tail(at, way), Quaternion.Identity) : 0;
        s_flying.Add(new Flying { Rocket = rocket, Smoke = smoke, At = at, Way = way, Material = lit });
        Sounds.Launched(world, from);
    }

    /// <summary>A frame of the world played: every rocket flown on, and gone off where it meets something or its fuse runs out.</summary>
    /// <param name="world">The world.</param>
    /// <param name="streamer">The blocks.</param>
    /// <param name="elapsed">Seconds since the last, which a paused world gives none of.</param>
    public static void Step(World world, Streamer streamer, float elapsed)
    {
        if (elapsed <= 0f)
        {
            return;
        }

        CommandBuffer? commands = null;

        // A trail's smoke left to thin out after its rocket went off, then taken away.
        for (int i = s_fading.Count - 1; i >= 0; i--)
        {
            (ulong emitter, float left) = s_fading[i];
            if (left - elapsed > 0f)
            {
                s_fading[i] = (emitter, left - elapsed);
                continue;
            }

            (commands ??= world.CreateCommandBuffer()).Despawn(emitter);
            s_fading.RemoveAt(i);
        }

        for (int i = s_flying.Count - 1; i >= 0; i--)
        {
            Flying flying = s_flying[i];
            flying.Age += elapsed;
            float reach = Speed * elapsed;

            // What it meets this frame, if anything: it goes off at the face it reaches.
            Target? met = Hands.Cast(streamer, flying.At, flying.Way, reach);
            if (met is not null || flying.Age >= Fuse)
            {
                Vector3 where = met is Target hit
                    ? new Vector3(hit.X + 0.5f + (hit.Nx * 0.5f), hit.Y + 0.5f + (hit.Ny * 0.5f), hit.Z + 0.5f + (hit.Nz * 0.5f))
                    : flying.At + (flying.Way * reach);
                (commands ??= world.CreateCommandBuffer()).Despawn(flying.Rocket);
                if (flying.Smoke != 0)
                {
                    world.Particles.Stop(flying.Smoke);
                    s_fading.Add((flying.Smoke, SmokeLingers));
                }

                s_flying.RemoveAt(i);
                Explode(world, streamer, where);
                continue;
            }

            flying.At += flying.Way * reach;
            world.WriteTransform(flying.Rocket, Placed(flying.At, flying.Way));

            // Lit as the blocks it flies past are.
            if (s_atlas is BlockAtlas atlas)
            {
                Light light = streamer.LightAt((int)MathF.Floor(flying.At.X), (int)MathF.Floor(flying.At.Y), (int)MathF.Floor(flying.At.Z));
                MaterialId lit = atlas.Lit(world, BlockLayer.Cutout, light, glows: false);
                if (lit != flying.Material)
                {
                    flying.Material = lit;
                    (commands ??= world.CreateCommandBuffer()).SetMesh(flying.Rocket, s_mesh, lit);
                }
            }
            if (flying.Smoke != 0)
            {
                Vector3 tail = Tail(flying.At, flying.Way);
                world.WriteTransform(flying.Smoke, Transform.Identity with { TranslationX = tail.X, TranslationY = tail.Y, TranslationZ = tail.Z });
            }
        }

        if (commands is not null)
        {
            world.Apply(commands);
        }
    }

    /// <summary>Takes every rocket flying away, as the world is left.</summary>
    public static void Clear(World world)
    {
        if (s_flying.Count == 0 && s_fading.Count == 0)
        {
            return;
        }

        CommandBuffer commands = world.CreateCommandBuffer();
        foreach (Flying flying in s_flying)
        {
            commands.Despawn(flying.Rocket);
            if (flying.Smoke != 0)
            {
                commands.Despawn(flying.Smoke);
            }
        }

        foreach ((ulong emitter, _) in s_fading)
        {
            commands.Despawn(emitter);
        }

        world.Apply(commands);
        s_flying.Clear();
        s_fading.Clear();
    }

    // A blast at `at`: the blocks round it cleared, what is left over dropped and flying, and
    // everything near thrown away from it.
    private static void Explode(World world, Streamer streamer, Vector3 at)
    {
        int reach = (int)MathF.Ceiling(Radius);
        (int cx, int cy, int cz) = ((int)MathF.Floor(at.X), (int)MathF.Floor(at.Y), (int)MathF.Floor(at.Z));
        var cleared = new List<(int X, int Y, int Z, Block Block)>();
        for (int y = cy - reach; y <= cy + reach; y++)
        {
            for (int z = cz - reach; z <= cz + reach; z++)
            {
                for (int x = cx - reach; x <= cx + reach; x++)
                {
                    float away = Vector3.Distance(new Vector3(x + 0.5f, y + 0.5f, z + 0.5f), at);
                    if (away > Radius || (away > Radius - Ragged && s_random.Range(0, 3) == 0))
                    {
                        continue;
                    }

                    Block block = streamer.BlockAt(x, y, z);
                    if (block is not (Block.Air or Block.Water or Block.Bedrock) && streamer.SetBlock(x, y, z, Block.Air))
                    {
                        cleared.Add((x, y, z, block));
                        if (block == Block.Nuke)
                        {
                            Nukes.Reached(x, y, z);
                        }
                    }
                }
            }
        }

        // Plants and torches at the edge left with nothing to hold them go with what held them up.
        int under = cleared.Count;
        for (int i = 0; i < under; i++)
        {
            (int x, int y, int z, _) = cleared[i];
            streamer.LetFall(x, y, z, cleared);
        }

        foreach ((int x, int y, int z, Block block) in cleared)
        {
            Sea.Opened(x, y, z);
            if (s_random.Range(0, DropOneIn) == 0)
            {
                Drops.Burst(world, Blocks.DropOf(block), x, y, z);
            }
        }

        // The bits of up to a dozen of them, picked at random, one of each kind as each kind's bits come
        // from one emitter, shaded as deep under the sky as each was.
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

        Burst(world, ref s_fireEmitter, s_fire, at, FireCount);
        Burst(world, ref s_cloudEmitter, s_cloud, at, SmokeCount);
        Sounds.Exploded(world, at);

        // The player thrown away from it, harder the nearer, and a little up; the items lying near too.
        Vector3 fromBlast = Players.Feet + new Vector3(0f, Players.Height / 2f, 0f) - at;
        float distance = fromBlast.Length();
        if (distance < PushReach)
        {
            Vector3 way = distance > 0.01f ? fromBlast / distance : Vector3.UnitY;
            float strength = Push * (1f - (distance / PushReach));
            Players.Push((way * strength) + new Vector3(0f, strength * 0.4f, 0f));
        }

        Drops.Blast(at, PushReach, Push);
        Health.Blasted(world, at, PushReach, MostHurt);
    }

    // One of the blast's emitters, made where it first goes off and moved to each after, `count` of
    // its particles from it; none while its prefab is still loading.
    private static void Burst(World world, ref ulong emitter, PrefabId prefab, Vector3 at, int count)
    {
        if (world.StateOf(prefab) != AssetState.Loaded)
        {
            return;
        }

        if (emitter == 0)
        {
            emitter = world.Instantiate(prefab, at, Quaternion.Identity);
        }

        world.WriteTransform(emitter, Transform.Identity with { TranslationX = at.X, TranslationY = at.Y, TranslationZ = at.Z });
        world.Particles.Emit(emitter, count);
    }

    // Where a rocket at `at` flying along `way` is drawn: its picture's up turned to its way.
    private static Transform Placed(Vector3 at, Vector3 way)
    {
        Quaternion turned = Vector3.Dot(way, Vector3.UnitY) < -0.9999f
            ? Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI)
            : Quaternion.Normalize(new Quaternion(Vector3.Cross(Vector3.UnitY, way), 1f + Vector3.Dot(Vector3.UnitY, way)));
        Transform placed = Transform.Identity with { TranslationX = at.X, TranslationY = at.Y, TranslationZ = at.Z };
        placed.Rotation = Vector128.Create(turned.X, turned.Y, turned.Z, turned.W);
        return placed;
    }

    // Where its smoke comes from: its nozzle, half its length behind it.
    private static Vector3 Tail(Vector3 at, Vector3 way) => at - (way * (Length / 2f));

    // A rocket in flight: what is drawn, its smoke, where it is, which way it goes and for how long.
    private sealed class Flying
    {
        public ulong Rocket;
        public ulong Smoke;
        public Vector3 At;
        public Vector3 Way;
        public float Age;
        public MaterialId Material;
    }
}
