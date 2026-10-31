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
    // How each layer looks: how it is drawn over what is behind it, whether from both sides, how rough
    // and how shiny, and how opaque.
    private static readonly Look[] Looks =
    [
        new(AlphaKind.Opaque, BothSides: false, Roughness: 1f, Reflectance: 0.15f),
        new(AlphaKind.Mask, BothSides: true, Roughness: 1f, Reflectance: 0.15f),
        new(AlphaKind.Blend, BothSides: true, Roughness: 0.25f, Reflectance: 0.4f, Opacity: 0.78f),
        new(AlphaKind.Opaque, BothSides: false, Roughness: 0.25f, Reflectance: 0.4f),
    ];

    private readonly ShaderId _terrain;
    private readonly Dictionary<(BlockLayer Layer, int Steps), MaterialId> _items = [];
    private readonly List<MaterialId> _lit = [];
    private float _daylight = -1f;
    private float _heldFire;
    private float _heldCold;

    private BlockAtlas(ImageId image, int width, int height, Dictionary<string, TileRect> rects, Dictionary<string, byte[]> pixels, Dictionary<string, ImageId> apart, ShaderId terrain, MaterialId solid, MaterialId cutout, MaterialId water, MaterialId glossy, MaterialId crack)
    {
        _terrain = terrain;
        _lit.AddRange([solid, cutout, water, glossy]);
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

    /// <summary>
    /// What a block's item lying or flying in the world is drawn with (<see cref="Drops"/>,
    /// <see cref="Rockets"/>): its layer's look on the terrain's shader, lit as a face would be by
    /// <paramref name="light"/>, each of its kinds to a fifteenth, or glowing as its block does where
    /// <paramref name="glows"/>; each made once, as it is first asked for, and lit by the daylight and
    /// what the hand holds from then on.
    /// </summary>
    public MaterialId Lit(World world, BlockLayer layer, Light light, bool glows)
    {
        int steps = glows ? -1 : light.Steps;
        if (!_items.TryGetValue((layer, steps), out MaterialId made))
        {
            made = Made(world, _terrain, Image, Looks[(int)(layer == BlockLayer.Water ? BlockLayer.Solid : layer)]);
            world.SetVector(made, "light", light.Color(glows));
            Follow(world, made);
            _items[(layer, steps)] = made;
        }

        return made;
    }

    /// <summary>
    /// Has a material running the terrain's lighting (shaders/lighting.wgsl) lit by the daylight and
    /// by what the hand holds as the terrain is: a broken block's bits' (<see cref="Bits"/>).
    /// </summary>
    public void Follow(World world, MaterialId material)
    {
        if (_lit.Contains(material))
        {
            return;
        }

        _lit.Add(material);
        if (_daylight >= 0f)
        {
            world.SetFloat(material, "daylight", _daylight);
        }

        world.SetVector(material, "held_light", new Vector4(_heldFire, _heldCold, 0f, 0f));
    }

    /// <summary>
    /// Tells everything the terrain's lighting draws how much daylight there is, from 0 at night to 1
    /// by day (<see cref="Sky.Daylight"/>), which a lamp's light is less of where the sky reaches;
    /// only as it changes by a fiftieth, or reaches night or day. A material changed is every entity
    /// drawn with it made again by Bevy (bevy_pbr's check_entities_needing_specialization), the
    /// terrain's thousands of sections, a few milliseconds each time.
    /// </summary>
    public void Daylight(World world, float daylight)
    {
        if (MathF.Abs(daylight - _daylight) < 0.02f && (daylight is > 0f and < 1f || daylight == _daylight))
        {
            return;
        }

        _daylight = daylight;
        foreach (MaterialId material in _lit)
        {
            world.SetFloat(material, "daylight", daylight);
        }
    }

    /// <summary>
    /// Lights what the terrain's lighting draws round the eye with what the hand holds: fire's and
    /// the crystals' light, as levels from 0 to 1 (<see cref="Blocks.LightOf"/>), a level less a block
    /// away as a lamp put there would but through whatever is between, on the faces turned toward it;
    /// none to put it out. Where the eye is the shader reads from the view, so only a change of what
    /// is held changes the materials, as each change is every entity drawn with them made again.
    /// </summary>
    public void Held(World world, float fire, float cold)
    {
        if (fire == _heldFire && cold == _heldCold)
        {
            return;
        }

        (_heldFire, _heldCold) = (fire, cold);
        foreach (MaterialId material in _lit)
        {
            world.SetVector(material, "held_light", new Vector4(fire, cold, 0f, 0f));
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

        MaterialSpec crack = MaterialSpec.Default.WithTexture(image.Value);
        crack.Unlit = 1;
        crack.AlphaMode = (uint)AlphaKind.Blend;

        ImageId water = apart.TryGetValue(Addresses.Blocks.Water.Address, out ImageId flowing) ? flowing : image;
        ShaderId terrain = world.LoadShader(Shaders.Terrain);
        Log.Info($"block atlas: {atlased.Count} textures in {width} by {height}, {apart.Count} apart");
        return new BlockAtlas(
            image,
            width,
            height,
            rects,
            tiles.ToDictionary(tile => tile.Address, tile => tile.Rgba, StringComparer.Ordinal),
            apart,
            terrain,
            Made(world, terrain, image, Looks[(int)BlockLayer.Solid]),
            Made(world, terrain, image, Looks[(int)BlockLayer.Cutout]),
            Made(world, world.LoadShader(Shaders.Water), water, Looks[(int)BlockLayer.Water]),
            Made(world, terrain, image, Looks[(int)BlockLayer.Glossy]),
            world.CreateMaterial(crack));
    }

    // A material running `shader` drawing `texture`, looking as `look` says.
    private static MaterialId Made(World world, ShaderId shader, ImageId texture, Look look)
    {
        MaterialId made = world.CreateMaterial(shader);
        world.SetTexture(made, "blocks", texture);
        world.SetAlphaMode(made, look.Alpha);
        world.SetDoubleSided(made, look.BothSides);
        world.SetFloat(made, "roughness", look.Roughness);
        world.SetFloat(made, "reflectance", look.Reflectance);
        world.SetVector(made, "tint", new Vector4(1f, 1f, 1f, look.Opacity));
        return made;
    }

    // How a layer's material looks.
    private readonly record struct Look(AlphaKind Alpha, bool BothSides, float Roughness, float Reflectance, float Opacity = 1f);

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
