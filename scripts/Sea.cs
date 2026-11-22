namespace AbyssCraft;

/// <summary>
/// The sea filling what is opened to it: air below sea level with water beside it or above it turns
/// to water a moment later, and the air beside that a moment after, so a hole dug in the shore floods
/// block by block, as the genre's water spreads. Every water block is the sea's: water has no levels,
/// never runs down a slope above the sea, never drains, and leaves air trapped above it where it is.
/// </summary>
public static class Sea
{
    /// <summary>Seconds between a block flooding and the blocks beside it: the genre's quarter second.</summary>
    public const float Every = 0.25f;

    // The blocks looked at the next time the sea moves, and those being looked at now.
    private static HashSet<(int X, int Y, int Z)> s_next = [];
    private static HashSet<(int X, int Y, int Z)> s_now = [];
    private static float s_wait;

    /// <summary>Forgets every block waiting to flood: the sea as a game starts.</summary>
    public static void Clear()
    {
        s_next.Clear();
        s_now.Clear();
        s_wait = 0f;
    }

    /// <summary>Tells the sea a block was opened: looked at a moment later, and flooded if water is beside it or above it.</summary>
    public static void Opened(int x, int y, int z)
    {
        if (s_next.Count == 0 && s_wait <= 0f)
        {
            s_wait = Every;
        }

        s_next.Add((x, y, z));
    }

    /// <summary>Moves the sea, every <see cref="Every"/> seconds: each block opened to it flooded, and the blocks beside and under it looked at next.</summary>
    public static void Step(Streamer streamer, float elapsed)
    {
        s_wait -= elapsed;
        if (s_wait > 0f || s_next.Count == 0)
        {
            return;
        }

        s_wait = Every;
        (s_now, s_next) = (s_next, s_now);
        foreach ((int x, int y, int z) in s_now)
        {
            // Drawn a few sections a frame (Streamer.Remesh): the flood itself is in the blocks at once.
            if (Floods(streamer, x, y, z) && streamer.SetBlock(x, y, z, Block.Water, now: false))
            {
                Opened(x + 1, y, z);
                Opened(x - 1, y, z);
                Opened(x, y, z + 1);
                Opened(x, y, z - 1);
                Opened(x, y - 1, z);
            }
        }

        s_now.Clear();
    }

    // Air below sea level, with water beside it or above it.
    private static bool Floods(Streamer streamer, int x, int y, int z) =>
        y is >= 0 and < Terrain.SeaLevel
        && streamer.BlockAt(x, y, z) == Block.Air
        && (streamer.BlockAt(x, y + 1, z) == Block.Water
            || streamer.BlockAt(x + 1, y, z) == Block.Water
            || streamer.BlockAt(x - 1, y, z) == Block.Water
            || streamer.BlockAt(x, y, z + 1) == Block.Water
            || streamer.BlockAt(x, y, z - 1) == Block.Water);
}
