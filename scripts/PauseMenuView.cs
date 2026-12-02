namespace AbyssCraft;

/// <summary>The pause menu, <c>ui/pause.ui</c>, over the world held still: back to the game, the settings, or the world saved and left for the title.</summary>
partial class PauseMenuView
{
    /// <summary>What was asked for; none until a button is clicked or Escape pressed.</summary>
    internal PauseChoice? Chosen { get; private set; }

    partial void OnShown() => Chosen = null;

    partial void OnResumeClicked() => Choose(PauseChoice.Resume);

    partial void OnSettingsClicked() => Choose(PauseChoice.Settings);

    partial void OnQuitClicked() => Choose(PauseChoice.QuitToTitle);

    partial void OnCancel() => Chosen = PauseChoice.Resume;

    private void Choose(PauseChoice choice)
    {
        Sounds.Clicked();
        Chosen = choice;
    }
}
