namespace AbyssCraft;

/// <summary>
/// A new world, <c>ui/new-world.ui</c>: its name, and its seed — a number, words, or nothing for a
/// random one — then Create, or Back to the title.
/// </summary>
partial class NewWorldScreen
{
    /// <summary>Whether it was answered: created, or left.</summary>
    internal bool Answered { get; private set; }

    /// <summary>The world to make, once Create is clicked; none where it was left.</summary>
    internal WorldStart? Start { get; private set; }

    partial void OnShown() => (Answered, Start) = (false, null);

    partial void OnCreateClicked()
    {
        Sounds.Clicked();
        string name = Name.Text.Trim();
        Start = new WorldStart(name.Length > 0 ? name : "New World", SeedOf(Seed.Text), null);
        Answered = true;
    }

    partial void OnBackClicked()
    {
        Sounds.Clicked();
        Answered = true;
    }

    partial void OnCancel() => Answered = true;

    /// <summary>
    /// The seed <paramref name="text"/> says: a whole number as it is, words as a number made of them
    /// the same every time, and nothing as a random one.
    /// </summary>
    internal static int SeedOf(string text)
    {
        string said = text.Trim();
        if (said.Length == 0)
        {
            return Random.Shared.Next();
        }

        if (int.TryParse(said, out int number))
        {
            return number;
        }

        // FNV-1a of its characters: a string's own hash changes from run to run.
        uint hash = 2166136261;
        foreach (char c in said)
        {
            hash = (hash ^ c) * 16777619;
        }

        return unchecked((int)hash);
    }
}
