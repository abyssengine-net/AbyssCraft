using Abyss.Core;

namespace AbyssCraft;

/// <summary>
/// The settings, <c>ui/settings.ui</c>, from the title or the pause menu: the view distance, the
/// view's width and the mouse stepped with − and +; VSync, the frame cap, the window, bloom and the
/// depth of field clicked through. Each change applied at once and saved as Done leaves.
/// </summary>
partial class SettingsScreen
{
    private GameSettings _settings = new();

    /// <summary>Whether Done was clicked, or Escape pressed.</summary>
    internal bool Finished { get; private set; }

    partial void OnShown()
    {
        Finished = false;
        _settings = World.Preferences.Use<GameSettings>();
        Show();
    }

    partial void OnDistanceLessClicked() => Change(() => _settings.ViewDistance--);

    partial void OnDistanceMoreClicked() => Change(() => _settings.ViewDistance++);

    partial void OnFovLessClicked() => Change(() => _settings.FieldOfView -= 5);

    partial void OnFovMoreClicked() => Change(() => _settings.FieldOfView += 5);

    partial void OnMouseLessClicked() => Change(() => _settings.Mouse -= 10);

    partial void OnMouseMoreClicked() => Change(() => _settings.Mouse += 10);

    partial void OnVsyncClicked() => Change(() => _settings.VSync = !_settings.VSync);

    partial void OnFrameCapClicked() => Change(() =>
        _settings.FrameCap = GameSettings.FrameCaps[(Array.IndexOf(GameSettings.FrameCaps, _settings.FrameCap) + 1) % GameSettings.FrameCaps.Length]);

    partial void OnWindowClicked() => Change(() => _settings.Fullscreen = !_settings.Fullscreen);

    partial void OnBloomClicked() => Change(() => _settings.Bloom = !_settings.Bloom);

    partial void OnDepthOfFieldClicked() => Change(() => _settings.DepthOfField = !_settings.DepthOfField);

    partial void OnDoneClicked()
    {
        Sounds.Clicked();
        Leave();
    }

    partial void OnCancel() => Leave();

    private void Change(Action change)
    {
        Sounds.Clicked();
        change();
        _settings.Apply(World);
        Show();
    }

    private void Leave()
    {
        World.Preferences.SaveUsed();
        Finished = true;
    }

    private void Show()
    {
        Distance.SetText($"View distance: {_settings.ViewDistance}");
        Fov.SetText($"Field of view: {_settings.FieldOfView}°");
        Mouse.SetText($"Mouse: {_settings.Mouse}%");
        VsyncLabel.Text = _settings.VSync ? "VSync: On" : "VSync: Off";
        FrameCapLabel.SetText(_settings.FrameCap == 0 ? "Frame cap: Off" : $"Frame cap: {_settings.FrameCap}");
        WindowLabel.Text = _settings.Fullscreen ? "Window: Fullscreen" : "Window: Windowed";
        BloomLabel.Text = _settings.Bloom ? "Bloom: On" : "Bloom: Off";
        DepthOfFieldLabel.Text = _settings.DepthOfField ? "Depth of field: On" : "Depth of field: Off";
    }
}
