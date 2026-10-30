using Abyss.Core;

namespace AbyssCraft;

/// <summary>
/// The textures every block of a kind shows moving, all in step: the water's ripples drifting. Each
/// is a strip of its frames, one under the next (tools/BlockTextures.cs draws them), given a frame at
/// a time to the texture's image of its own (<see cref="BlockAtlas.Show"/>), so every block of it
/// moves and nothing is meshed.
/// </summary>
public static class Animations
{
    /// <summary>How many frames a second each animation moves on.</summary>
    public const float FramesPerSecond = 8f;

    // Each texture that moves, and the strip of its frames.
    private static readonly (ImageAddress Texture, ImageAddress Strip)[] Moving =
    [
        (Addresses.Blocks.Water, Addresses.Blocks.WaterFlow),
    ];

    private static (ImageAddress Texture, byte[] Frames, int Count)[] s_moving = [];
    private static double s_time;
    private static long s_shown;

    /// <summary>The textures that move, which the atlas gives images of their own.</summary>
    public static IEnumerable<ImageAddress> Textures => Moving.Select(moving => moving.Texture);

    /// <summary>Reads every strip: as the game starts, awaited after the atlas.</summary>
    /// <exception cref="InvalidOperationException">A strip failed to load, or is no column of 16 by 16 frames.</exception>
    public static async Task Load(World world, GameCode code)
    {
        // As a game on its own starts, whatever the editor's last play left here.
        (s_moving, s_time, s_shown) = ([], 0d, -1);
        var loaded = new List<(ImageAddress, byte[], int)>();
        foreach ((ImageAddress texture, ImageAddress strip) in Moving)
        {
            ImageId image = world.LoadImage(strip);
            if (await code.Loaded(image) != AssetState.Loaded)
            {
                throw new InvalidOperationException($"The animation {strip.Address} did not load.");
            }

            ImagePixels pixels = world.PixelsOf(image);
            if (pixels.Width != BlockAtlas.Tile || pixels.Height == 0 || pixels.Height % BlockAtlas.Tile != 0)
            {
                throw new InvalidOperationException($"The animation {strip.Address} is {pixels.Width} by {pixels.Height}; an animation is a column of {BlockAtlas.Tile} by {BlockAtlas.Tile} frames.");
            }

            loaded.Add((texture, pixels.Rgba, pixels.Height / BlockAtlas.Tile));
            world.Release(image);
        }

        s_moving = [.. loaded];
    }

    /// <summary>A frame of the world played: each animation's next frame shown once it is due.</summary>
    /// <param name="world">The world.</param>
    /// <param name="atlas">The block atlas, which keeps each moving texture's image.</param>
    /// <param name="elapsed">Seconds since the last, which a paused world gives none of.</param>
    public static void Step(World world, BlockAtlas atlas, float elapsed)
    {
        s_time += elapsed;
        long frame = (long)(s_time * FramesPerSecond);
        if (frame == s_shown)
        {
            return;
        }

        s_shown = frame;
        const int Bytes = BlockAtlas.Tile * BlockAtlas.Tile * 4;
        foreach ((ImageAddress texture, byte[] frames, int count) in s_moving)
        {
            atlas.Show(world, texture, frames.AsSpan((int)(frame % count) * Bytes, Bytes));
        }
    }
}
