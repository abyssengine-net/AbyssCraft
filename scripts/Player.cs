using System.Collections.Concurrent;
using System.Numerics;
using System.Runtime.InteropServices;
using Abyss.Core;

namespace AbyssCraft;

/// <summary>
/// The player's body: a box 0.6 m wide and 1.8 m tall, its origin at its feet, moved against the
/// blocks themselves each fixed step — up and down first, then across, then along, each stopped at
/// the nearest face in its way, as the genre moves its player. Blocks have no seams, so nothing is
/// caught on: a floor is flat and an edge is exact. Drawn between its last two steps, so it moves
/// smoothly at any frame rate.
/// </summary>
[AbyssComponent]
[StructLayout(LayoutKind.Sequential)]
public partial struct Player
{
    /// <summary>Meters a second, walking.</summary>
    [Tooltip("Meters a second, walking.")]
    public float WalkSpeed = 4.3f;

    /// <summary>Meters a second sprinting: from Sprint pressed until the player stops, crouches or meets something.</summary>
    [Tooltip("Meters a second sprinting: from Sprint pressed until the player stops, crouches or meets something.")]
    public float SprintSpeed = 5.6f;

    /// <summary>Meters a second up at a jump: 8.9 clears a block and a quarter at the game's gravity.</summary>
    [Tooltip("Meters a second up at a jump: 8.9 clears a block and a quarter at the game's gravity.")]
    public float JumpSpeed = 8.9f;

    /// <summary>Meters a second faster each second it falls: 32, the genre's.</summary>
    [Tooltip("Meters a second faster each second it falls: 32, the genre's.")]
    public float Gravity = 32f;

    /// <summary>The fastest it falls, in meters a second.</summary>
    [Tooltip("The fastest it falls, in meters a second.")]
    public float FastestFall = 78f;

    /// <summary>Meters a second crouching: slow enough to creep to an edge.</summary>
    [Tooltip("Meters a second crouching: slow enough to creep to an edge.")]
    public float CrouchSpeed = 1.3f;

    /// <summary>Meters a second faster each second it speeds up on the ground: at 18 it walks at speed in a quarter second.</summary>
    [Tooltip("Meters a second faster each second it speeds up on the ground: at 18 it walks at speed in a quarter second.")]
    public float Acceleration = 18f;

    /// <summary>Meters a second slower each second it slows on the ground with nothing pressed.</summary>
    [Tooltip("Meters a second slower each second it slows on the ground with nothing pressed.")]
    public float Deceleration = 24f;

    /// <summary>How much of its speeding up and slowing it has in the air: it keeps most of the way it jumped.</summary>
    [Tooltip("How much of its speeding up and slowing it has in the air: it keeps most of the way it jumped.")]
    [Range(0f, 1f)]
    public float AirControl = 0.35f;

    /// <summary>How much of its speed it keeps in water.</summary>
    [Tooltip("How much of its speed it keeps in water.")]
    public float SwimFactor = 0.45f;

    /// <summary>Meters a second faster each second it sinks in water.</summary>
    [Tooltip("Meters a second faster each second it sinks in water.")]
    public float WaterGravity = 9f;

    /// <summary>Meters a second faster each second it swims up with Jump held.</summary>
    [Tooltip("Meters a second faster each second it swims up with Jump held.")]
    public float SwimStrength = 21f;

    /// <summary>The fastest it sinks in water, in meters a second.</summary>
    [Tooltip("The fastest it sinks in water, in meters a second.")]
    public float SinkSpeed = 2.5f;

    /// <summary>The fastest it swims up, in meters a second.</summary>
    [Tooltip("The fastest it swims up, in meters a second.")]
    public float SwimUpSpeed = 3f;

    /// <summary>Meters a second up it hops out of water at, Jump held against a ledge.</summary>
    [Tooltip("Meters a second up it hops out of water at, Jump held against a ledge.")]
    public float ClimbOut = 7f;

    /// <summary>Meters a second flying: the genre's 10.9.</summary>
    [Tooltip("Meters a second flying: the genre's 10.9.")]
    public float FlySpeed = 10.9f;

    /// <summary>Meters a second flying while sprinting.</summary>
    [Tooltip("Meters a second flying while sprinting.")]
    public float FlySprintSpeed = 21.6f;

    /// <summary>Meters a second up flying with Jump held, and down with Crouch.</summary>
    [Tooltip("Meters a second up flying with Jump held, and down with Crouch.")]
    public float FlyClimb = 7.5f;

    /// <summary>Meters a second faster or slower each second flying: quicker than on foot, as nothing holds it back.</summary>
    [Tooltip("Meters a second faster or slower each second flying: quicker than on foot, as nothing holds it back.")]
    public float FlyAcceleration = 40f;

    /// <summary>Where its feet are after the last step.</summary>
    [HideInInspector]
    public Vector3 Current;

    /// <summary>Where its feet were after the step before: drawn between the two.</summary>
    [HideInInspector]
    public Vector3 Previous;

    /// <summary>How fast it goes, in meters a second.</summary>
    [HideInInspector]
    public Vector3 Velocity;

    /// <summary>Whether it stood on a block after the last step.</summary>
    [HideInInspector]
    public bool OnGround;

    /// <summary>Whether its body is in water after the last step.</summary>
    [HideInInspector]
    public bool Swimming;

    /// <summary>Whether a block stopped it across or along in the last step.</summary>
    [HideInInspector]
    public bool Blocked;

    /// <summary>Whether it has been put at the spawn, the ground there made.</summary>
    [HideInInspector]
    public bool Placed;
}

/// <summary>The camera the player sees through, a child of its body at eye height, turned by the mouse as fast as the settings say.</summary>
[AbyssComponent]
[StructLayout(LayoutKind.Sequential)]
public partial struct PlayerEyes
{
    /// <summary>Which way it faces round, in degrees.</summary>
    [HideInInspector]
    public float Yaw;

    /// <summary>How far up it looks, in degrees, -89 to 89.</summary>
    [HideInInspector]
    public float Pitch;
}

/// <summary>Moves the player by its input against the blocks, and says where it is and where it looks.</summary>
/// <summary>What a sound the player's body made was.</summary>
public enum BodySoundKind
{
    /// <summary>A step walked on the ground.</summary>
    Step,

    /// <summary>Coming down onto the ground from a fall or a jump.</summary>
    Landing,

    /// <summary>Falling into water.</summary>
    Splash,
}

/// <summary>
/// A sound the player's body made: a step, a landing or a splash, on <paramref name="Block"/> at
/// <paramref name="At"/>, <paramref name="Loudness"/> as loud as one usually is; a landing's
/// <paramref name="Speed"/> how fast it came down, in meters a second.
/// </summary>
public readonly record struct BodySound(BodySoundKind Kind, Block Block, Vector3 At, float Loudness, float Speed = 0f);

public static class Players
{
    /// <summary>How high the eyes are above the feet: the camera's height in its body.</summary>
    public const float EyeHeight = 1.62f;

    /// <summary>Half the body's width, each way from its middle.</summary>
    public const float HalfWidth = 0.3f;

    /// <summary>The body's height.</summary>
    public const float Height = 1.8f;

    /// <summary>How much lower the eyes are crouching.</summary>
    public const float CrouchDrop = 0.3f;

    // How far below its feet something holds a crouching body up: below that, an edge is one it would
    // fall from.
    private const float Ledge = 0.6f;

    // How much of a crouching body a block must be under, across and along, to hold it up: a
    // centimeter, well past the skin moving down needs to meet it.
    private const float Grip = 0.01f;

    // How far from a face the body stops: what keeps it from counting as inside the block it rests on.
    private const float Skin = 1e-4f;

    // How soon after one press of Jump another starts or stops flying, in seconds: the genre's double tap.
    private const float DoubleTap = 0.3f;

    // On a ladder: how fast it climbs, how fast at most it slides down, and how far a climbing step is.
    private const float ClimbSpeed = 2.8f;
    private const float SlideSpeed = 2.4f;
    private const float ClimbStep = 0.9f;

    // How far a step is, walked on the ground: a step's sound each, the genre's pace.
    private const float StepLength = 1.67f;

    private static bool s_jump;
    private static bool s_sprintPressed;
    private static bool s_sprint;
    private static bool s_wasMoving;
    private static Vector3 s_push;
    private static float s_sinceJump = float.MaxValue;
    private static bool s_toggleFlying;
    private static bool s_place;
    private static (float Yaw, float Pitch)? s_face;
    private static bool s_exact;
    private static Vector3 s_spawn = new(0.5f, 120f, 0.5f);
    private static float s_walked;
    private static float s_climbed;

    /// <summary>Where the player is put as the world starts, a column of dry land near the middle: where its feet are, and the world made round them, until it is.</summary>
    public static Vector3 Spawn
    {
        get => s_spawn;
        set => (s_spawn, Feet, Eye) = (value, value, value + new Vector3(0f, EyeHeight, 0f));
    }

    /// <summary>Where the feet are after the last step, the spawn until the player is put there.</summary>
    public static Vector3 Feet { get; private set; } = new(0.5f, 120f, 0.5f);

    /// <summary>Where the eyes are, as drawn this frame.</summary>
    public static Vector3 Eye { get; private set; } = new(0.5f, 120f + EyeHeight, 0.5f);

    /// <summary>Which way the eyes look, of length 1.</summary>
    public static Vector3 Facing { get; private set; } = -Vector3.UnitZ;

    /// <summary>The camera's entity, once a system has seen it.</summary>
    public static ulong Camera { get; private set; }

    /// <summary>Whether the mouse looks, its cursor locked in the window.</summary>
    public static bool Looking { get; set; }

    /// <summary>Degrees the eyes turn for each pixel the mouse moves: the settings' Sensitivity.</summary>
    public static float Sensitivity { get; set; } = 0.12f;

    /// <summary>Which way the eyes face round, in degrees, as last turned: what a save keeps.</summary>
    public static float Yaw { get; private set; }

    /// <summary>How far up the eyes look, in degrees, as last turned: what a save keeps.</summary>
    public static float Pitch { get; private set; }

    /// <summary>Whether the player crouches, Crouch held on foot: slow, its eyes lower, and kept from walking off an edge.</summary>
    public static bool Crouching { get; private set; }

    /// <summary>
    /// Whether the player flies, Jump pressed twice quickly in Creative: no gravity, faster, up with
    /// Jump and down with Crouch, until Jump is pressed twice again, it comes down on the ground, or
    /// the world leaves Creative.
    /// </summary>
    public static bool Flying { get; private set; }

/// <summary>What the player's body made heard since the game last asked: steps, landings and splashes, which the game plays on the engine's thread (see <see cref="Sounds"/>).</summary>
    public static ConcurrentQueue<BodySound> BodySounds { get; } = new();

    /// <summary>Whether the player's body is in water after the last step.</summary>
    public static bool Swimming { get; private set; }

    /// <summary>Whether the player is on a ladder after the last step, not flying.</summary>
    public static bool Climbing { get; private set; }

    /// <summary>How high the eyes are above the feet now: <see cref="EyeHeight"/>, lower while crouching, eased between.</summary>
    public static float EyeLift { get; private set; } = EyeHeight;

    /// <summary>How far between walking and sprinting the player goes, 0 to 1: what widens the view as it sprints.</summary>
    public static float Sprinting { get; private set; }

    /// <summary>Pushes the body by <paramref name="by"/>, in meters a second, at its next step: a blast's.</summary>
    public static void Push(Vector3 by) => s_push += by;

    /// <summary>Adds the systems that turn the eyes, walk the body and draw it between its steps.</summary>
    public static void Add(Schedule schedule)
    {
        Reset();
        World world = schedule.World;
        ComponentType<Transform> transform = world.Transform();
        ComponentType<PlayerEyes> eyes = world.Component<PlayerEyes>();
        ComponentType<Player> player = world.Component<Player>();

        schedule.Add("Look", [transform.Write(), eyes.Write()], context =>
        {
            Vector2 look = Looking ? context.Input.Vector(Actions.Player.Look) : Vector2.Zero;

            // A press is a frame's, and a frame may have no step: held until a step takes it. A second
            // press soon after the first starts or stops flying, as the genre's double tap does.
            bool pressed = context.Input.Pressed(Actions.Player.Jump);
            s_jump |= pressed;
            s_sprintPressed |= context.Input.Pressed(Actions.Player.Sprint);
            s_sinceJump += context.DeltaTime;
            if (pressed)
            {
                s_toggleFlying |= s_sinceJump < DoubleTap;
                s_sinceJump = s_sinceJump < DoubleTap ? float.MaxValue : 0f;
            }

            // The eyes lower as the player crouches and rise as it stands, eased rather than at once.
            float lift = EyeHeight - (Crouching ? CrouchDrop : 0f);
            EyeLift += (lift - EyeLift) * (1f - MathF.Exp(-18f * context.DeltaTime));
            foreach (Chunk chunk in context.Chunks)
            {
                Span<Transform> transforms = chunk.GetSpan<Transform>(0);
                Span<PlayerEyes> heads = chunk.GetSpan<PlayerEyes>(1);
                for (int i = 0; i < transforms.Length; i++)
                {
                    ref PlayerEyes head = ref heads[i];
                    if (s_face is (float yaw, float pitch))
                    {
                        (head.Yaw, head.Pitch) = (yaw, pitch);
                    }

                    head.Yaw -= look.X * Sensitivity;
                    head.Pitch = Math.Clamp(head.Pitch + (look.Y * Sensitivity), -89f, 89f);
                    (Yaw, Pitch) = (head.Yaw, head.Pitch);
                    Quaternion turned = Quaternion.CreateFromYawPitchRoll(head.Yaw * (MathF.PI / 180f), head.Pitch * (MathF.PI / 180f), 0f);
                    (transforms[i].RotationX, transforms[i].RotationY, transforms[i].RotationZ, transforms[i].RotationW) = (turned.X, turned.Y, turned.Z, turned.W);
                    transforms[i].TranslationY = EyeLift;
                    Facing = Vector3.Transform(-Vector3.UnitZ, turned);
                    Camera = chunk.Entities[i];
                }
            }

            s_face = null;
        });

        // Drawn between where the last two steps put it, as far between as the clock is past the last.
        schedule.Add("Draw player", [transform.Write(), player.Read()], context =>
        {
            float between = Math.Clamp(world.Time.FixedOverstep, 0f, 1f);
            foreach (Chunk chunk in context.Chunks)
            {
                Span<Transform> transforms = chunk.GetSpan<Transform>(0);
                ReadOnlySpan<Player> players = chunk.GetReadOnlySpan<Player>(1);
                for (int i = 0; i < transforms.Length; i++)
                {
                    Vector3 drawn = players[i].Placed ? Vector3.Lerp(players[i].Previous, players[i].Current, between) : Spawn;
                    (transforms[i].TranslationX, transforms[i].TranslationY, transforms[i].TranslationZ) = (drawn.X, drawn.Y, drawn.Z);
                    Eye = drawn + new Vector3(0f, EyeLift, 0f);
                }
            }
        });

        schedule.Fixed.Add("Walk", [player.Write()], context =>
        {
            Streamer? streamer = Game.Streamer;
            Vector2 move = context.Input.Vector(Actions.Player.Move);
            bool down = context.Input.Held(Actions.Player.Crouch);

            // Sprinting is kept, not held: Sprint pressed once, moving or about to (or held), starts it, and
            // it goes on with the key let go until the player stops, every way to move let go of after
            // moving, crouches on the ground, or walks into something (below).
            bool moving = move.LengthSquared() > 0.01f;
            bool stopped = s_wasMoving && !moving;
            s_wasMoving = moving;
            s_sprint = !stopped && !(down && !Flying) && (s_sprint || s_sprintPressed || context.Input.Held(Actions.Player.Sprint));
            s_sprintPressed = false;
            bool sprinting = s_sprint && moving;

            // Held, it jumps again each time it lands, as the genre does; flying, it rises.
            bool up = context.Input.Held(Actions.Player.Jump);
            bool jump = s_jump || up;
            s_jump = false;
            // Only Creative flies: a double tap does nothing in Survival, and the player flying as the
            // world leaves Creative falls.
            if (s_toggleFlying)
            {
                Flying = !Flying && Modes.Creative;
                s_toggleFlying = false;
            }

            Flying &= Modes.Creative;

            // Crouch held in the air while flying takes it down rather than crouching it.
            Crouching = down && !Flying;
            float yaw = Facing.X == 0f && Facing.Z == 0f ? 0f : MathF.Atan2(-Facing.X, -Facing.Z);
            var forward = new Vector3(-MathF.Sin(yaw), 0f, -MathF.Cos(yaw));
            var right = new Vector3(MathF.Cos(yaw), 0f, -MathF.Sin(yaw));
            float step = context.DeltaTime;

            foreach (Chunk chunk in context.Chunks)
            {
                Span<Player> players = chunk.GetSpan<Player>(0);
                for (int i = 0; i < players.Length; i++)
                {
                    ref Player who = ref players[i];

                    // Held still until the blocks it stands among are made: at the start, and wherever
                    // it gets ahead of the world being made.
                    if (s_place)
                    {
                        who.Placed = false;
                    }

                    Vector3 at = who.Placed ? who.Current : Spawn;
                    if (streamer is null || !streamer.Made(at.X, at.Z))
                    {
                        who.Previous = who.Current;
                        continue;
                    }

                    if (!who.Placed)
                    {
                        // On the ground at the spawn, or just where a save left it.
                        int ground = streamer.TopAt((int)MathF.Floor(Spawn.X), (int)MathF.Floor(Spawn.Z));
                        who.Current = s_exact ? Spawn : new Vector3(Spawn.X, ground + 1f, Spawn.Z);
                        (who.Previous, who.Velocity, who.Placed, who.OnGround, who.Swimming) = (who.Current, Vector3.Zero, true, false, false);
                        s_place = false;
                    }

                    // A blast's push, added to how it moves, which walking or flying then eases away.
                    if (s_push != Vector3.Zero)
                    {
                        who.Velocity += s_push;
                        s_push = Vector3.Zero;
                    }

                    Vector3 wish = (forward * move.Y) + (right * move.X);
                    if (wish.LengthSquared() > 1f)
                    {
                        wish = Vector3.Normalize(wish);
                    }

                    bool wasSwimming = who.Swimming;
                    who.Swimming = !Flying && streamer.BlockAt((int)MathF.Floor(who.Current.X), (int)MathF.Floor(who.Current.Y + 0.4f), (int)MathF.Floor(who.Current.Z)) == Block.Water;
                    Swimming = who.Swimming;
                    if (Flying)
                    {
                        Fly(ref who, new Vector2(wish.X, wish.Z), sprinting, (up ? 1f : 0f) - (down ? 1f : 0f), step);
                    }
                    else
                    {
                        float speed = (Crouching ? who.CrouchSpeed : sprinting ? who.SprintSpeed : who.WalkSpeed) * (who.Swimming ? who.SwimFactor : 1f);
                        (who.Velocity.X, who.Velocity.Z) = Across(who, new Vector2(wish.X, wish.Z) * speed, step);
                        who.Velocity.Y = who.Swimming ? Swim(who, jump, Crouching, step) : jump && who.OnGround ? who.JumpSpeed : MathF.Max(who.Velocity.Y - (who.Gravity * step), -who.FastestFall);

                        // On a ladder it climbs while Jump is held or it walks into what the ladder is on,
                        // holds where it is crouching, and else slides down slowly, landing unhurt.
                        if (OnLadder(streamer, who.Current))
                        {
                            who.Velocity.Y = up || (moving && who.Blocked) ? ClimbSpeed
                                : Crouching ? MathF.Max(who.Velocity.Y, 0f)
                                : MathF.Max(who.Velocity.Y, -SlideSpeed);
                        }
                        Sprinting = !who.Swimming && who.SprintSpeed > who.WalkSpeed
                            ? Math.Clamp((new Vector2(who.Velocity.X, who.Velocity.Z).Length() - who.WalkSpeed) / (who.SprintSpeed - who.WalkSpeed), 0f, 1f)
                            : 0f;
                    }

                    (bool wasGround, float falling) = (who.OnGround, who.Velocity.Y);
                    who.Previous = who.Current;
                    Move(streamer, ref who, who.Velocity * step);
                    Feet = who.Current;
                    Climbing = !Flying && OnLadder(streamer, who.Current);
                    if (who.Blocked)
                    {
                        s_sprint = false;
                    }

                    Hear(streamer, ref who, wasGround, wasSwimming, falling);
                    Climbed(streamer, who);

                    // Brought down onto the ground, it walks again, as the genre's flight ends.
                    if (Flying && who.OnGround)
                    {
                        Flying = false;
                    }
                }
            }
        });
    }

    /// <summary>
    /// Puts the player in a world as it starts: on the ground at <paramref name="spawn"/> for a new
    /// one, or just at <paramref name="saved"/>'s feet, facing as it did and flying if it was, for
    /// one played before.
    /// </summary>
    public static void Arrive(Vector3 spawn, PlayerState? saved)
    {
        Spawn = saved?.Feet ?? spawn;
        s_exact = saved is not null;
        s_face = saved is null ? (0f, 0f) : (saved.Yaw, saved.Pitch);
        s_place = true;
        (Flying, s_toggleFlying, s_sinceJump, s_sprint, s_sprintPressed, s_wasMoving) = (saved?.Flying ?? false, false, float.MaxValue, false, false, false);
    }

    /// <summary>Puts the player at <paramref name="feet"/>, still, on foot and facing as it did: where it comes back to after dying.</summary>
    public static void Respawn(Vector3 feet)
    {
        Spawn = feet;
        s_exact = true;
        s_place = true;
        (Flying, s_toggleFlying, s_push) = (false, false, Vector3.Zero);
    }

    // What the body made heard this step: a splash as it falls into water, a landing as it comes
    // down onto the ground from a fall or a jump, and a step for every step's length walked on the
    // ground, none crouching, as the genre's sneaking is silent.
    private static void Hear(Streamer streamer, ref Player who, bool wasGround, bool wasSwimming, float falling)
    {
        if (!wasSwimming && who.Swimming && falling < -3f)
        {
            BodySounds.Enqueue(new BodySound(BodySoundKind.Splash, Block.Water, who.Current, Math.Clamp(-falling / 10f, 0.5f, 1.5f)));
        }

        if (!who.OnGround || who.Swimming || Flying)
        {
            return;
        }

        Block under = streamer.BlockAt((int)MathF.Floor(who.Current.X), (int)MathF.Floor(who.Current.Y - 0.05f), (int)MathF.Floor(who.Current.Z));
        if (!wasGround && falling < -5f)
        {
            BodySounds.Enqueue(new BodySound(BodySoundKind.Landing, under, who.Current, Math.Clamp(-falling / 10f, 0.8f, 1.6f), -falling));
            s_walked = 0f;
            return;
        }

        if (Crouching)
        {
            return;
        }

        s_walked += new Vector2(who.Current.X - who.Previous.X, who.Current.Z - who.Previous.Z).Length();
        if (s_walked >= StepLength)
        {
            s_walked -= StepLength;
            BodySounds.Enqueue(new BodySound(BodySoundKind.Step, under, who.Current, 1f));
        }
    }

    // A step heard for every climbing step's height gone up or down a ladder off the ground, the
    // ladder's wood.
    private static void Climbed(Streamer streamer, in Player who)
    {
        if (who.OnGround || Flying || !OnLadder(streamer, who.Current))
        {
            return;
        }

        s_climbed += MathF.Abs(who.Current.Y - who.Previous.Y);
        if (s_climbed >= ClimbStep)
        {
            s_climbed -= ClimbStep;
            BodySounds.Enqueue(new BodySound(BodySoundKind.Step, Block.Ladder, who.Current, 0.8f));
        }
    }

    // Whether the body at `feet` is on a ladder: one in the cell its feet are in, or the one above.
    private static bool OnLadder(Streamer streamer, Vector3 feet)
    {
        (int x, int z) = ((int)MathF.Floor(feet.X), (int)MathF.Floor(feet.Z));
        return Blocks.Of(streamer.BlockAt(x, (int)MathF.Floor(feet.Y + 0.1f), z)).Shape == BlockShape.Ladder
            || Blocks.Of(streamer.BlockAt(x, (int)MathF.Floor(feet.Y + 1f), z)).Shape == BlockShape.Ladder;
    }

    // Everything a play left here, as a game on its own starts: the editor plays a game again with
    // what its last play left in its statics.
    private static void Reset()
    {
        (s_walked, s_climbed) = (0f, 0f);
        BodySounds.Clear();
        (s_jump, s_toggleFlying, s_sinceJump, Flying, Swimming, s_sprint, s_sprintPressed, s_wasMoving, s_push) = (false, false, float.MaxValue, false, false, false, false, false, Vector3.Zero);
        Spawn = new Vector3(0.5f, 120f, 0.5f);
        (s_place, s_face, s_exact, Yaw, Pitch) = (false, null, false, 0f, 0f);
        Facing = -Vector3.UnitZ;
        Camera = 0;
        Looking = false;
        Sprinting = 0f;
        Crouching = false;
        Climbing = false;
        EyeLift = EyeHeight;
    }

    // How fast it goes across after a step: toward what is wanted, as fast as it speeds up — or, wanting
    // nothing, slows — and in the air only as much of that as its control has, so it keeps the way it
    // jumped.
    private static (float X, float Z) Across(in Player who, Vector2 wanted, float step)
    {
        Vector2 going = new(who.Velocity.X, who.Velocity.Z);
        float rate = (wanted == Vector2.Zero ? who.Deceleration : who.Acceleration) * (who.OnGround || who.Swimming ? 1f : who.AirControl);
        Vector2 change = wanted - going;
        float most = rate * step;
        if (change.LengthSquared() > most * most)
        {
            change = Vector2.Normalize(change) * most;
        }

        going += change;
        return (going.X, going.Y);
    }

    // How fast it goes flying after a step: across toward what is wanted at flying speed, and up or
    // down as Jump or Crouch is held, each eased toward as fast as flying speeds up, with no gravity;
    // as far between flying and sprint-flying as it goes widens the view.
    private static void Fly(ref Player who, Vector2 wish, bool sprinting, float climb, float step)
    {
        float most = who.FlyAcceleration * step;
        Vector2 going = new(who.Velocity.X, who.Velocity.Z);
        Vector2 change = (wish * (sprinting ? who.FlySprintSpeed : who.FlySpeed)) - going;
        if (change.LengthSquared() > most * most)
        {
            change = Vector2.Normalize(change) * most;
        }

        going += change;
        (who.Velocity.X, who.Velocity.Z) = (going.X, going.Y);
        who.Velocity.Y += Math.Clamp((climb * who.FlyClimb) - who.Velocity.Y, -most, most);
        Sprinting = who.FlySprintSpeed > who.FlySpeed
            ? Math.Clamp((going.Length() - who.FlySpeed) / (who.FlySprintSpeed - who.FlySpeed), 0f, 1f)
            : 0f;
    }

    // How fast it goes up in water: pulled down gently, held up while Jump is and down while Crouch is,
    // a hard landing in it
    // slowed quickly rather than at once, and against a ledge with Jump held, up and out over it.
    private static float Swim(in Player who, bool jump, bool down, float step)
    {
        float up = who.Velocity.Y - (who.WaterGravity * step) + (jump ? who.SwimStrength * step : 0f) - (down ? who.SwimStrength * step : 0f);
        if (up < -who.SinkSpeed)
        {
            up += (-who.SinkSpeed - up) * (1f - MathF.Exp(-8f * step));
        }

        up = MathF.Min(up, who.SwimUpSpeed);
        return jump && who.Blocked ? MathF.Max(up, who.ClimbOut) : up;
    }

    /// <summary>Whether the block at (x, y, z) overlaps the player's body.</summary>
    public static bool Overlaps(int x, int y, int z)
    {
        Vector3 feet = Feet;
        return x + 1 > feet.X - HalfWidth && x < feet.X + HalfWidth
            && y + 1 > feet.Y && y < feet.Y + Height
            && z + 1 > feet.Z - HalfWidth && z < feet.Z + HalfWidth;
    }

    // The body moved by `by`, up and down first, then across, then along, each axis stopped at the
    // nearest face of a solid block in its way; stopped going down, it stands; stopped any way, it
    // goes that way no more.
    private static void Move(Streamer streamer, ref Player who, Vector3 by)
    {
        Vector3 at = who.Current;
        float down = Clamp(streamer, at, 1, by.Y);
        at.Y += down;
        who.OnGround = by.Y < 0f && down > by.Y;
        if (down != by.Y)
        {
            who.Velocity.Y = 0f;
        }

        // Crouching on the ground, it goes no further across or along than something holds it up.
        bool edges = Crouching && who.OnGround && !who.Swimming && Supported(streamer, at);

        float across = Clamp(streamer, at, 0, by.X);
        across = edges ? Held(streamer, at, 0, across) : across;
        at.X += across;
        if (across != by.X)
        {
            who.Velocity.X = 0f;
        }

        float along = Clamp(streamer, at, 2, by.Z);
        along = edges ? Held(streamer, at, 2, along) : along;
        at.Z += along;
        if (along != by.Z)
        {
            who.Velocity.Z = 0f;
        }

        who.Blocked = across != by.X || along != by.Z;

        who.Current = at;
    }

    // How far of `moved` along `axis` the body at `feet` goes and is still held up: all of it, or as
    // near the edge as halving finds, never off it.
    private static float Held(Streamer streamer, Vector3 feet, int axis, float moved)
    {
        if (moved == 0f || Supported(streamer, Along(feet, axis, moved)))
        {
            return moved;
        }

        float held = 0f, fell = moved;
        for (int halving = 0; halving < 10; halving++)
        {
            float half = (held + fell) * 0.5f;
            (held, fell) = Supported(streamer, Along(feet, axis, half)) ? (half, fell) : (held, half);
        }

        return held;
    }

    // Whether a solid block is under the body at `feet`, within a ledge's height below it, and under
    // more of it than a grip: a block it only grazes, across or along, is one moving down passes, so
    // at a block's corner, where halving brings it to a graze both ways, it would fall.
    private static bool Supported(Streamer streamer, Vector3 feet)
    {
        float lowX = feet.X - HalfWidth, highX = feet.X + HalfWidth;
        float lowZ = feet.Z - HalfWidth, highZ = feet.Z + HalfWidth;
        for (int x = (int)MathF.Floor(lowX); x <= (int)MathF.Floor(highX); x++)
        {
            if (x + 1f <= lowX + Grip || x >= highX - Grip)
            {
                continue;
            }

            for (int z = (int)MathF.Floor(lowZ); z <= (int)MathF.Floor(highZ); z++)
            {
                if (z + 1f <= lowZ + Grip || z >= highZ - Grip)
                {
                    continue;
                }

                for (int y = (int)MathF.Floor(feet.Y - Ledge); y <= (int)MathF.Floor(feet.Y - (2f * Skin)); y++)
                {
                    if (Blocks.Of(streamer.BlockAt(x, y, z)).Solid)
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private static Vector3 Along(Vector3 feet, int axis, float by)
    {
        feet[axis] += by;
        return feet;
    }

    // How far the body at `feet` goes along `axis` of the `wanted`: as far as it wants, or to a skin's
    // width from the nearest solid block's face in its way, across the blocks it would pass through.
    private static float Clamp(Streamer streamer, Vector3 feet, int axis, float wanted)
    {
        if (wanted == 0f)
        {
            return 0f;
        }

        Vector3 low = new(feet.X - HalfWidth, feet.Y, feet.Z - HalfWidth);
        Vector3 high = new(feet.X + HalfWidth, feet.Y + Height, feet.Z + HalfWidth);
        Vector3 from = low, to = high;
        from[axis] = MathF.Min(low[axis], low[axis] + wanted);
        to[axis] = MathF.Max(high[axis], high[axis] + wanted);

        float allowed = wanted;
        for (int x = (int)MathF.Floor(from.X); x <= (int)MathF.Floor(to.X - Skin); x++)
        {
            for (int y = (int)MathF.Floor(from.Y); y <= (int)MathF.Floor(to.Y - Skin); y++)
            {
                for (int z = (int)MathF.Floor(from.Z); z <= (int)MathF.Floor(to.Z - Skin); z++)
                {
                    if (!Stops(streamer, x, y, z, out Vector3 least, out Vector3 most))
                    {
                        continue;
                    }

                    // A box beside the body across the other two axes, not only touching it, stops it.
                    bool beside = true;
                    for (int other = 0; other < 3; other++)
                    {
                        beside &= other == axis || (most[other] > low[other] + Skin && least[other] < high[other] - Skin);
                    }

                    if (!beside)
                    {
                        continue;
                    }

                    if (wanted > 0f && least[axis] >= high[axis] - Skin)
                    {
                        allowed = MathF.Min(allowed, least[axis] - high[axis] - Skin);
                    }
                    else if (wanted < 0f && most[axis] <= low[axis] + Skin)
                    {
                        allowed = MathF.Max(allowed, most[axis] - low[axis] + Skin);
                    }
                }
            }
        }

        // Already against the face, it does not go back the other way.
        return wanted > 0f ? MathF.Max(allowed, 0f) : MathF.Min(allowed, 0f);
    }

    // The box the block at (x, y, z) stops the body with, from its least corner to its greatest: the
    // whole cell for a solid block, and a door's panel where it is (Doors); false for anything else.
    private static bool Stops(Streamer streamer, int x, int y, int z, out Vector3 least, out Vector3 most)
    {
        BlockKind kind = Blocks.Of(streamer.BlockAt(x, y, z));
        if (kind.Solid)
        {
            (least, most) = (new Vector3(x, y, z), new Vector3(x + 1f, y + 1f, z + 1f));
            return true;
        }

        if (kind.Shape == BlockShape.Door && Doors.BoxAt(x, y, z) is Doors.Box box)
        {
            (least, most) = (box.Min, box.Max);
            return true;
        }

        (least, most) = (default, default);
        return false;
    }
}
