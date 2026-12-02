using System.Numerics;
using Abyss.Core;
using Abyss.Physics3D;
using AbyssCraft;

[assembly: AbyssPlugin<Game>]

namespace AbyssCraft;

/// <summary>
/// The game: the title and its menus, then a world played until it is saved and left, again until
/// Exit. As it starts, the sky, the block atlas and its icons, the hands and the sun, and the
/// player's settings applied. A world played is streamed round the player, fogged at its edge and
/// under water, the sea moving and the HUD over it; the cursor is locked to look once the game is
/// clicked; E opens the inventory, Escape the pause menu, the world held still, F3 the debug screen,
/// and X switches between Survival and Creative. It is saved every two minutes, as it is left, and as
/// the game ends.
/// </summary>
public sealed class Game : IPlugin
{
    /// <summary>How often a world played is saved, in seconds.</summary>
    public const float SaveEvery = 120f;

    /// <summary>How much wider the view is at a sprint: the genre's 15 percent.</summary>
    public const float SprintWidening = 0.15f;

    /// <summary>The sky's color by day, sRGB, behind the title and its menus; a world played has the sky's of its time of day.</summary>
    public static readonly Vector4 SkyColor = new(0.6f, 0.76f, 0.98f, 1f);

    /// <summary>The color of water seen from in it by day, sRGB; darker as the light goes.</summary>
    public static readonly Vector4 WaterColor = new(0.08f, 0.22f, 0.5f, 1f);

    // How far the eye sees in water before all of it is water's color.
    private const float WaterSight = 14f;

    private static World s_world = null!;
    private static Session? s_session;
    private static bool s_menu;

    // What the sky behind the world was last colored; null before it was.
    private static Vector4? s_air;

    // Whether the eye was under water, as the last frame found it.
    private static bool s_underwater;

    /// <summary>The camera's field of view, in degrees from the top of the view to the bottom: the settings'.</summary>
    public static float FieldOfView { get; set; } = 70f;

    /// <summary>The world being played: its blocks and what draws them; none at the title.</summary>
    public static Streamer? Streamer => s_session?.Streamer;

    /// <summary>The world being played, with where it is kept; none at the title.</summary>
    public static Session? Session => s_session;

    /// <summary>Every block's icon, as the hotbar and the inventory show them, once the game has started.</summary>
    public static Icons? Icons { get; private set; }

    /// <inheritdoc/>
    public void Build(Schedule schedule)
    {
        World world = schedule.World;
        s_world = world;

        // Built at every Play in the editor, which keeps the statics of the play before: what they hold
        // starts again here, as it does in a game on its own.
        (s_session, s_menu, s_air, s_underwater, Icons, FieldOfView) = (null, false, null, false, null, 70f);
        Lens.Reset();
        Sea.Clear();
        Inventory.Clear();
        Players.Add(schedule);
        Sky.Add(schedule);

        schedule.AddFlow("Game", async flow =>
        {
            world.SetClearColor(SkyColor.X, SkyColor.Y, SkyColor.Z);
            Physics3D physics = world.Services.Get<Physics3D>();
            BlockAtlas atlas = await BlockAtlas.Build(world, flow);
            await Animations.Load(world, flow);
            Icons icons = Icons.Build(world, atlas);
            Icons = icons;
            Hands.Start(world, atlas);
            Drops.Start(world, atlas);
            Rockets.Start(world, atlas);
            Nukes.Start(world);
            Doors.Start(world, atlas);
            Sky.Start(world);
            Clouds.Start(world);
            Sounds.Load(world);
            Bits.Load(world, atlas);
            world.Preferences.Use<GameSettings>().Apply(world);

            while (true)
            {
                s_menu = true;
                world.Ui.Find<HudView>()?.Showing(false);
                WorldStart? start = await Menus.Title(world, flow);
                if (start is null)
                {
                    world.Application.Quit();
                    return;
                }

                if (Session.Begin(world, atlas, physics, start) is not Session session)
                {
                    continue;
                }

                s_session = session;
                s_menu = false;
                world.Ui.Find<HudView>()?.Showing(true);
                await Play(world, flow, session, icons, atlas);
                session.End();
                s_session = null;
                s_air = null;
                world.SetClearColor(SkyColor.X, SkyColor.Y, SkyColor.Z);
                if (Players.Camera != 0)
                {
                    world.SetFog(Players.Camera, null);
                }
            }
        });

        // The camera's lens every frame, and at the title a clear day's sky behind the menus; a world
        // played colors its sky as its day goes (Air).
        schedule.AddFlow("Lens", async flow =>
        {
            while (true)
            {
                await flow.NextFrame();
                if (s_session is null && Players.Camera != 0)
                {
                    s_world.SetSky(Players.Camera, Sky.Title);
                }

                Lens.Step(s_world, s_session?.Streamer);
            }
        });

        // How the game keeps up, said every three seconds: what the debug screen will show.
        schedule.AddFlow("Frame rate", async flow =>
        {
            float time = 0f;
            float slowest = 0f;
            while (true)
            {
                await flow.NextFrame();
                float frame = world.Time.UnscaledDeltaTime;
                (time, slowest) = (time + frame, MathF.Max(slowest, frame));
                if (time >= 3f)
                {
                    Log.Info($"{world.Display.FrameRate:F1} frames a second, the slowest {slowest * 1000f:F1} ms; {Streamer?.Sections ?? 0} sections, {world.VisibleCount()} drawn");
                    (time, slowest) = (0f, 0f);
                }
            }
        });

        // E opens the inventory over the world, holding the game and freeing the cursor; E or Escape
        // closes it, what the pointer carried put back and the cursor held again to look.
        schedule.AddFlow("Inventory", async flow =>
        {
            ulong open = 0;
            while (true)
            {
                await flow.NextFrame();
                PlayerInput input = s_world.Input;
                if (open == 0)
                {
                    if (s_session is not null && !s_menu && Icons is not null && input.Pressed(Actions.Player.Inventory))
                    {
                        open = s_world.Ui.Open<InventoryView>(modal: true, sortOrder: 10);
                        s_world.Cursor.Unlock();
                        s_world.Cursor.Show();
                    }

                    continue;
                }

                InventoryView? screen = InventoryView.Current;
                screen?.Step(Icons!);
                if (screen?.CloseAsked == true || input.Pressed(Actions.UI.Close) || s_session is null)
                {
                    s_world.Ui.Close(open);
                    open = 0;
                    Inventory.PutBack();
                    Look(s_world);
                }
            }
        });

        // F3 shows the debug screen over a world played, and hides it; it goes with the world.
        schedule.AddFlow("Debug", async flow =>
        {
            ulong open = 0;
            while (true)
            {
                await flow.NextFrame();
                bool asked = s_session is not null && !s_menu && s_world.Input.Pressed(Actions.Player.Debug);
                if (open == 0 && asked)
                {
                    open = s_world.Ui.Open<DebugView>(modal: false, sortOrder: 5);
                }
                else if (open != 0 && (asked || s_session is null))
                {
                    s_world.Ui.Close(open);
                    open = 0;
                }

                if (open != 0)
                {
                    s_world.Ui.Find<DebugView>()?.Step(s_world);
                }
            }
        });

        // Looking while the cursor is locked, which takes a frame or two to happen, and which the
        // editor undoes with Escape too; a click on the game locks it again, while a world is played
        // with no menu over it.
        schedule.AddFlow("Cursor", async flow =>
        {
            while (true)
            {
                await flow.NextFrame();
                GameCursor cursor = s_world.Cursor;
                Players.Looking = cursor.IsLocked;
                if (!cursor.IsLocked && s_session is not null && !s_menu && s_world.Input.Pressed(Actions.Player.Attack))
                {
                    Look(s_world);
                }
            }
        });
    }

    /// <inheritdoc/>
    public void Stopping(World world) => s_session?.Save();

    // A world played, a frame at a time, until the pause menu leaves it: Escape holds the game still
    // under the menu, and the world is saved every two minutes.
    private static async Task Play(World world, GameCode flow, Session session, Icons icons, BlockAtlas atlas)
    {
        float seen = 0f;
        float sinceSaved = 0f;
        Look(world);
        while (true)
        {
            Streamer streamer = session.Streamer;
            streamer.Step(Players.Feet.X, Players.Feet.Z);
            streamer.See(Players.Eye);
            if (Players.Camera != 0)
            {
                seen = View(world, seen);
                Sky.Step(world);
                atlas.Daylight(world, Sky.Daylight);

                // A lamp in the hand lights the way as a lamp put there would.
                (int fire, int cold) = Blocks.LightOf(Hands.Holding);
                atlas.Held(world, fire / (float)Blocks.Brightest, cold / (float)Blocks.Brightest);
                s_underwater = Air(world, streamer);
                Clouds.Step(world, streamer.Terrain.Seed, Sky.Drawn, s_underwater);
            }

            Hands.Step(world, streamer);
            while (Players.BodySounds.TryDequeue(out BodySound made))
            {
                if (made.Kind == BodySoundKind.Splash)
                {
                    Sounds.Splashed(world, made.At, made.Loudness);
                }
                else
                {
                    Sounds.Stepped(world, made.Block, made.At, made.Loudness);
                }

                if (made.Kind == BodySoundKind.Landing)
                {
                    (int x, int y, int z) = ((int)MathF.Floor(made.At.X), (int)MathF.Floor(made.At.Y), (int)MathF.Floor(made.At.Z));
                    Bits.Landed(world, made.Block, made.At, made.Speed, streamer.LightAround(x, y, z));
                    Health.Landed(world, made.Speed);
                }
            }

            // X switches the mode, said on the HUD; not while the inventory is open over the world.
            HudView? hud = world.Ui.Find<HudView>();
            if (InventoryView.Current is null && world.Input.Pressed(Actions.Player.Mode))
            {
                Modes.Switch();
                hud?.Say($"{Modes.Name(Modes.Current)} Mode");
            }

            Health.Step(world, streamer, s_underwater, world.Time.DeltaTime);
            hud?.Step(icons, world.Time.UnscaledDeltaTime);
            Sea.Step(streamer, world.Time.DeltaTime);
            Animations.Step(world, atlas, world.Time.DeltaTime);
            Drops.Step(world, streamer, world.Time.DeltaTime);
            Rockets.Step(world, streamer, world.Time.DeltaTime);
            Nukes.Step(world, streamer, world.Time.DeltaTime);
            Doors.Step(world, streamer, world.Time.DeltaTime);

            sinceSaved += world.Time.UnscaledDeltaTime;
            if (sinceSaved >= SaveEvery)
            {
                sinceSaved = 0f;
                session.Save();
            }

            if (world.Input.Pressed(Actions.Player.Pause))
            {
                s_menu = true;
                world.Time.Scale = 0f;
                PauseChoice chosen = await Menus.Pause(world, flow);
                world.Time.Scale = 1f;
                s_menu = false;
                if (chosen == PauseChoice.QuitToTitle)
                {
                    return;
                }

                Look(world);
            }

            await flow.NextFrame();
        }
    }

    // The cursor held in the window and hidden, for the mouse to turn the view.
    private static void Look(World world)
    {
        world.Cursor.Lock();
        world.Cursor.Hide();
    }

    // The camera's field of view, eased toward its width at the speed the player goes, wider sprinting:
    // what it was last told, and what it is told now.
    private static float View(World world, float was)
    {
        float wanted = FieldOfView * (1f + (SprintWidening * Players.Sprinting));
        float now = was == 0f ? wanted : was + ((wanted - was) * (1f - MathF.Exp(-12f * world.Time.UnscaledDeltaTime)));
        if (MathF.Abs(now - was) > 0.01f)
        {
            world.SetProjection(Players.Camera, SceneProjection.Perspective(now, 0.05f, 1000f));
        }

        return now;
    }

    // The air the camera sees through: the sky's fog in the color of the sky's horizon now, glowing
    // toward the sun as the sky does, whole a little before the nearest edge of the columns drawn, so
    // the world fades into the sky rather than ends; in water, the water's, close, darker as the light
    // goes, the sky all its color too. Told every frame, which writes nothing while the fog and the sky
    // are as told. Whether the eye is under water.
    private static bool Air(World world, Streamer streamer)
    {
        Vector3 eye = Players.Eye;
        (int x, int y, int z) = ((int)MathF.Floor(eye.X), (int)MathF.Floor(eye.Y), (int)MathF.Floor(eye.Z));
        bool under = streamer.BlockAt(x, y, z) == Block.Water
            && (eye.Y - y < Mesher.WaterTop || streamer.BlockAt(x, y + 1, z) == Block.Water);

        float edge = (streamer.ViewDistance * Column.Size) - 4f;
        Vector4 air = under
            ? new Vector4(new Vector3(WaterColor.X, WaterColor.Y, WaterColor.Z) * (0.15f + (0.85f * Sky.Daylight)), 1f)
            : new Vector4(Sky.Color, 1f);
        Vector3 water = new(air.X, air.Y, air.Z);
        world.SetFog(Players.Camera, under
            ? CameraFog.Linear(air, 0.5f, WaterSight)
            : CameraFog.Linear(air, edge * 0.6f, edge) with { SunColor = Sky.Glow, SunExponent = Sky.GlowExponent });
        world.SetSky(Players.Camera, under ? CameraSky.Gradient(water, water, water) : Sky.Drawn);
        if (air != s_air)
        {
            world.SetClearColor(air.X, air.Y, air.Z);
            s_air = air;
        }

        return under;
    }
}
