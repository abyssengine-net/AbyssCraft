using System.Numerics;
using System.Runtime.InteropServices;
using Abyss.Core;

namespace AbyssCraft;

/// <summary>
/// A camera that flies: the mouse looks, the movement keys move it along where it looks, Jump
/// rises, Crouch sinks and Sprint goes faster. Milestone 1's way round the world, before there is a
/// player to walk it.
/// </summary>
[AbyssComponent]
[StructLayout(LayoutKind.Sequential)]
public partial struct FlyCamera
{
    /// <summary>Meters a second.</summary>
    [Tooltip("Meters a second.")]
    public float Speed = 12f;

    /// <summary>Meters a second with Sprint held.</summary>
    [Tooltip("Meters a second with Sprint held.")]
    public float SprintSpeed = 48f;

    /// <summary>Degrees turned for each pixel the mouse moves.</summary>
    [Tooltip("Degrees turned for each pixel the mouse moves.")]
    public float Sensitivity = 0.12f;

    /// <summary>Which way it faces round, in degrees.</summary>
    public float Yaw;

    /// <summary>How far up it looks, in degrees, -89 to 89.</summary>
    public float Pitch = -20f;
}

/// <summary>Moves every <see cref="FlyCamera"/> by the player's input, and says where it is.</summary>
public static class Flying
{
    /// <summary>Where the camera is: what the world is streamed around.</summary>
    public static Vector3 Position { get; private set; } = new(0f, 120f, 0f);

    /// <summary>Whether the mouse looks, its cursor locked in the window.</summary>
    public static bool Looking { get; set; }

    /// <summary>Adds the system that flies the camera.</summary>
    public static void Add(Schedule schedule)
    {
        World world = schedule.World;
        ComponentType<Transform> transform = world.Transform();
        ComponentType<FlyCamera> fly = world.Component<FlyCamera>();
        schedule.Add("Fly camera", [transform.Write(), fly.Write()], context =>
        {
            PlayerInput input = context.Input;
            Vector2 look = Looking ? input.Vector(Actions.Player.Look) : Vector2.Zero;
            Vector2 move = input.Vector(Actions.Player.Move);
            float rise = (input.Held(Actions.Player.Jump) ? 1f : 0f) - (input.Held(Actions.Player.Crouch) ? 1f : 0f);
            bool sprinting = input.Held(Actions.Player.Sprint);

            foreach (Chunk chunk in context.Chunks)
            {
                Span<Transform> transforms = chunk.GetSpan<Transform>(0);
                Span<FlyCamera> cameras = chunk.GetSpan<FlyCamera>(1);
                for (int i = 0; i < transforms.Length; i++)
                {
                    ref FlyCamera camera = ref cameras[i];
                    camera.Yaw -= look.X * camera.Sensitivity;
                    camera.Pitch = Math.Clamp(camera.Pitch + (look.Y * camera.Sensitivity), -89f, 89f);
                    float yaw = camera.Yaw * (MathF.PI / 180f);
                    float pitch = camera.Pitch * (MathF.PI / 180f);
                    Quaternion facing = Quaternion.CreateFromYawPitchRoll(yaw, pitch, 0f);

                    // Along where it looks, flat, so looking down does not slow it across.
                    var forward = new Vector3(-MathF.Sin(yaw), 0f, -MathF.Cos(yaw));
                    var right = new Vector3(MathF.Cos(yaw), 0f, -MathF.Sin(yaw));
                    Vector3 way = (forward * move.Y) + (right * move.X) + (Vector3.UnitY * rise);
                    if (way.LengthSquared() > 1f)
                    {
                        way = Vector3.Normalize(way);
                    }

                    float speed = sprinting ? camera.SprintSpeed : camera.Speed;
                    ref Transform at = ref transforms[i];
                    at.TranslationX += way.X * speed * context.DeltaTime;
                    at.TranslationY += way.Y * speed * context.DeltaTime;
                    at.TranslationZ += way.Z * speed * context.DeltaTime;
                    (at.RotationX, at.RotationY, at.RotationZ, at.RotationW) = (facing.X, facing.Y, facing.Z, facing.W);
                    Position = new Vector3(at.TranslationX, at.TranslationY, at.TranslationZ);
                }
            }
        });
    }
}
