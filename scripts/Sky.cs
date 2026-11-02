using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using Abyss.Core;

namespace AbyssCraft;

/// <summary>
/// Makes the directional light it is on the sun by day and the moon by night: turned, colored and
/// dimmed through the day by <see cref="Sky"/>, so the light, the shadows and the discs in the sky
/// agree.
/// </summary>
[AbyssComponent]
[StructLayout(LayoutKind.Sequential)]
public partial struct Sun
{
    /// <summary>How far from the eye the sun and the moon are drawn, in meters: past everything the world draws and its fog, short of the camera's far plane.</summary>
    [Tooltip("How far from the eye the sun and the moon are drawn, in meters: past everything the world draws and its fog, short of the camera's far plane.")]
    public float Distance = 500f;

    /// <summary>How wide the sun and the moon look, in degrees of the view.</summary>
    [Tooltip("How wide the sun and the moon look, in degrees of the view.")]
    public float Degrees = 10f;
}

/// <summary>
/// The sky through a day of twenty minutes. The sun rises in the east, crosses the southern sky and
/// sets in the west, and the moon follows it round; the one light the world is lit by shines from
/// whichever is up, warm low in the sky, cold by night, and the light everything is seen by besides
/// fades with it. The sky deepens from its horizon, which the fog fades into, to straight up, and
/// glows round the sun and the moon as the fog does; it goes from blue through orange at dusk to
/// night, and the stars come out, turning with it. The sun, drawn brighter than white, shines; the
/// sun, the moon and the stars are squares drawn by the game's own shaders, which no fog reaches,
/// kept round the eye so they are never reached.
/// </summary>
public static class Sky
{
    /// <summary>How long a day is, sunrise to sunrise, in seconds: the genre's twenty minutes.</summary>
    public const float DayLength = 1200f;

    /// <summary>When a new world starts, as a share of a day from sunrise: just after it.</summary>
    public const float Morning = 0.02f;

    // How far south of overhead the sun's and the moon's path leans: they cross the southern sky.
    private const float Lean = 0.35f;

    // How far the light turns at a time, as a share of a day: a quarter of a degree, every five
    // sixths of a second. Turned a little at every frame, as the sun and the moon are, every shadow's
    // edge crawled with it, its pixels in the light at one frame and in the shadow at the next; a
    // step at a time, the shadows stand still between the steps.
    private const float LightStep = 1f / 1440f;

    // How strong the sun is at its highest, in lux, and the moon; and the light everything is seen
    // by besides, by day and by night, in candela a square meter.
    private const float SunLux = 2000f;
    private const float MoonLux = 160f;
    private const float DayAmbient = 500f;
    private const float NightAmbient = 50f;

    // A bomb's flare at its height, and how long it takes to fade.
    private const float FlareAmbient = 10000f;
    private const float FlareFades = 3f;

    private const int StarCount = 700;

    // How far above the horizon its color reaches, in degrees, before the sky is all its top's.
    private const float HorizonReach = 60f;

    // How tight the glow round the sun is by day, and round it low in the sky and round the moon.
    private const float DayGlowExponent = 24f;
    private const float LowGlowExponent = 6f;

    // What the camera sees a lux of light as, at Bevy's exposure it starts with (EV100 9.7).
    private static readonly float Exposure = MathF.Pow(2f, -9.7f) / 1.2f;

    // How much brighter than white the sun is drawn, so it shines, and the moon.
    private const float SunShine = 4f;
    private const float MoonShine = 1.1f;

    private static readonly Vector3 DaySky = new(0.6f, 0.76f, 0.98f);
    private static readonly Vector3 DuskSky = new(0.95f, 0.56f, 0.38f);
    private static readonly Vector3 NightSky = new(0.02f, 0.03f, 0.07f);
    private static readonly Vector3 DayTop = new(0.3f, 0.5f, 0.92f);
    private static readonly Vector3 DuskTop = new(0.32f, 0.33f, 0.62f);
    private static readonly Vector3 NightTop = new(0.004f, 0.008f, 0.03f);

    // The sky's and the fog's glow round the sun by day and low in the sky, and round the moon:
    // sRGB, alpha how strong, times the light's own color and strength.
    private static readonly Vector4 DayGlow = new(1f, 0.96f, 0.86f, 0.12f);
    private static readonly Vector4 LowGlow = new(1f, 0.62f, 0.32f, 1f);
    private static readonly Vector4 MoonGlow = new(0.7f, 0.78f, 1f, 0.5f);
    private static readonly Vector3 HighSun = new(1f, 0.97f, 0.9f);
    private static readonly Vector3 LowSun = new(1f, 0.66f, 0.4f);
    private static readonly Vector3 MoonLight = new(0.62f, 0.72f, 1f);
    private static readonly Vector3 DayAmbientColor = new(0.86f, 0.9f, 1f);
    private static readonly Vector3 NightAmbientColor = new(0.45f, 0.55f, 0.9f);
    private static readonly Vector3 FlareColor = new(1f, 0.93f, 0.8f);

    private static ulong s_light;
    private static ulong s_sun;
    private static ulong s_moon;
    private static ulong s_stars;
    private static MaterialId s_sunMaterial;
    private static MaterialId s_starMaterial;
    private static Sun s_sizes = new();
    private static (bool Sun, bool Moon, bool Stars) s_shown;
    private static float s_warmth = -1f;
    private static float s_shine = -1f;
    private static float s_lightTurn = float.NaN;
    private static float s_flare;

    /// <summary>The time of day, as a share of a day from sunrise: a quarter is noon, a half sunset, three quarters midnight.</summary>
    public static float Time { get; set; } = Morning;

    /// <summary>The sky's color at the horizon now, sRGB: what the fog fades the world into.</summary>
    public static Vector3 Color { get; private set; } = DaySky;

    /// <summary>The sky's color straight up now, sRGB.</summary>
    public static Vector3 Top { get; private set; } = DayTop;

    /// <summary>The glow round the sun or the moon now, sRGB, alpha how strong: the sky's and the fog's.</summary>
    public static Vector4 Glow { get; private set; } = DayGlow;

    /// <summary>How tight <see cref="Glow"/> is now: higher, smaller.</summary>
    public static float GlowExponent { get; private set; } = DayGlowExponent;

    /// <summary>Which way the light the sky glows round is now, from the eye: the sun, or the moon once the sun is down.</summary>
    public static Vector3 Toward { get; private set; } = Vector3.UnitY;

    /// <summary>What the glow adds to the sky looking straight at <see cref="Toward"/>, in linear light as the camera sees it.</summary>
    public static Vector3 GlowSeen { get; private set; }

    /// <summary>The sky now, as a camera draws it: its colors, its glow, and its horizon's reach.</summary>
    public static CameraSky Drawn => new(Top, Color, Color, Glow, GlowExponent, HorizonReach);

    /// <summary>The sky behind the title and its menus: a clear day's.</summary>
    public static CameraSky Title => CameraSky.Gradient(DayTop, DaySky, DaySky, HorizonReach);

    /// <summary>How much of the day's light there is, from 0 at night to 1 by day.</summary>
    public static float Daylight { get; private set; } = 1f;

    /// <summary>How near sunrise or sunset it is, from 0 with the sun well up or down to 1 with it on the horizon.</summary>
    public static float Dusk { get; private set; }

    /// <summary>The time of day on a clock whose day starts at six in the morning, as the genre's does.</summary>
    public static string Clock
    {
        get
        {
            int minutes = (int)(((Time * 24f) + 6f) * 60f) % (24 * 60);
            return string.Create(CultureInfo.InvariantCulture, $"{minutes / 60:00}:{minutes % 60:00}");
        }
    }

    /// <summary>A bomb gone off, seen by <paramref name="strength"/> from 0 to 1: everything lit warm white a moment, fading.</summary>
    public static void Flare(float strength) => s_flare = MathF.Max(s_flare, Math.Clamp(strength, 0f, 1f));

    /// <summary>Adds the system that finds the light the sun and the moon shine with.</summary>
    public static void Add(Schedule schedule)
    {
        ComponentType<Sun> sun = schedule.World.Component<Sun>();

        // Whatever the last play left here, as a game on its own starts.
        (s_light, s_sun, s_moon, s_stars, s_sizes, s_shown) = (0, 0, 0, 0, new Sun(), default);
        (s_warmth, s_shine, Time, Color, Daylight, Dusk) = (-1f, -1f, Morning, DaySky, 1f, 0f);
        (Top, Glow, GlowExponent, Toward, GlowSeen) = (DayTop, DayGlow, DayGlowExponent, Vector3.UnitY, Vector3.Zero);
        (s_lightTurn, s_flare) = (float.NaN, 0f);

        schedule.Add("Sun", [sun.Read()], context =>
        {
            foreach (Chunk chunk in context.Chunks)
            {
                ReadOnlySpan<Sun> suns = chunk.GetReadOnlySpan<Sun>(0);
                for (int i = 0; i < suns.Length; i++)
                {
                    (s_light, s_sizes) = (chunk.Entities[i], suns[i]);
                }
            }
        });
    }

    /// <summary>Makes the sun, the moon and the stars, hidden until a world is played.</summary>
    public static void Start(World world)
    {
        MeshId square = world.CreateMesh(new MeshData
        {
            Positions = [-0.5f, -0.5f, 0f, 0.5f, -0.5f, 0f, 0.5f, 0.5f, 0f, -0.5f, 0.5f, 0f],
            Normals = [0f, 0f, 1f, 0f, 0f, 1f, 0f, 0f, 1f, 0f, 0f, 1f],
            Uvs = [0f, 0f, 1f, 0f, 1f, 1f, 0f, 1f],
            Indices = [0, 1, 2, 0, 2, 3],
        });

        ShaderId disc = world.LoadShader(Shaders.Sun);
        s_sunMaterial = world.CreateMaterial(disc);
        world.SetFloat(s_sunMaterial, "shine", SunShine);

        // The moon is the sun's square in greys, pale in the middle, a little brighter than white.
        MaterialId moonMaterial = world.CreateMaterial(disc);
        world.SetVector(moonMaterial, "core", new Vector4(0.88f, 0.9f, 0.94f, 1f));
        world.SetVector(moonMaterial, "middle", new Vector4(0.76f, 0.79f, 0.86f, 1f));
        world.SetVector(moonMaterial, "rim", new Vector4(0.56f, 0.6f, 0.68f, 1f));
        world.SetFloat(moonMaterial, "shine", MoonShine);

        // The stars are added to the sky behind them, whatever its color there.
        MeshId stars = world.CreateMesh(StarMesh());
        s_starMaterial = world.CreateMaterial(world.LoadShader(Shaders.Stars));
        world.SetAlphaMode(s_starMaterial, AlphaKind.Add);

        s_sun = Spawn(world, square, s_sunMaterial);
        s_moon = Spawn(world, square, moonMaterial);
        s_stars = Spawn(world, stars, s_starMaterial);
        world.Release(square);
        world.Release(stars);
        s_shown = default;
    }

    /// <summary>Hides the sun, the moon and the stars: no world is played.</summary>
    public static void Hide(World world)
    {
        foreach (ulong drawn in new[] { s_sun, s_moon, s_stars })
        {
            if (drawn != 0)
            {
                world.SetVisibility(drawn, EntityVisibility.Hidden);
            }
        }

        s_shown = default;
    }

    /// <summary>
    /// A frame of the sky: the day moved on as long as the game's clock moved, the light turned,
    /// colored and dimmed with it, and the sun, the moon and the stars put round the eye.
    /// </summary>
    public static void Step(World world)
    {
        Time = (Time + (world.Time.DeltaTime / DayLength)) % 1f;
        float turn = Time * MathF.Tau;
        Vector3 toSun = Vector3.Normalize(new Vector3(MathF.Cos(turn), MathF.Sin(turn), Lean));
        float high = toSun.Y;

        Daylight = SmoothStep(-0.18f, 0.12f, high);
        Dusk = MathF.Exp(-(high / 0.14f) * (high / 0.14f));
        Color = Vector3.Lerp(Vector3.Lerp(NightSky, DaySky, Daylight), DuskSky, 0.5f * Dusk);
        Top = Vector3.Lerp(Vector3.Lerp(NightTop, DayTop, Daylight), DuskTop, 0.35f * Dusk);

        // The glow round the sun, wide and orange low in the sky, round the moon once the sun is down:
        // whichever the light shines from, which the glow is worked out toward.
        float low = 1f - SmoothStep(0f, 0.3f, high);
        (Glow, GlowExponent) = high > -0.06f
            ? (Vector4.Lerp(DayGlow, LowGlow, low), DayGlowExponent + ((LowGlowExponent - DayGlowExponent) * low))
            : (MoonGlow, LowGlowExponent);

        if (s_light != 0)
        {
            // The sun's light while it is up and a little after; then the moon's, opposite it,
            // turned a step at a time (LightStep), the moon's half a turn on from the sun's.
            bool sunUp = high > -0.06f;
            float lightTurn = (MathF.Round(Time / LightStep) * LightStep) + (sunUp ? 0f : 0.5f);
            if (lightTurn != s_lightTurn)
            {
                s_lightTurn = lightTurn;
                float angle = lightTurn * MathF.Tau;
                Quaternion shining = Facing(-Vector3.Normalize(new Vector3(MathF.Cos(angle), MathF.Sin(angle), sunUp ? Lean : -Lean)));
                world.WriteTransform(s_light, Transform.Identity with { RotationX = shining.X, RotationY = shining.Y, RotationZ = shining.Z, RotationW = shining.W });
            }

            Vector3 color = sunUp ? Vector3.Lerp(LowSun, HighSun, SmoothStep(0f, 0.45f, high)) : MoonLight;
            float lux = sunUp ? SunLux * SmoothStep(-0.06f, 0.25f, high) : MoonLux * SmoothStep(0.06f, 0.3f, -high);
            world.SetLight(s_light, color, lux);

            // The glow as the camera sees it straight at the light, as the engine works out the sky's:
            // its color and strength times the light's, at the camera's exposure.
            Toward = sunUp ? toSun : -toSun;
            GlowSeen = Linear(new Vector3(Glow.X, Glow.Y, Glow.Z)) * Glow.W * Linear(color) * lux * Exposure;
        }

        // A bomb's flare lights everything warm white, as bright as twenty days at its height, fading.
        s_flare = MathF.Max(0f, s_flare - (world.Time.DeltaTime / FlareFades));
        if (Players.Camera != 0)
        {
            float flare = s_flare * s_flare;
            world.SetAmbientLight(Players.Camera, new AmbientLighting(
                Vector3.Lerp(Vector3.Lerp(NightAmbientColor, DayAmbientColor, Daylight), FlareColor, flare),
                NightAmbient + ((DayAmbient - NightAmbient) * Daylight) + (FlareAmbient * flare)));
        }

        Place(world, ref s_shown.Sun, s_sun, toSun, high > -0.12f);
        Place(world, ref s_shown.Moon, s_moon, -toSun, high < 0.12f);
        Warm(world, high);
        Stars(world, turn);
    }

    // A square of the sky put `from` the eye at the sun's distance, facing it, shown while `up`.
    private static void Place(World world, ref bool shown, ulong disc, Vector3 from, bool up)
    {
        if (disc == 0)
        {
            return;
        }

        if (up != shown)
        {
            world.SetVisibility(disc, up ? EntityVisibility.Visible : EntityVisibility.Hidden);
            shown = up;
        }

        if (!up)
        {
            return;
        }

        Vector3 at = Players.Eye + (from * s_sizes.Distance);
        Quaternion facing = Facing(from);
        float size = 2f * s_sizes.Distance * MathF.Tan(s_sizes.Degrees * (MathF.PI / 360f));
        world.WriteTransform(disc, new Transform
        {
            TranslationX = at.X,
            TranslationY = at.Y,
            TranslationZ = at.Z,
            RotationX = facing.X,
            RotationY = facing.Y,
            RotationZ = facing.Z,
            RotationW = facing.W,
            ScaleX = size,
            ScaleY = size,
            ScaleZ = 1f,
        });
    }

    // The sun reddens toward the horizon.
    private static void Warm(World world, float high)
    {
        float warmth = 1f - SmoothStep(0f, 0.35f, high);
        if (s_sun == 0 || MathF.Abs(warmth - s_warmth) < 0.01f)
        {
            return;
        }

        s_warmth = warmth;
        world.SetVector(s_sunMaterial, "core", Vector4.Lerp(new Vector4(1f, 0.98f, 0.84f, 1f), new Vector4(1f, 0.78f, 0.5f, 1f), warmth));
        world.SetVector(s_sunMaterial, "middle", Vector4.Lerp(new Vector4(1f, 0.9f, 0.5f, 1f), new Vector4(1f, 0.6f, 0.32f, 1f), warmth));
        world.SetVector(s_sunMaterial, "rim", Vector4.Lerp(new Vector4(1f, 0.76f, 0.28f, 1f), new Vector4(0.95f, 0.42f, 0.22f, 1f), warmth));
    }

    // The stars round the eye, turned with the sky, coming out as the light goes.
    private static void Stars(World world, float turn)
    {
        float shine = 1f - SmoothStep(0.05f, 0.6f, Daylight);
        bool shown = shine > 0f;
        if (s_stars == 0)
        {
            return;
        }

        if (shown != s_shown.Stars)
        {
            world.SetVisibility(s_stars, shown ? EntityVisibility.Visible : EntityVisibility.Hidden);
            s_shown.Stars = shown;
        }

        if (!shown)
        {
            return;
        }

        if (MathF.Abs(shine - s_shine) >= 0.005f)
        {
            s_shine = shine;
            world.SetFloat(s_starMaterial, "shine", shine);
        }

        Quaternion spun = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, turn);
        Vector3 eye = Players.Eye;
        float radius = s_sizes.Distance * 0.9f;
        world.WriteTransform(s_stars, new Transform
        {
            TranslationX = eye.X,
            TranslationY = eye.Y,
            TranslationZ = eye.Z,
            RotationX = spun.X,
            RotationY = spun.Y,
            RotationZ = spun.Z,
            RotationW = spun.W,
            ScaleX = radius,
            ScaleY = radius,
            ScaleZ = radius,
        });
    }

    // The stars on a sphere of radius 1, each a square of one to two pixels facing its middle, its
    // brightness its vertex color: the same sky every night.
    private static MeshData StarMesh()
    {
        var random = new GameRandom(20261029);
        float[] positions = new float[StarCount * 12];
        float[] normals = new float[StarCount * 12];
        float[] colors = new float[StarCount * 16];
        uint[] indices = new uint[StarCount * 6];
        for (int star = 0; star < StarCount; star++)
        {
            Vector3 at = random.OnUnitSphere();
            Vector3 across = Vector3.Normalize(Vector3.Cross(at, MathF.Abs(at.Y) > 0.9f ? Vector3.UnitX : Vector3.UnitY));
            Vector3 up = Vector3.Cross(across, at);
            float half = random.Range(0.0013f, 0.0028f);
            float bright = random.Range(0.35f, 1f);
            Vector3[] corners = [at - ((across + up) * half), at + ((across - up) * half), at + ((across + up) * half), at - ((across - up) * half)];
            for (int corner = 0; corner < 4; corner++)
            {
                int vertex = (star * 4) + corner;
                (positions[vertex * 3], positions[(vertex * 3) + 1], positions[(vertex * 3) + 2]) = (corners[corner].X, corners[corner].Y, corners[corner].Z);
                (normals[vertex * 3], normals[(vertex * 3) + 1], normals[(vertex * 3) + 2]) = (-at.X, -at.Y, -at.Z);
                (colors[vertex * 4], colors[(vertex * 4) + 1], colors[(vertex * 4) + 2], colors[(vertex * 4) + 3]) = (bright, bright, bright, 1f);
            }

            uint first = (uint)(star * 4);
            Span<uint> two = indices.AsSpan(star * 6, 6);
            (two[0], two[1], two[2], two[3], two[4], two[5]) = (first, first + 1, first + 2, first, first + 2, first + 3);
        }

        return new MeshData { Positions = positions, Normals = normals, Colors = colors, Indices = indices };
    }

    private static ulong Spawn(World world, MeshId mesh, MaterialId material)
    {
        CommandBuffer commands = world.CreateCommandBuffer();
        SpawnBatch batch = commands.Spawn(world.CreateArchetype(world.Transform().Id, world.GlobalTransform().Id), 1);
        batch.GetSpan<Transform>(0)[0] = Transform.Identity;
        ulong entity = batch.Entities[0];
        commands.SetMesh(entity, mesh, material);
        world.Apply(commands);
        if (world.ComponentByName("NotShadowCaster") is ComponentId unshadowed)
        {
            world.AddComponent(entity, unshadowed);
        }

        world.SetVisibility(entity, EntityVisibility.Hidden);
        return entity;
    }

    // A turn whose -Z, a light's forward, points `forward`.
    private static Quaternion Facing(Vector3 forward)
    {
        Vector3 up = MathF.Abs(forward.Y) > 0.99f ? Vector3.UnitZ : Vector3.UnitY;
        return Quaternion.CreateFromRotationMatrix(Matrix4x4.CreateWorld(Vector3.Zero, forward, up));
    }

    private static float SmoothStep(float from, float to, float x)
    {
        float t = Math.Clamp((x - from) / (to - from), 0f, 1f);
        return t * t * (3f - (2f * t));
    }

    // An sRGB color as the light it stands for, as a shader's colors are.
    private static Vector3 Linear(Vector3 srgb) => new(Linear(srgb.X), Linear(srgb.Y), Linear(srgb.Z));

    private static float Linear(float srgb) => srgb <= 0.04045f ? srgb / 12.92f : MathF.Pow((srgb + 0.055f) / 1.055f, 2.4f);
}
