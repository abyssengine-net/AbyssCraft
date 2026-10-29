using System.Numerics;
using Abyss.Core;

namespace AbyssCraft;

/// <summary>
/// Every block texture in one image, composed as the game starts, so all terrain is drawn with three
/// materials: one image, and a draw call a section rather than one a texture.
/// </summary>
/// <remarks>
/// Each 16 by 16 tile sits in a cell of its own with a border of its edge pixels repeated around it,
/// so a mipmap, which averages neighbors, takes the tile's own colors at its edge and never the next
/// tile's. Mipmaps stop at a tile 2 texels wide, where the border is still one. Drawn point-filtered,
/// for the pixels to stay pixels.
/// </remarks>
public sealed class BlockAtlas
{
    /// <summary>A tile's side, in texels: the block textures' size.</summary>
    public const int Tile = 16;

    /// <summary>How many of a tile's edge texels are repeated round it.</summary>
    public const int Border = 8;

    private const int Cell = Tile + (2 * Border);
    private const int Columns = 8;
    private const int MipLevels = 4;

    private readonly Dictionary<string, TileRect> _rects;
    private readonly Dictionary<string, byte[]> _pixels;

    private BlockAtlas(ImageId image, int width, int height, Dictionary<string, TileRect> rects, Dictionary<string, byte[]> pixels, MaterialId solid, MaterialId cutout, MaterialId water)
    {
        Image = image;
        Width = width;
        Height = height;
        _rects = rects;
        _pixels = pixels;
        Solid = solid;
        Cutout = cutout;
        Water = water;
    }

    /// <summary>The atlas itself.</summary>
    public ImageId Image { get; }

    /// <summary>Texels across.</summary>
    public int Width { get; }

    /// <summary>Texels down.</summary>
    public int Height { get; }

    /// <summary>What opaque blocks are drawn with.</summary>
    public MaterialId Solid { get; }

    /// <summary>What leaves, plants and glass are drawn with: cut out where their texture is clear, both sides.</summary>
    public MaterialId Cutout { get; }

    /// <summary>What water is drawn with: see-through, both sides.</summary>
    public MaterialId Water { get; }

    /// <summary>The material a layer of terrain is drawn with.</summary>
    public MaterialId MaterialOf(BlockLayer layer) => layer switch
    {
        BlockLayer.Cutout => Cutout,
        BlockLayer.Water => Water,
        _ => Solid,
    };

    /// <summary>Where a block's texture is in the atlas.</summary>
    public TileRect Rect(ImageAddress? texture) => texture is null ? default : _rects[texture.Address];

    /// <summary>A texture's pixels as it was read, 16 by 16, four bytes a pixel: what the icons are drawn from.</summary>
    public ReadOnlySpan<byte> PixelsOf(ImageAddress texture) => _pixels[texture.Address];

    /// <summary>
    /// Reads every texture a block names (<see cref="Blocks.Textures"/>), composes the atlas, and
    /// makes its materials: as the game starts, awaited by the flow that starts the world.
    /// </summary>
    /// <exception cref="InvalidOperationException">A texture failed to load or is not 16 by 16.</exception>
    public static async Task<BlockAtlas> Build(World world, GameCode code)
    {
        var loads = Blocks.Textures.Select(texture => (texture.Address, Image: world.LoadImage(texture))).ToList();
        var tiles = new List<(string Address, byte[] Rgba)>();
        foreach ((string address, ImageId loading) in loads)
        {
            if (await code.Loaded(loading) != AssetState.Loaded)
            {
                throw new InvalidOperationException($"The block texture {address} did not load.");
            }

            ImagePixels pixels = world.PixelsOf(loading);
            if (pixels.Width != Tile || pixels.Height != Tile)
            {
                throw new InvalidOperationException($"The block texture {address} is {pixels.Width} by {pixels.Height}; block textures are {Tile} by {Tile}.");
            }

            tiles.Add((address, pixels.Rgba));
            world.Release(loading);
        }

        int rows = (tiles.Count + Columns - 1) / Columns;
        int width = Columns * Cell;
        int height = (int)BitOperations.RoundUpToPowerOf2((uint)(rows * Cell));
        byte[] atlas = new byte[width * height * 4];
        var rects = new Dictionary<string, TileRect>(StringComparer.Ordinal);
        for (int i = 0; i < tiles.Count; i++)
        {
            int left = (i % Columns * Cell) + Border;
            int top = (i / Columns * Cell) + Border;
            Place(atlas, width, tiles[i].Rgba, left, top);
            rects[tiles[i].Address] = new TileRect((float)left / width, (float)top / height, (float)(left + Tile) / width, (float)(top + Tile) / height);
        }

        ImageId image = world.CreateImage(width, height, atlas);
        world.SetImageSampling(image, new ImageSampling { Filter = ImportFilter.Point, Wrap = ImportWrap.Clamp, MipLevels = MipLevels });

        MaterialSpec solid = MaterialSpec.Default.WithTexture(image.Value);
        solid.PerceptualRoughness = 1f;
        solid.Reflectance = 0.15f;

        MaterialSpec cutout = solid;
        cutout.AlphaMode = (uint)AlphaKind.Mask;
        cutout.AlphaCutoff = 0.5f;
        cutout.DoubleSided = 1;

        MaterialSpec water = solid;
        water.Alpha = 0.78f;
        water.AlphaMode = (uint)AlphaKind.Blend;
        water.DoubleSided = 1;
        water.PerceptualRoughness = 0.25f;
        water.Reflectance = 0.4f;

        Log.Info($"block atlas: {tiles.Count} textures in {width} by {height}");
        return new BlockAtlas(image, width, height, rects, tiles.ToDictionary(tile => tile.Address, tile => tile.Rgba, StringComparer.Ordinal), world.CreateMaterial(solid), world.CreateMaterial(cutout), world.CreateMaterial(water));
    }

    /// <summary>A tile into the atlas at (left, top), its edge texels repeated out across its border.</summary>
    private static void Place(byte[] atlas, int width, byte[] tile, int left, int top)
    {
        for (int y = -Border; y < Tile + Border; y++)
        {
            int fromY = Math.Clamp(y, 0, Tile - 1);
            for (int x = -Border; x < Tile + Border; x++)
            {
                int fromX = Math.Clamp(x, 0, Tile - 1);
                tile.AsSpan(((fromY * Tile) + fromX) * 4, 4).CopyTo(atlas.AsSpan((((top + y) * width) + left + x) * 4, 4));
            }
        }
    }

}

/// <summary>Where a tile is in the atlas, as texture coordinates: left, top, right, bottom.</summary>
public readonly record struct TileRect(float U0, float V0, float U1, float V1);
