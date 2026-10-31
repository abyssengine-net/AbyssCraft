using Abyss.Core;

namespace AbyssCraft;

/// <summary>
/// Each block's icon, as the hotbar and the inventory show it: a cube seen from above and to the
/// side, its top, left and right faces drawn from the block's own textures texel by texel, the sides
/// shaded, as the genre draws a block in a slot; a plant its picture, flat. Drawn into one image as
/// the world starts, each icon a square of it, sampled by point so its pixels stay pixels.
/// </summary>
public sealed class Icons
{
    /// <summary>An icon's width and height, in pixels.</summary>
    public const int Size = 48;

    private const int Columns = 8;

    // How bright each face is: the top as lit, the left and right in shade.
    private const float Left = 0.8f, Right = 0.62f;

    private readonly Dictionary<Block, (int X, int Y)> _at;

    private Icons(ImageId image, int width, int height, Dictionary<Block, (int X, int Y)> at)
    {
        Image = image;
        Width = width;
        Height = height;
        _at = at;
    }

    /// <summary>The image every icon is a square of.</summary>
    public ImageId Image { get; }

    /// <summary>The image's width, in pixels.</summary>
    public int Width { get; }

    /// <summary>The image's height, in pixels.</summary>
    public int Height { get; }

    /// <summary>Where a block's icon is in <see cref="Image"/>, its top-left corner in pixels; none for a block nothing carries.</summary>
    public (int X, int Y)? At(Block block) => _at.TryGetValue(block, out (int X, int Y) at) ? at : null;

    /// <summary>Draws every block's icon from its textures in the atlas, as the world starts.</summary>
    public static Icons Build(World world, BlockAtlas atlas)
    {
        // Only what is carried has an icon: a torch or a ladder on a wall, and a door's upper half, are
        // the torch, the ladder and the door.
        BlockKind[] kinds = [.. Blocks.All.Where(kind => kind.Id is not (Block.Air or Block.Water) && kind.Side is not null && Blocks.ItemOf(kind.Id) == kind.Id)];
        int rows = (kinds.Length + Columns - 1) / Columns;
        int width = Columns * Size, height = rows * Size;
        byte[] rgba = new byte[width * height * 4];
        var at = new Dictionary<Block, (int X, int Y)>();

        for (int i = 0; i < kinds.Length; i++)
        {
            BlockKind kind = kinds[i];
            (int x, int y) = (i % Columns * Size, i / Columns * Size);
            at[kind.Id] = (x, y);
            if (kind.Shape == BlockShape.Cube)
            {
                Cube(rgba, width, x, y, atlas.PixelsOf(kind.Top ?? kind.Side!), atlas.PixelsOf(kind.Side!));
            }
            else
            {
                Flat(rgba, width, x, y, atlas.PixelsOf(kind.Side!));
            }
        }

        ImageId image = world.CreateImage(width, height, rgba);
        world.SetImageSampling(image, new ImageSampling { Filter = ImportFilter.Point, Wrap = ImportWrap.Clamp, MipLevels = 1 });
        return new Icons(image, width, height, at);
    }

    // A cube in the square at (left, top): its top a diamond twice as wide as it is tall, its two
    // sides below it as tall as the diamond is wide halved, each pixel the texel under its middle.
    private static void Cube(byte[] rgba, int width, int left, int top, ReadOnlySpan<byte> above, ReadOnlySpan<byte> side)
    {
        const float Margin = 2f;
        const float Wide = Size - (2f * Margin);
        float half = Wide / 2f, quarter = Wide / 4f, tall = Wide / 2f;
        float middle = Size / 2f;

        for (int py = 0; py < Size; py++)
        {
            for (int px = 0; px < Size; px++)
            {
                float x = px + 0.5f - middle, y = py + 0.5f - Margin;

                // The top: x = (u - v) half, y = (u + v) quarter, from its top corner.
                float u = ((x / half) + (y / quarter)) / 2f, v = ((y / quarter) - (x / half)) / 2f;
                if (u is >= 0f and < 1f && v is >= 0f and < 1f)
                {
                    Put(rgba, width, left + px, top + py, above, u, v, 1f);
                    continue;
                }

                // The left side: from the diamond's left corner across to its bottom corner, then down.
                float across = (x + half) / half;
                float down = (y - quarter - (across * quarter)) / tall;
                if (across is >= 0f and < 1f && down is >= 0f and < 1f)
                {
                    Put(rgba, width, left + px, top + py, side, across, down, Left);
                    continue;
                }

                // The right side: from the diamond's bottom corner across to its right corner, then down.
                across = x / half;
                down = (y - (2f * quarter) + (across * quarter)) / tall;
                if (across is >= 0f and < 1f && down is >= 0f and < 1f)
                {
                    Put(rgba, width, left + px, top + py, side, across, down, Right);
                }
            }
        }
    }

    // A picture filling the square at (left, top), each texel three pixels across.
    private static void Flat(byte[] rgba, int width, int left, int top, ReadOnlySpan<byte> picture)
    {
        for (int py = 0; py < Size; py++)
        {
            for (int px = 0; px < Size; px++)
            {
                Put(rgba, width, left + px, top + py, picture, (px + 0.5f) / Size, (py + 0.5f) / Size, 1f);
            }
        }
    }

    // The texel at (u, v) of a 16 by 16 texture, darkened by `light`, into the pixel at (x, y).
    private static void Put(byte[] rgba, int width, int x, int y, ReadOnlySpan<byte> texture, float u, float v, float light)
    {
        int texel = ((Math.Min((int)(v * BlockAtlas.Tile), BlockAtlas.Tile - 1) * BlockAtlas.Tile) + Math.Min((int)(u * BlockAtlas.Tile), BlockAtlas.Tile - 1)) * 4;
        int pixel = ((y * width) + x) * 4;
        rgba[pixel] = (byte)(texture[texel] * light);
        rgba[pixel + 1] = (byte)(texture[texel + 1] * light);
        rgba[pixel + 2] = (byte)(texture[texel + 2] * light);
        rgba[pixel + 3] = texture[texel + 3];
    }
}
