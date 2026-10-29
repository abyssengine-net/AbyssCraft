namespace AbyssCraft;

/// <summary>The title, <c>ui/main-menu.ui</c>: the game's name and version over a new world, a world saved, the settings and the end.</summary>
partial class MainMenu
{
    /// <summary>What was asked for; none until a button is clicked.</summary>
    internal TitleChoice? Chosen { get; private set; }

    partial void OnShown()
    {
        Chosen = null;
        Version.SetText($"{World.Application.Product} {World.Application.Version}");
    }

    partial void OnPlayClicked() => Chosen = TitleChoice.NewWorld;

    partial void OnLoadClicked() => Chosen = TitleChoice.LoadWorld;

    partial void OnSettingsClicked() => Chosen = TitleChoice.Settings;

    partial void OnExitClicked() => Chosen = TitleChoice.Exit;
}
