using System.Numerics;
using Abyss.Core;

namespace AbyssCraft;

/// <summary>
/// Every block texture in one image, composed as the game starts, so all terrain is drawn with four
/// materials: one image, and a draw call a section's layer rather than one a texture. Water is the
/// one drawn from an image of its own, which moves (<see cref="Animations"/>). The four run the
/// terrain's own shaders, which light a face by the sky, fire and crystals as its corners say
/// (<c>shaders/lighting.wgsl</c>): water's its own, whose surface rises and falls with waves
/// (<c>shaders/water.wgsl</c>), and the rest <c>shaders/terrain.wgsl</c>.
/// </summary>
/// <remarks>
/// <para>
/// Each 16 by 16 tile sits in a cell of its own with a border of its edge pixels repeated around it,
/// so a mipmap, which averages neighbors, takes the tile's own colors at its edge and never the next
/// tile's. Mipmaps stop at a tile 2 texels wide, where the border is still one. Drawn point-filtered,
/// for the pixels to stay pixels.
/// </para>
/// <para>
/// <b>A texture that moves has an image of its own</b>, 16 by 16, its layer's material drawing it: a
/// frame given to the atlas would be the whole atlas made again and sent to the GPU, about ten
/// milliseconds each time, where a tile alone is next to nothing.
/// </para>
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

    // The whole of an image of its own, as a block's faces show a tile.
    private static readonly TileRect Whole = new(0f, 0f, 1f, 1f);

    private readonly Dictionary<string, TileRect> _rects;
    private readonly Dictionary<string, byte[]> _pixels;
    private readonly Dictionary<string, ImageId> _apart;
    private readonly MaterialSpec[] _specs;
    private readonly Dictionary<(BlockLayer Layer, int Shade), MaterialId> _shaded = [];
    private float _daylight = -1f;

    private BlockAtlas(ImageId image, int width, int height, Dictionary<string, TileRect> rects, Dictionary<string, byte[]> pixels, Dictionary<string, ImageId> apart, MaterialSpec[] specs, MaterialId solid, MaterialId cutout, MaterialId water, MaterialId glossy, MaterialId crack)
    {
        _specs = specs;
        Image = image;
        Width = width;
        Height = height;
        _rects = rects;
        _pixels = pixels;
        _apart = apart;
        Solid = solid;
        Cutout = cutout;
        Water = water;
        Glossy = glossy;
        Crack = crack;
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

    /// <summary>What water is drawn with: see-through, both sides, from the water's image of its own.</summary>
    public MaterialId Water { get; }

    /// <summary>What ice is drawn with: opaque, and smooth enough to catch the sun and the moon as the water does.</summary>
    public MaterialId Glossy { get; }

    /// <summary>
    /// What a block's cracks are drawn with as it is dug (<see cref="Hands.Cracks"/>): over it, their
    /// dark showing through as much as they are opaque, the same in any light.
    /// </summary>
    public MaterialId Crack { get; }

    /// <summary>The material a layer of terrain is drawn with.</summary>
    public MaterialId MaterialOf(BlockLayer layer) => layer switch
    {
        BlockLayer.Cutout => Cutout,
        BlockLayer.Water => Water,
        BlockLayer.Glossy => Glossy,
        _ => Solid,
    };

    /// <summary>How many steps <see cref="Shaded"/> darkens a material in: as dark as a cave's darkest is level 0.</summary>
    public const int ShadeSteps = 16;

    /// <summary>
    /// What a block's item lying in the world is drawn with (<see cref="Drops"/>): its layer's
    /// material, as dark as level <paramref name="shade"/> of <see cref="ShadeSteps"/> says, so it is
    /// shaded as the blocks round it are; each made once, as it is first asked for.
    /// </summary>
    public MaterialId Shaded(World world, BlockLayer layer, int shade)
    {
        shade = Math.Clamp(shade, 0, ShadeSteps - 1);
        if (!_shaded.TryGetValue((layer, shade), out MaterialId made))
        {
            MaterialSpec spec = _specs[(int)layer];
            float gray = (float)shade / (ShadeSteps - 1);
            (spec.Red, spec.Green, spec.Blue) = (spec.Red * gray, spec.Green * gray, spec.Blue * gray);
            made = world.CreateMaterial(spec);
            _shaded[(layer, shade)] = made;
        }

        return made;
    }

    /// <summary>
    /// Tells the terrain how much daylight there is, from 0 at night to 1 by day (<see cref="Sky.Daylight"/>),
    /// which a lamp's light is less of where the sky reaches; only as it changes, each change being
    /// four materials made again.
    /// </summary>
    public void Daylight(World world, float daylight)
    {
        if (MathF.Abs(daylight - _daylight) < 0.004f && (daylight is > 0f and < 1f || daylight == _daylight))
        {
            return;
        }

        _daylight = daylight;
        foreach (MaterialId material in (MaterialId[])[Solid, Cutout, Water, Glossy])
        {
            world.SetFloat(material, "daylight", daylight);
        }
    }

    /// <summary>Where a block's texture is: its tile in the atlas, or the whole of its image of its own.</summary>
    public TileRect Rect(ImageAddress? texture) =>
        texture is null ? default : _apart.ContainsKey(texture.Address) ? Whole : _rects[texture.Address];

    /// <summary>A texture's pixels as it was read, 16 by 16, four bytes a pixel: what the icons are drawn from.</summary>
    public ReadOnlySpan<byte> PixelsOf(ImageAddress texture) => _pixels[texture.Address];

    /// <summary>
    /// Shows <paramref name="frame"/>, 16 by 16 pixels, as a texture drawn from an image of its own: a
    /// frame of its animation (<see cref="Animations"/>), its mipmaps made of it.
    /// </summary>
    public void Show(World world, ImageAddress texture, ReadOnlySpan<byte> frame) =>
        world.UpdateImage(_apart[texture.Address], Tile, Tile, frame);

    /// <summary>
    /// Reads every texture a block names (<see cref="Blocks.Textures"/>) and the cracks' stages,
    /// composes the atlas of all but those that move (<see cref="Animations.Textures"/>), which have
    /// images of their own, and makes its materials: as the game starts, awaited by the flow that
    /// starts the world.
    /// </summary>
    /// <exception cref="InvalidOperationException">A texture failed to load or is not 16 by 16.</exception>
    public static async Task<BlockAtlas> Build(World world, GameCode code)
    {
        var loads = Blocks.Textures.Concat(Hands.Cracks).Select(texture => (texture.Address, Image: world.LoadImage(texture))).ToList();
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

        var moving = new HashSet<string>(Animations.Textures.Select(texture => texture.Address), StringComparer.Ordinal);
        var apart = new Dictionary<string, ImageId>(StringComparer.Ordinal);
        foreach ((string address, byte[] rgba) in tiles.Where(tile => moving.Contains(tile.Address)))
        {
            ImageId own = world.CreateImage(Tile, Tile, rgba);
            world.SetImageSampling(own, new ImageSampling { Filter = ImportFilter.Point, Wrap = ImportWrap.Clamp, MipLevels = MipLevels });
            apart[address] = own;
        }

        List<(string Address, byte[] Rgba)> atlased = [.. tiles.Where(tile => !moving.Contains(tile.Address))];
        int rows = (atlased.Count + Columns - 1) / Columns;
        int width = Columns * Cell;
        int height = (int)BitOperations.RoundUpToPowerOf2((uint)(rows * Cell));
        byte[] atlas = new byte[width * height * 4];
        var rects = new Dictionary<string, TileRect>(StringComparer.Ordinal);
        for (int i = 0; i < atlased.Count; i++)
        {
            int left = (i % Columns * Cell) + Border;
            int top = (i / Columns * Cell) + Border;
            Place(atlas, width, atlased[i].Rgba, left, top);
            rects[atlased[i].Address] = new TileRect((float)left / width, (float)top / height, (float)(left + Tile) / width, (float)(top + Tile) / height);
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

        MaterialSpec water = solid.WithTexture(apart.TryGetValue(Addresses.Blocks.Water.Address, out ImageId flowing) ? flowing.Value : image.Value);
        water.Alpha = 0.78f;
        water.AlphaMode = (uint)AlphaKind.Blend;
        water.DoubleSided = 1;
        water.PerceptualRoughness = 0.25f;
        water.Reflectance = 0.4f;

        MaterialSpec glossy = solid;
        glossy.PerceptualRoughness = 0.25f;
        glossy.Reflectance = 0.4f;

        MaterialSpec crack = MaterialSpec.Default.WithTexture(image.Value);
        crack.Unlit = 1;
        crack.AlphaMode = (uint)AlphaKind.Blend;

        // The terrain itself, on its own shader: Bevy's own surface's settings above are what an item
        // lying in the world is drawn with (Shaded).
        ShaderId terrain = world.LoadShader(Shaders.Terrain);
        MaterialId Terrain(ImageId texture, AlphaKind alpha, bool bothSides, float roughness, float reflectance, float opacity = 1f, ShaderId? runs = null)
        {
            ShaderId shader = runs ?? terrain;
            MaterialId made = world.CreateMaterial(shader);
            world.SetTexture(made, "blocks", texture);
            world.SetAlphaMode(made, alpha);
            world.SetDoubleSided(made, bothSides);
            world.SetFloat(made, "roughness", roughness);
            world.SetFloat(made, "reflectance", reflectance);
            world.SetVector(made, "tint", new Vector4(1f, 1f, 1f, opacity));
            return made;
        }

        Log.Info($"block atlas: {atlased.Count} textures in {width} by {height}, {apart.Count} apart");
        MaterialSpec[] specs = [solid, cutout, water, glossy];
        return new BlockAtlas(
            image,
            width,
            height,
            rects,
            tiles.ToDictionary(tile => tile.Address, tile => tile.Rgba, StringComparer.Ordinal),
            apart,
            specs,
            Terrain(image, AlphaKind.Opaque, bothSides: false, roughness: 1f, reflectance: 0.15f),
            Terrain(image, AlphaKind.Mask, bothSides: true, roughness: 1f, reflectance: 0.15f),
            Terrain(new ImageId(water.BaseColorTexture), AlphaKind.Blend, bothSides: true, roughness: 0.25f, reflectance: 0.4f, opacity: water.Alpha, runs: world.LoadShader(Shaders.Water)),
            Terrain(image, AlphaKind.Opaque, bothSides: false, roughness: 0.25f, reflectance: 0.4f),
            world.CreateMaterial(crack));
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
