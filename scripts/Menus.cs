using Abyss.Core;

namespace AbyssCraft;

/// <summary>What the main menu was asked for.</summary>
public enum TitleChoice
{
    /// <summary>A new world.</summary>
    NewWorld,

    /// <summary>A world saved.</summary>
    LoadWorld,

    /// <summary>The settings.</summary>
    Settings,

    /// <summary>The game ended.</summary>
    Exit,
}

/// <summary>What the pause menu was asked for.</summary>
public enum PauseChoice
{
    /// <summary>Back to the game.</summary>
    Resume,

    /// <summary>The settings.</summary>
    Settings,

    /// <summary>The world saved and the title shown.</summary>
    QuitToTitle,
}

/// <summary>A world to play: a new one named, seeded and in the mode chosen, or one saved.</summary>
public sealed record WorldStart(string? Name, int Seed, WorldInfo? Saved, Mode Mode = Mode.Survival);

/// <summary>
/// The menus, each a document opened over the world, holding the game, until it is answered: the
/// title's — a new world, a world saved, the settings, or the end — and the pause menu's. Each is
/// opened, waited on a frame at a time and closed by <see cref="Show"/>.
/// </summary>
public static class Menus
{
    /// <summary>
    /// The title, until a world is chosen to play: made new, named and seeded, or loaded from those
    /// saved; the settings changed between; null for Exit.
    /// </summary>
    public static async Task<WorldStart?> Title(World world, GameCode flow)
    {
        while (true)
        {
            MainMenuView main = await Show<MainMenuView>(world, flow, menu => menu.Chosen is not null);
            switch (main.Chosen)
            {
                case TitleChoice.NewWorld:
                    NewWorldView made = await Show<NewWorldView>(world, flow, screen => screen.Answered);
                    if (made.Start is { } start)
                    {
                        return start;
                    }

                    break;
                case TitleChoice.LoadWorld:
                    WorldsView saved = await Show<WorldsView>(world, flow, screen => screen.Answered);
                    if (saved.Chosen is { } info)
                    {
                        return new WorldStart(null, info.Seed, info);
                    }

                    break;
                case TitleChoice.Settings:
                    await Show<SettingsView>(world, flow, screen => screen.Finished);
                    break;
                default:
                    return null;
            }
        }
    }

    /// <summary>The pause menu, until it is answered: back to the game, or the world saved and left; the settings changed between.</summary>
    public static async Task<PauseChoice> Pause(World world, GameCode flow)
    {
        while (true)
        {
            PauseMenuView paused = await Show<PauseMenuView>(world, flow, menu => menu.Chosen is not null);
            if (paused.Chosen != PauseChoice.Settings)
            {
                return paused.Chosen ?? PauseChoice.Resume;
            }

            await Show<SettingsView>(world, flow, screen => screen.Finished);
        }
    }

    /// <summary>
    /// Opens the document whose class is <typeparamref name="T"/> over the game, holding it, waits a
    /// frame at a time until <paramref name="answered"/> says it is answered, and closes it: the one
    /// it opened, not one still going as it opens.
    /// </summary>
    private static async Task<T> Show<T>(World world, GameCode flow, Func<T, bool> answered)
        where T : UiView
    {
        world.Cursor.Unlock();
        world.Cursor.Show();
        ulong owner = world.Ui.Open<T>(modal: true, sortOrder: 10);
        try
        {
            while (true)
            {
                await flow.NextFrame();
                if (world.Ui.Find<T>() is T shown && shown.Owner == owner && answered(shown))
                {
                    return shown;
                }
            }
        }
        finally
        {
            world.Ui.Close(owner);
        }
    }
}
