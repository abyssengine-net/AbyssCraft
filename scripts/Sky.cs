using System.Numerics;
using System.Runtime.InteropServices;
using Abyss.Core;

namespace AbyssCraft;

/// <summary>
/// Makes the directional light it is on the sun, drawn in the sky where the light shines from: so
/// the glint on the water, the shadows and the sun agree, and turning the light moves it.
/// </summary>
[AbyssComponent]
[StructLayout(LayoutKind.Sequential)]
public partial struct Sun
{
    /// <summary>How far from the eye it is drawn, in meters: past everything the world draws and its fog, short of the camera's far plane.</summary>
    [Tooltip("How far from the eye it is drawn, in meters: past everything the world draws and its fog, short of the camera's far plane.")]
    public float Distance = 500f;

    /// <summary>How wide it looks, in degrees of the view.</summary>
    [Tooltip("How wide it looks, in degrees of the view.")]
    public float Degrees = 10f;
}

/// <summary>
/// The sky's sun: a square drawn by the game's own shader (<c>shaders/sun.wgsl</c>), which no fog
/// reaches, kept round the eye in the way the sun's light shines from, so it is always as far off
/// and never reached; the world, nearer, hides it. It casts no shadow, being where the light is.
/// </summary>
public static class Sky
{
    private static ulong s_disc;
    private static Quaternion s_light = Quaternion.Identity;
    private static Sun s_sun = new();
    private static bool s_lit;
    private static bool s_shown;

    /// <summary>Adds the system that reads which way the sun's light shines.</summary>
    public static void Add(Schedule schedule)
    {
        ComponentType<Transform> transform = schedule.World.Transform();
        ComponentType<Sun> sun = schedule.World.Component<Sun>();

        // Whatever the last play left here, as a game on its own starts.
        (s_disc, s_light, s_sun, s_lit, s_shown) = (0, Quaternion.Identity, new Sun(), false, false);

        schedule.Add("Sun", [transform.Read(), sun.Read()], context =>
        {
            foreach (Chunk chunk in context.Chunks)
            {
                ReadOnlySpan<Transform> transforms = chunk.GetReadOnlySpan<Transform>(0);
                ReadOnlySpan<Sun> suns = chunk.GetReadOnlySpan<Sun>(1);
                for (int i = 0; i < transforms.Length; i++)
                {
                    Transform at = transforms[i];
                    s_light = new Quaternion(at.RotationX, at.RotationY, at.RotationZ, at.RotationW);
                    s_sun = suns[i];
                    s_lit = true;
                }
            }
        });
    }

    /// <summary>Makes the sun's square, hidden until a light says where it is.</summary>
    public static void Start(World world)
    {
        MeshId square = world.CreateMesh(new MeshData
        {
            Positions = [-0.5f, -0.5f, 0f, 0.5f, -0.5f, 0f, 0.5f, 0.5f, 0f, -0.5f, 0.5f, 0f],
            Normals = [0f, 0f, 1f, 0f, 0f, 1f, 0f, 0f, 1f, 0f, 0f, 1f],
            Uvs = [0f, 0f, 1f, 0f, 1f, 1f, 0f, 1f],
            Indices = [0, 1, 2, 0, 2, 3],
        });

        CommandBuffer commands = world.CreateCommandBuffer();
        SpawnBatch batch = commands.Spawn(world.CreateArchetype(world.Transform().Id, world.GlobalTransform().Id), 1);
        batch.GetSpan<Transform>(0)[0] = Transform.Identity;
        s_disc = batch.Entities[0];
        commands.SetMesh(s_disc, square, world.CreateMaterial(world.LoadShader(Shaders.Sun)));
        world.Apply(commands);
        world.Release(square);

        if (world.ComponentByName("NotShadowCaster") is ComponentId unshadowed)
        {
            world.AddComponent(s_disc, unshadowed);
        }

        world.SetVisibility(s_disc, EntityVisibility.Hidden);
    }

    /// <summary>A frame of the sky: the sun put where its light shines from, round the eye, facing it.</summary>
    public static void Step(World world)
    {
        if (s_disc == 0 || !s_lit)
        {
            return;
        }

        // A directional light shines along its forward, -Z; the sun is back along it.
        Vector3 toSun = Vector3.Normalize(Vector3.Transform(Vector3.UnitZ, s_light));
        Vector3 at = Players.Eye + (toSun * s_sun.Distance);

        // Facing the eye, its edges level with the horizon as far as the sun is not overhead.
        Vector3 up = MathF.Abs(toSun.Y) > 0.99f ? Vector3.UnitZ : Vector3.UnitY;
        Quaternion facing = Quaternion.CreateFromRotationMatrix(Matrix4x4.CreateWorld(Vector3.Zero, toSun, up));
        float size = 2f * s_sun.Distance * MathF.Tan(s_sun.Degrees * (MathF.PI / 360f));

        world.WriteTransform(s_disc, new Transform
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

        if (!s_shown)
        {
            world.SetVisibility(s_disc, EntityVisibility.Visible);
            s_shown = true;
        }
    }
}
