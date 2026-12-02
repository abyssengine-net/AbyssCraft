using System.Globalization;

namespace AbyssCraft;

/// <summary>A world saved, a row of the worlds' list: its name, and under it its mode and when it was last played, clicked to play; Delete asks once more.</summary>
partial class WorldRowView
{
    // The longest name a row shows whole, what its line holds of the widest letters; a longer one is cut short.
    private const int LongestName = 30;

    private WorldInfo? _info;
    private WorldsView? _screen;
    private bool _sure;

    /// <summary>Shows <paramref name="info"/>, telling <paramref name="screen"/> what is done with it.</summary>
    internal void Show(WorldInfo info, WorldsView screen)
    {
        (_info, _screen, _sure) = (info, screen, false);
        OpenLabel.SetText(info.Name.Length <= LongestName ? info.Name : $"{info.Name[..(LongestName - 3)].TrimEnd()}...");
        // In English, as the rest of the game is, whatever the system's language.
        DetailsLabel.SetText(string.Create(CultureInfo.InvariantCulture, $"{Modes.Name(info.Mode)}  ·  {info.Played.ToLocalTime():d MMM, HH:mm}"));
        DeleteLabel.Text = "Delete";
    }

    partial void OnOpenClicked()
    {
        Sounds.Clicked();
        if (_info is not null)
        {
            _screen?.Open(_info);
        }
    }

    partial void OnDeleteClicked()
    {
        Sounds.Clicked();
        if (!_sure)
        {
            _sure = true;
            DeleteLabel.Text = "Sure?";
            return;
        }

        if (_info is not null)
        {
            _screen?.Delete(_info);
        }
    }
}
