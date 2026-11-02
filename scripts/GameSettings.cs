using Abyss.Core;

namespace AbyssCraft;

/// <summary>
/// The player's settings, kept as <c>settings.json</c> in their data folder and applied as they are
/// changed: how far the world is drawn, the view's width, how fast the mouse turns it, whether what
/// is bright glows and what is out of focus blurs, and how the game is shown.
/// </summary>
[Preferences("settings")]
public sealed partial class GameSettings
{
    /// <summary>The fewest columns each way the world is drawn.</summary>
    public const int NearestDistance = 4;

    /// <summary>The most columns each way the world is drawn.</summary>
    public const int FarthestDistance = 16;

    /// <summary>The frame caps offered, in turn: none first.</summary>
    public static readonly int[] FrameCaps = [0, 30, 60, 120, 144, 240];

    /// <summary>Columns drawn each way from the player.</summary>
    public int ViewDistance = 8;

    /// <summary>The view's width from top to bottom, in degrees.</summary>
    public int FieldOfView = 70;

    /// <summary>How fast the mouse turns the view, in percent of the game's own pace.</summary>
    public int Mouse = 100;

    /// <summary>Whether a frame waits for the display.</summary>
    public bool VSync = true;

    /// <summary>The most frames a second; 0 for no cap.</summary>
    public int FrameCap;

    /// <summary>Whether the game fills the screen, borderless.</summary>
    public bool Fullscreen;

    /// <summary>Whether what is brighter than white glows: the sun, fire, a bomb's flash.</summary>
    public bool Bloom = true;

    /// <summary>Whether what the crosshair is not on blurs, nearer or farther, as through a lens.</summary>
    public bool DepthOfField;

    /// <summary>Gives the game what these say: the view and the mouse, the world's distance, the lens and the display.</summary>
    public void Apply(World world)
    {
        ViewDistance = Math.Clamp(ViewDistance, NearestDistance, FarthestDistance);
        FieldOfView = Math.Clamp(FieldOfView, 50, 110);
        Mouse = Math.Clamp(Mouse, 10, 300);
        FrameCap = FrameCaps.Contains(FrameCap) ? FrameCap : 0;

        Players.Sensitivity = 0.12f * Mouse / 100f;
        Game.FieldOfView = FieldOfView;
        (Lens.Bloom, Lens.DepthOfField) = (Bloom, DepthOfField);
        if (Game.Streamer is { } streamer)
        {
            streamer.ViewDistance = ViewDistance;
        }

        world.Display.Mode = Fullscreen ? FullscreenMode.Borderless : FullscreenMode.Windowed;
        world.Display.VSync = VSync;
        world.Display.FrameRateCap = FrameCap;
    }
}
