using Abyss.Core;

namespace AbyssCraft;

/// <summary>
/// Every kind of block, as a chunk stores it, two bytes a block; and, after them, what the inventory
/// holds that is never placed in the world: a rocket.
/// </summary>
public enum Block : ushort
{
    Air,
    Stone,
    Cobblestone,
    Dirt,
    Grass,
    SnowGrass,
    Sand,
    Sandstone,
    Gravel,
    Bedrock,
    Log,
    Planks,
    Leaves,
    Water,
    CoalOre,
    IronOre,
    GoldOre,
    Snow,
    Ice,
    Cactus,
    TallGrass,
    FlowerRed,
    FlowerYellow,
    Glass,
    Bricks,

    /// <summary>An item, not a block: shot from the hand, never placed (<see cref="Rockets"/>).</summary>
    Rocket,
}

/// <summary>How a block is drawn: nothing, a cube, or two crossed planes, as a plant is; or not at all, an item that is never placed.</summary>
public enum BlockShape : byte
{
    None,
    Cube,
    Cross,

    /// <summary>An item, never in the world: flat in the inventory, two crossed planes as it lies or flies.</summary>
    Item,
}

/// <summary>Which of the four terrain materials draws a block.</summary>
public enum BlockLayer : byte
{
    /// <summary>Opaque.</summary>
    Solid,

    /// <summary>Cut out where its texture is clear: leaves, plants, glass.</summary>
    Cutout,

    /// <summary>See-through, sorted: water.</summary>
    Water,

    /// <summary>Opaque and smooth, catching the sun and the moon as the water does: ice.</summary>
    Glossy,
}

/// <summary>What a kind of block is: its textures, its shape and how it meets its neighbors.</summary>
/// <param name="Id">The block.</param>
/// <param name="Name">What a player calls it.</param>
/// <param name="Top">Its top's texture; none for air.</param>
/// <param name="Side">Its four sides' texture.</param>
/// <param name="Bottom">Its bottom's texture.</param>
/// <param name="Shape">How it is drawn.</param>
/// <param name="Layer">Which material draws it.</param>
/// <param name="Solid">Whether a player and a ray stop at it.</param>
/// <param name="Opaque">Whether it hides the faces of the blocks beside it.</param>
public sealed record BlockKind(Block Id, string Name, ImageAddress? Top, ImageAddress? Side, ImageAddress? Bottom, BlockShape Shape, BlockLayer Layer, bool Solid, bool Opaque)
{
    /// <summary>Whether a face of this block is drawn toward <paramref name="neighbor"/>.</summary>
    public bool ShowsFaceTo(BlockKind neighbor)
    {
        if (neighbor.Opaque)
        {
            return false;
        }

        // Water against water, glass against glass and leaves against leaves are one body with no
        // face between: a canopy is drawn as its outside, which hides what little of its inside its
        // leaves let through, at a fraction of the faces.
        return !(neighbor.Id == Id && Id is Block.Water or Block.Glass or Block.Leaves);
    }
}

/// <summary>The table of every kind of block.</summary>
public static class Blocks
{
    private static readonly BlockKind[] Table = Build();

    /// <summary>How many layers there are: a section has a mesh for each it has blocks of.</summary>
    public const int Layers = 4;

    /// <summary>Every kind, by its <see cref="Block"/> number.</summary>
    public static IReadOnlyList<BlockKind> All => Table;

    /// <summary>What a block is.</summary>
    public static BlockKind Of(Block block) => Table[(int)block];

    /// <summary>
    /// What breaking a block gives, as the genre has it: grass its dirt, stone its cobbles, leaves,
    /// tall grass, glass and ice nothing; and what nothing breaks, air, water and bedrock, nothing.
    /// </summary>
    public static Block DropOf(Block block) => block switch
    {
        Block.Grass or Block.SnowGrass => Block.Dirt,
        Block.Stone => Block.Cobblestone,
        Block.Air or Block.Water or Block.Bedrock or Block.Leaves or Block.TallGrass or Block.Glass or Block.Ice => Block.Air,
        _ => block,
    };

    /// <summary>
    /// How long a block takes to break, in seconds of Attack held on it: a plant at once, what is
    /// soft in half a second or so, wood and stone in one or two, ore longest; and what nothing
    /// breaks, air, water and bedrock, never.
    /// </summary>
    public static float BreakSecondsOf(Block block) => block switch
    {
        Block.TallGrass or Block.FlowerRed or Block.FlowerYellow => 0f,
        Block.Leaves => 0.3f,
        Block.Snow => 0.35f,
        Block.Cactus => 0.4f,
        Block.Glass => 0.45f,
        Block.Dirt or Block.Sand or Block.Ice => 0.5f,
        Block.Grass or Block.SnowGrass or Block.Gravel => 0.6f,
        Block.Sandstone => 1f,
        Block.Planks => 1.2f,
        Block.Log => 1.4f,
        Block.Stone => 1.5f,
        Block.Cobblestone => 1.7f,
        Block.Bricks => 1.8f,
        Block.CoalOre => 2f,
        Block.IronOre => 2.4f,
        Block.GoldOre => 2.6f,
        _ => float.PositiveInfinity,
    };

    /// <summary>Every texture the blocks name, each once.</summary>
    public static IEnumerable<ImageAddress> Textures =>
        Table.SelectMany(kind => new[] { kind.Top, kind.Side, kind.Bottom }).OfType<ImageAddress>().DistinctBy(texture => texture.Address);

    private static BlockKind[] Build()
    {
        BlockKind Cube(Block id, string name, ImageAddress all, BlockLayer layer = BlockLayer.Solid, bool opaque = true) =>
            new(id, name, all, all, all, BlockShape.Cube, layer, Solid: true, opaque);
        BlockKind Sided(Block id, string name, ImageAddress top, ImageAddress side, ImageAddress bottom) =>
            new(id, name, top, side, bottom, BlockShape.Cube, BlockLayer.Solid, Solid: true, Opaque: true);
        BlockKind Plant(Block id, string name, ImageAddress texture) =>
            new(id, name, texture, texture, texture, BlockShape.Cross, BlockLayer.Cutout, Solid: false, Opaque: false);

        BlockKind[] table =
        [
            new(Block.Air, "Air", null, null, null, BlockShape.None, BlockLayer.Solid, Solid: false, Opaque: false),
            Cube(Block.Stone, "Stone", Addresses.Blocks.Stone),
            Cube(Block.Cobblestone, "Cobblestone", Addresses.Blocks.Cobblestone),
            Cube(Block.Dirt, "Dirt", Addresses.Blocks.Dirt),
            Sided(Block.Grass, "Grass", Addresses.Blocks.GrassTop, Addresses.Blocks.GrassSide, Addresses.Blocks.Dirt),
            Sided(Block.SnowGrass, "Snowy Grass", Addresses.Blocks.Snow, Addresses.Blocks.SnowGrassSide, Addresses.Blocks.Dirt),
            Cube(Block.Sand, "Sand", Addresses.Blocks.Sand),
            Sided(Block.Sandstone, "Sandstone", Addresses.Blocks.SandstoneTop, Addresses.Blocks.SandstoneSide, Addresses.Blocks.SandstoneTop),
            Cube(Block.Gravel, "Gravel", Addresses.Blocks.Gravel),
            Cube(Block.Bedrock, "Bedrock", Addresses.Blocks.Bedrock),
            Sided(Block.Log, "Log", Addresses.Blocks.LogTop, Addresses.Blocks.LogSide, Addresses.Blocks.LogTop),
            Cube(Block.Planks, "Planks", Addresses.Blocks.Planks),
            Cube(Block.Leaves, "Leaves", Addresses.Blocks.Leaves, BlockLayer.Cutout, opaque: false),
            new(Block.Water, "Water", Addresses.Blocks.Water, Addresses.Blocks.Water, Addresses.Blocks.Water, BlockShape.Cube, BlockLayer.Water, Solid: false, Opaque: false),
            Cube(Block.CoalOre, "Coal Ore", Addresses.Blocks.CoalOre),
            Cube(Block.IronOre, "Iron Ore", Addresses.Blocks.IronOre),
            Cube(Block.GoldOre, "Gold Ore", Addresses.Blocks.GoldOre),
            Cube(Block.Snow, "Snow", Addresses.Blocks.Snow),
            Cube(Block.Ice, "Ice", Addresses.Blocks.Ice, BlockLayer.Glossy),
            Sided(Block.Cactus, "Cactus", Addresses.Blocks.CactusTop, Addresses.Blocks.CactusSide, Addresses.Blocks.CactusTop),
            Plant(Block.TallGrass, "Tall Grass", Addresses.Blocks.TallGrass),
            Plant(Block.FlowerRed, "Poppy", Addresses.Blocks.FlowerRed),
            Plant(Block.FlowerYellow, "Dandelion", Addresses.Blocks.FlowerYellow),
            Cube(Block.Glass, "Glass", Addresses.Blocks.Glass, BlockLayer.Cutout, opaque: false),
            Cube(Block.Bricks, "Bricks", Addresses.Blocks.Bricks),
            new(Block.Rocket, "Rocket", null, Addresses.Blocks.Rocket, null, BlockShape.Item, BlockLayer.Cutout, Solid: false, Opaque: false),
        ];

        for (int i = 0; i < table.Length; i++)
        {
            if ((int)table[i].Id != i)
            {
                throw new InvalidOperationException($"{table[i].Id} is at {i} of the block table; it has to be at {(int)table[i].Id}.");
            }
        }

        return table;
    }
}
