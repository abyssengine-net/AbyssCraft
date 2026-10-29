using System.Numerics;
using Abyss.Core;
using Abyss.Physics3D;
using AbyssCraft;

[assembly: AbyssPlugin<Game>]

namespace AbyssCraft;

/// <summary>
/// The game's start: the sky and the fog that fades the world into it, the block atlas, the world
/// streamed round the player, the hands and the sea; the cursor locked to look while the game is
/// clicked, and let go with Pause.
/// </summary>
public sealed class Game : IPlugin
{
    /// <summary>The world played, until a new world can be named and seeded.</summary>
    public const int Seed = 20261029;

    /// <summary>The camera's field of view, in degrees from the top of the view to the bottom.</summary>
    public const float FieldOfView = 70f;

    private static World s_world = null!;

    /// <summary>The world being played: its blocks and what draws them, once it has started.</summary>
    public static Streamer? Streamer { get; private set; }

    /// <summary>Every block's icon, as the hotbar and the inventory show them, once the world has started.</summary>
    public static Icons? Icons { get; private set; }

    /// <inheritdoc/>
    public void Build(Schedule schedule)
    {
        World world = schedule.World;
        s_world = world;

        // Built at every Play in the editor, which keeps the statics of the play before: what they hold
        // starts again here, as it does in a game on its own.
        Streamer = null;
        Icons = null;
        s_under = null;
        Sea.Clear();
        Inventory.Clear();
        Players.Add(schedule);
        Sky.Add(schedule);

        schedule.AddFlow("World", async flow =>
        {
            world.SetClearColor(SkyColor.X, SkyColor.Y, SkyColor.Z);
            Physics3D physics = world.Services.Get<Physics3D>();
            BlockAtlas atlas = await BlockAtlas.Build(world, flow);
            Icons icons = Icons.Build(world, atlas);
            Icons = icons;
            var terrain = new Terrain(Seed);
            Players.Spawn = Land(terrain);
            var streamer = new Streamer(world, atlas, terrain, physics);
            Streamer = streamer;
            Hands.Start(world);
            Sky.Start(world);

            float seen = 0f;
            while (true)
            {
                streamer.Step(Players.Feet.X, Players.Feet.Z);
                if (Players.Camera != 0)
                {
                    seen = View(world, seen);
                    Air(world, streamer);
                    Sky.Step(world);
                }

                Hands.Step(world, streamer);
                world.Ui.Find<Hud>()?.Step(icons);
                Sea.Step(streamer, world.Time.DeltaTime);
                await flow.NextFrame();
            }
        });

        // How the game keeps up, said every three seconds: what the debug screen will show.
        schedule.AddFlow("Frame rate", async flow =>
        {
            int frames = 0;
            float time = 0f;
            float slowest = 0f;
            while (true)
            {
                await flow.NextFrame();
                float frame = world.Time.UnscaledDeltaTime;
                (frames, time, slowest) = (frames + 1, time + frame, MathF.Max(slowest, frame));
                if (time >= 3f)
                {
                    Log.Info($"{frames / time:F1} frames a second, the slowest {slowest * 1000f:F1} ms; {Streamer?.Sections ?? 0} sections, {world.VisibleCount()} drawn");
                    (frames, time, slowest) = (0, 0f, 0f);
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
                    if (Icons is not null && input.Pressed(Actions.Player.Inventory))
                    {
                        open = s_world.Ui.Open<InventoryScreen>(modal: true);
                        s_world.Cursor.Unlock();
                        s_world.Cursor.Show();
                    }

                    continue;
                }

                InventoryScreen? screen = InventoryScreen.Current;
                screen?.Step(Icons!);
                if (screen?.CloseAsked == true || input.Pressed(Actions.UI.Close))
                {
                    s_world.Ui.Close(open);
                    open = 0;
                    Inventory.PutBack();
                    s_world.Cursor.Lock();
                    s_world.Cursor.Hide();
                }
            }
        });

        schedule.AddFlow("Cursor", async flow =>
        {
            int locking = 0;
            while (true)
            {
                await flow.NextFrame();
                PlayerInput input = s_world.Input;
                GameCursor cursor = s_world.Cursor;

                // Looking while the cursor is locked, which takes a frame or two to happen, and which
                // the editor undoes with Escape too, the cursor shown again then.
                Players.Looking = cursor.IsLocked;
                locking = Math.Max(0, locking - 1);
                if (!cursor.IsLocked)
                {
                    if (cursor.IsHidden && locking == 0)
                    {
                        cursor.Show();
                    }

                    if (input.Pressed(Actions.Player.Attack))
                    {
                        cursor.Lock();
                        cursor.Hide();
                        locking = 10;
                    }
                }
                else if (input.Pressed(Actions.Player.Pause))
                {
                    cursor.Unlock();
                    cursor.Show();
                }
            }
        });
    }

    /// <summary>The sky's color, sRGB, which the world fades into before the edge of what is drawn.</summary>
    public static readonly Vector4 SkyColor = new(0.6f, 0.76f, 0.98f, 1f);

    /// <summary>The color of water seen from in it, sRGB.</summary>
    public static readonly Vector4 WaterColor = new(0.08f, 0.22f, 0.5f, 1f);

    // How far the eye sees in water before all of it is water's color.
    private const float WaterSight = 14f;

    // Whether the eye was in water when the sky was last colored; null before it was.
    private static bool? s_under;

    /// <summary>How much wider the view is at a sprint: the genre's 15 percent.</summary>
    public const float SprintWidening = 0.15f;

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

    // The air the camera sees through: the sky's fog, whole a little before the nearest edge of the
    // columns drawn, so the world fades out rather than ends; in water, the water's, close, the sky
    // its color too. Told every frame, which writes nothing while the fog is as told.
    private static void Air(World world, Streamer streamer)
    {
        Vector3 eye = Players.Eye;
        (int x, int y, int z) = ((int)MathF.Floor(eye.X), (int)MathF.Floor(eye.Y), (int)MathF.Floor(eye.Z));
        bool under = streamer.BlockAt(x, y, z) == Block.Water
            && (eye.Y - y < Mesher.WaterTop || streamer.BlockAt(x, y + 1, z) == Block.Water);

        float edge = (streamer.ViewDistance * Column.Size) - 4f;
        world.SetFog(Players.Camera, under ? CameraFog.Linear(WaterColor, 0.5f, WaterSight) : CameraFog.Linear(SkyColor, edge * 0.6f, edge));
        if (under != s_under)
        {
            Vector4 sky = under ? WaterColor : SkyColor;
            world.SetClearColor(sky.X, sky.Y, sky.Z);
            s_under = under;
        }
    }

    // The nearest dry land to the middle of the world, found outward in rings: where the player starts.
    private static Vector3 Land(Terrain terrain)
    {
        for (int ring = 0; ring <= 512; ring += 4)
        {
            for (int x = -ring; x <= ring; x += 4)
            {
                foreach (int z in new[] { -ring, ring })
                {
                    if (terrain.HeightAt(x, z) > Terrain.SeaLevel)
                    {
                        return new Vector3(x + 0.5f, terrain.HeightAt(x, z) + 1f, z + 0.5f);
                    }
                }
            }

            for (int z = -ring + 4; z < ring; z += 4)
            {
                foreach (int x in new[] { -ring, ring })
                {
                    if (terrain.HeightAt(x, z) > Terrain.SeaLevel)
                    {
                        return new Vector3(x + 0.5f, terrain.HeightAt(x, z) + 1f, z + 0.5f);
                    }
                }
            }
        }

        return new Vector3(0.5f, terrain.HeightAt(0, 0) + 1f, 0.5f);
    }
}
