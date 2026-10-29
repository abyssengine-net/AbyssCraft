using Abyss.Core;
using AbyssCraft;

[assembly: AbyssPlugin<Game>]

namespace AbyssCraft;

/// <summary>
/// The game's start: the sky, the block atlas, and the world streamed round the camera; the cursor
/// locked to look while the game is clicked, and let go with Pause.
/// </summary>
public sealed class Game : IPlugin
{
    /// <summary>The world milestone 1 shows, until a new world can be named and seeded.</summary>
    public const int Seed = 20261029;

    private static World s_world = null!;

    /// <summary>The world being played: its blocks and what draws them, once it has started.</summary>
    public static Streamer? Streamer { get; private set; }

    /// <inheritdoc/>
    public void Build(Schedule schedule)
    {
        World world = schedule.World;
        s_world = world;
        Flying.Add(schedule);

        schedule.AddFlow("World", async flow =>
        {
            world.SetClearColor(0.55f, 0.74f, 0.96f);
            BlockAtlas atlas = await BlockAtlas.Build(world, flow);
            var streamer = new Streamer(world, atlas, new Terrain(Seed));
            Streamer = streamer;
            while (true)
            {
                streamer.Step(Flying.Position.X, Flying.Position.Z);
                await flow.NextFrame();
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
                Flying.Looking = cursor.IsLocked;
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
}
