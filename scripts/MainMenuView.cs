namespace AbyssCraft;

/// <summary>The title, <c>ui/main-menu.ui</c>: the game's name and version over a new world, a world saved, the settings and the end.</summary>
partial class MainMenuView
{
    /// <summary>What was asked for; none until a button is clicked.</summary>
    internal TitleChoice? Chosen { get; private set; }

    partial void OnShown()
    {
        Chosen = null;
        Version.SetText($"{World.Application.Product} {World.Application.Version}");
    }

    partial void OnPlayClicked() => Choose(TitleChoice.NewWorld);

    partial void OnLoadClicked() => Choose(TitleChoice.LoadWorld);

    partial void OnSettingsClicked() => Choose(TitleChoice.Settings);

    partial void OnExitClicked() => Choose(TitleChoice.Exit);

    private void Choose(TitleChoice choice)
    {
        Sounds.Clicked();
        Chosen = choice;
    }
}
