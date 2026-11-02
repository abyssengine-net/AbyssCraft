using System.Numerics;
using Abyss.Core;

namespace AbyssCraft;

/// <summary>
/// The clouds: a layer of blocks of cloud twelve blocks across and four deep at height 192, where a
/// noise of the world's seed says, drifting east at 0.6 blocks a second. White by day, warm at dusk
/// and a dark grey-blue by night, their tops lightest and their undersides darkest; drawn by the
/// game's own shader (shaders/clouds.wgsl), which fades them into the sky behind them by how far across
/// from the eye they are rather than leaving them to the fog, which at a short view distance would
/// hide them overhead. A square of them round the eye is meshed again as the eye or the drift takes
/// it a cloud's width on; they cast no shadow, and are not drawn with the eye under water.
/// </summary>
public static class Clouds
{
    /// <summary>The height of the clouds' undersides.</summary>
    public const int Height = 192;

    // A cloud's width and depth, and how many clouds out from the eye's are meshed, each way.
    private const int Cell = 12;
    private const int Depth = 4;
    private const int Reach = 17;

    // How fast they drift east, in blocks a second.
    private const float Drift = 0.6f;

    // How far across from the eye they start to fade into the sky, and where they are gone: a cloud
    // short of the square's edge, wherever in its cloud the eye is.
    private const float FadeFrom = 112f;
    private const float FadeTo = (Reach - 1) * Cell;

    // Where the noise is over this, a cloud is.
    private const float Threshold = 0.18f;

    private static readonly Vector3 DayCloud = new(1f, 1f, 1f);
    private static readonly Vector3 DuskCloud = new(1f, 0.74f, 0.6f);
    private static readonly Vector3 NightCloud = new(0.09f, 0.1f, 0.15f);

    private static ulong s_entity;
    private static MeshId s_mesh;
    private static MaterialId s_material;
    private static Noise? s_noise;
    private static int s_seed;
    private static float s_drift;
    private static (int X, int Z) s_meshed;
    private static bool s_shown;
    private static Vector4 s_color;

    /// <summary>Makes the clouds' material and entity, hidden until a world is played.</summary>
    public static void Start(World world)
    {
        (s_entity, s_mesh, s_noise, s_shown, s_color) = (0, default, null, false, default);
        s_material = world.CreateMaterial(world.LoadShader(Shaders.Clouds));
        CommandBuffer commands = world.CreateCommandBuffer();
        SpawnBatch batch = commands.Spawn(world.CreateArchetype(world.Transform().Id, world.GlobalTransform().Id), 1);
        batch.GetSpan<Transform>(0)[0] = Transform.Identity;
        s_entity = batch.Entities[0];
        world.Apply(commands);
        if (world.ComponentByName("NotShadowCaster") is ComponentId unshadowed)
        {
            world.AddComponent(s_entity, unshadowed);
        }

        world.SetVisibility(s_entity, EntityVisibility.Hidden);
    }

    /// <summary>Hides the clouds: no world is played. The next world's start where its seed puts them.</summary>
    public static void Hide(World world)
    {
        if (s_entity != 0)
        {
            world.SetVisibility(s_entity, EntityVisibility.Hidden);
        }

        (s_shown, s_noise) = (false, null);
    }

    /// <summary>
    /// A frame of the clouds of the world made from <paramref name="seed"/>: drifted on as long as the
    /// game's clock moved, meshed again round the eye where they have to be, colored for the time of
    /// day and faded into <paramref name="sky"/> where each is seen; hidden while <paramref name="under"/> water.
    /// </summary>
    public static void Step(World world, int seed, CameraSky sky, bool under)
    {
        if (s_entity == 0)
        {
            return;
        }

        if (s_noise is null || seed != s_seed)
        {
            s_noise = new Noise(seed + 1010) { Frequency = 1f / 5, Fractal = NoiseFractal.Fbm, Octaves = 2 };
            (s_seed, s_drift, s_meshed) = (seed, 0f, (int.MinValue, int.MinValue));
        }

        s_drift += world.Time.DeltaTime * Drift;
        Vector3 eye = Players.Eye;
        (int X, int Z) corner = ((int)MathF.Floor((eye.X - s_drift) / Cell) - Reach, (int)MathF.Floor(eye.Z / Cell) - Reach);
        if (corner != s_meshed)
        {
            s_meshed = corner;
            Remesh(world, corner);
        }

        bool shown = !under && s_mesh.Value != 0;
        if (shown != s_shown)
        {
            world.SetVisibility(s_entity, shown ? EntityVisibility.Visible : EntityVisibility.Hidden);
            s_shown = shown;
        }

        if (!shown)
        {
            return;
        }

        world.WriteTransform(s_entity, Transform.Identity with { TranslationX = s_drift });
        Vector3 lit = Vector3.Lerp(Vector3.Lerp(NightCloud, DayCloud, Sky.Daylight), DuskCloud, 0.6f * Sky.Dusk * Sky.Daylight);
        var color = new Vector4(Linear(lit.X), Linear(lit.Y), Linear(lit.Z), 1f);
        if (Vector4.DistanceSquared(color, s_color) > 1e-6f)
        {
            s_color = color;
            world.SetVector(s_material, "cloud", color);
        }

        world.SetVector(s_material, "sky", new Vector4(Linear(sky.Horizon.X), Linear(sky.Horizon.Y), Linear(sky.Horizon.Z), 1f));
        world.SetVector(s_material, "top", new Vector4(Linear(sky.Top.X), Linear(sky.Top.Y), Linear(sky.Top.Z), 1f));
        world.SetVector(s_material, "eye", new Vector4(eye.X, eye.Z, FadeFrom, FadeTo));
        world.SetVector(s_material, "seen", new Vector4(eye.Y, sky.HorizonReach * (MathF.PI / 180f), 0f, 0f));
        world.SetVector(s_material, "toward", new Vector4(Sky.Toward, sky.SunExponent));
        world.SetVector(s_material, "glow", new Vector4(Sky.GlowSeen, 0f));
    }

    // The clouds of the square of cells whose least corner is `corner`, in the clouds' own space,
    // which the drift moves east: each a box with its top and underside, and the sides no cloud is
    // beside.
    private static void Remesh(World world, (int X, int Z) corner)
    {
        const int Side = (2 * Reach) + 1;
        Noise noise = s_noise!.Value;
        bool[] filled = new bool[(Side + 2) * (Side + 2)];
        for (int z = 0; z < Side + 2; z++)
        {
            for (int x = 0; x < Side + 2; x++)
            {
                filled[(z * (Side + 2)) + x] = noise.Sample(corner.X + x - 1, corner.Z + z - 1) > Threshold;
            }
        }

        bool Cloud(int x, int z) => filled[((z + 1) * (Side + 2)) + x + 1];

        var into = new MeshBuilder();
        float[] corners = new float[12], uvs = new float[8], shades = new float[4];
        const float Bottom = Height, Top = Height + Depth;
        for (int z = 0; z < Side; z++)
        {
            for (int x = 0; x < Side; x++)
            {
                if (!Cloud(x, z))
                {
                    continue;
                }

                float x0 = (corner.X + x) * Cell, x1 = x0 + Cell, z0 = (corner.Z + z) * Cell, z1 = z0 + Cell;
                Face(into, [x0, Top, z1, x1, Top, z1, x1, Top, z0, x0, Top, z0], 0f, 1f, 0f, 1f);
                Face(into, [x0, Bottom, z0, x1, Bottom, z0, x1, Bottom, z1, x0, Bottom, z1], 0f, -1f, 0f, 0.7f);
                if (!Cloud(x + 1, z))
                {
                    Face(into, [x1, Bottom, z1, x1, Bottom, z0, x1, Top, z0, x1, Top, z1], 1f, 0f, 0f, 0.9f);
                }

                if (!Cloud(x - 1, z))
                {
                    Face(into, [x0, Bottom, z0, x0, Bottom, z1, x0, Top, z1, x0, Top, z0], -1f, 0f, 0f, 0.9f);
                }

                if (!Cloud(x, z + 1))
                {
                    Face(into, [x0, Bottom, z1, x1, Bottom, z1, x1, Top, z1, x0, Top, z1], 0f, 0f, 1f, 0.8f);
                }

                if (!Cloud(x, z - 1))
                {
                    Face(into, [x1, Bottom, z0, x0, Bottom, z0, x0, Top, z0, x1, Top, z0], 0f, 0f, -1f, 0.8f);
                }
            }
        }

        if (into.IsEmpty)
        {
            if (s_mesh.Value != 0)
            {
                world.Release(s_mesh);
                s_mesh = default;
            }

            return;
        }

        if (s_mesh.Value != 0)
        {
            world.UpdateMesh(s_mesh, into.Data);
            return;
        }

        s_mesh = world.CreateMesh(into.Data);
        CommandBuffer commands = world.CreateCommandBuffer();
        commands.SetMesh(s_entity, s_mesh, s_material);
        world.Apply(commands);

        void Face(MeshBuilder builder, ReadOnlySpan<float> at, float nx, float ny, float nz, float shade)
        {
            at.CopyTo(corners);
            Array.Fill(shades, shade);
            builder.Quad(corners, nx, ny, nz, uvs, shades);
        }
    }

    // An sRGB channel as the light it stands for, as a shader's colors are.
    private static float Linear(float srgb) => srgb <= 0.04045f ? srgb / 12.92f : MathF.Pow((srgb + 0.055f) / 1.055f, 2.4f);
}
