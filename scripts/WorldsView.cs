namespace AbyssCraft;

/// <summary>
/// The worlds saved, <c>ui/worlds.ui</c>, the last played first: one clicked is played, and one
/// deleted, asked twice, is gone; Back goes to the title. Each row an instance of <c>ui/world-row.ui</c>.
/// </summary>
partial class WorldsView
{
    private readonly List<WorldInfo> _worlds = [];

    /// <summary>Whether it was answered: a world chosen, or left.</summary>
    internal bool Answered { get; private set; }

    /// <summary>The world chosen to play; none where it was left.</summary>
    internal WorldInfo? Chosen { get; private set; }

    partial void OnShown()
    {
        (Answered, Chosen) = (false, null);
        _worlds.Clear();
        _worlds.AddRange(WorldSave.List(World));
        List.Bind(_worlds, (WorldRowView row, WorldInfo info) => row.Show(info, this));
        Empty.ToggleClass("hidden", _worlds.Count > 0);
    }

    /// <summary>Plays <paramref name="info"/>.</summary>
    internal void Open(WorldInfo info) => (Chosen, Answered) = (info, true);

    /// <summary>Deletes <paramref name="info"/>, all of it, and its row with it.</summary>
    internal void Delete(WorldInfo info)
    {
        WorldSave.Delete(World, info);
        _worlds.Remove(info);
        Empty.ToggleClass("hidden", _worlds.Count > 0);
    }

    partial void OnBackClicked()
    {
        Sounds.Clicked();
        Answered = true;
    }

    partial void OnCancel() => Answered = true;
}
