using Abyss.Core;

namespace AbyssCraft;

/// <summary>
/// Every kind of block, as a chunk stores it, two bytes a block; what the inventory holds that is
/// never placed in the world, a rocket; and the blocks that came after it. A save keeps each by its
/// number, so a new one only ever goes at the end.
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

    /// <summary>A torch standing on the block under it; and the torch a player carries, whichever way it was put.</summary>
    Torch,

    /// <summary>A torch on the side of the block south of it, leaning out north (toward -Z).</summary>
    TorchNorth,

    /// <summary>A torch on the side of the block north of it, leaning out south (toward +Z).</summary>
    TorchSouth,

    /// <summary>A torch on the side of the block west of it, leaning out east (toward +X).</summary>
    TorchEast,

    /// <summary>A torch on the side of the block east of it, leaning out west (toward -X).</summary>
    TorchWest,

    /// <summary>A block of warm glass in an iron frame, as bright as a light gets.</summary>
    Lantern,

    /// <summary>Crystals growing in deep caves, glowing cold.</summary>
    Crystal,

    /// <summary>A nuclear bomb: armed as it is put down, it counts ten seconds down and goes off (<see cref="Nukes"/>).</summary>
    Nuke,

    /// <summary>A door's lower half, which way it faces and whether it is open kept beside the blocks (<see cref="Doors"/>); and the door carried.</summary>
    Door,

    /// <summary>A door's upper half, on its lower.</summary>
    DoorTop,

    /// <summary>A ladder on the side of the block south of it, facing north (toward -Z); and the ladder carried, whichever way it was put.</summary>
    Ladder,

    /// <summary>A ladder on the side of the block north of it, facing south (toward +Z).</summary>
    LadderSouth,

    /// <summary>A ladder on the side of the block west of it, facing east (toward +X).</summary>
    LadderEast,

    /// <summary>A ladder on the side of the block east of it, facing west (toward -X).</summary>
    LadderWest,
}

/// <summary>How a block is drawn: nothing, a cube, two crossed planes, as a plant is, or a torch's stick; or not at all, an item that is never placed.</summary>
public enum BlockShape : byte
{
    None,
    Cube,
    Cross,

    /// <summary>A torch's stick, standing up or leaning out from a wall (<see cref="Blocks.LeanOf"/>); flat in the inventory.</summary>
    Torch,

    /// <summary>An item, never in the world: flat in the inventory, two crossed planes as it lies or flies.</summary>
    Item,

    /// <summary>A door's half: drawn not with the blocks but as a panel of its own that swings (<see cref="Doors"/>); flat in the inventory.</summary>
    Door,

    /// <summary>A ladder: one plane against the wall behind it (<see cref="Blocks.LeanOf"/>), climbed; flat in the inventory.</summary>
    Ladder,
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

    /// <summary>The most light anything gives: a lantern's. It goes a level less a block, so 14 blocks out.</summary>
    public const int Brightest = 15;

    /// <summary>
    /// How much light a block gives, of each kind: fire, warm — a lantern's 15, a torch's
    /// 14 — and the crystals' cold 10; none for every other block.
    /// </summary>
    public static (int Fire, int Cold) LightOf(Block block) => block switch
    {
        Block.Lantern => (Brightest, 0),
        Block.Torch or Block.TorchNorth or Block.TorchSouth or Block.TorchEast or Block.TorchWest => (14, 0),
        Block.Crystal => (0, 10),
        _ => (0, 0),
    };

    /// <summary>Whether a block gives light: what a column counts, section by section, so meshing looks for lamps only where there are some.</summary>
    public static bool Shines(Block block) => Shining[(int)block];

    /// <summary>Whether a block's faces glow of themselves, as bright as their texture whatever lights them: every block that gives light.</summary>
    public static bool Glows(Block block) => Shining[(int)block];

    /// <summary>
    /// Which way a torch leans out from its wall, or a ladder faces out from it, as a step across
    /// (x, z); none for a torch standing up, or anything else.
    /// </summary>
    public static (int X, int Z) LeanOf(Block block) => block switch
    {
        Block.TorchNorth or Block.Ladder => (0, -1),
        Block.TorchSouth or Block.LadderSouth => (0, 1),
        Block.TorchEast or Block.LadderEast => (1, 0),
        Block.TorchWest or Block.LadderWest => (-1, 0),
        _ => (0, 0),
    };

    /// <summary>
    /// The ladder facing out from a wall along the step (<paramref name="x"/>, <paramref name="z"/>)
    /// across: what a ladder put against a block's side becomes; none for its top or bottom.
    /// </summary>
    public static Block? LadderFacing(int x, int z) => (x, z) switch
    {
        (0, -1) => Block.Ladder,
        (0, 1) => Block.LadderSouth,
        (1, 0) => Block.LadderEast,
        (-1, 0) => Block.LadderWest,
        _ => null,
    };

    /// <summary>
    /// The torch leaning out from a wall along the step (<paramref name="x"/>, <paramref name="z"/>)
    /// across, or standing up for none: what a torch put against a block's side or top becomes.
    /// </summary>
    public static Block TorchLeaning(int x, int z) => (x, z) switch
    {
        (0, -1) => Block.TorchNorth,
        (0, 1) => Block.TorchSouth,
        (1, 0) => Block.TorchEast,
        (-1, 0) => Block.TorchWest,
        _ => Block.Torch,
    };

    /// <summary>
    /// Where the block a block rests on is, as a step from it: a plant's, a crystal's, a standing
    /// torch's and a door's under it — its upper half's its lower — a torch's or a ladder's on a wall
    /// the wall behind it; none for a block that stands by itself. Taken away, what it held goes with
    /// it.
    /// </summary>
    public static (int X, int Y, int Z)? HolderOf(Block block)
    {
        BlockKind kind = Of(block);
        if (kind.Shape is BlockShape.Torch or BlockShape.Ladder)
        {
            (int x, int z) = LeanOf(block);
            return (-x, x == 0 && z == 0 ? -1 : 0, -z);
        }

        return kind.Shape is BlockShape.Cross or BlockShape.Door ? (0, -1, 0) : null;
    }

    private static readonly bool[] Shining = [.. Enum.GetValues<Block>().Select(block => LightOf(block) != (0, 0))];

    /// <summary>
    /// What breaking a block gives, as the genre has it: grass its dirt, stone its cobbles, a torch or
    /// a ladder on a wall the one carried, a door's lower half the door and its upper nothing, as the
    /// two are one door; leaves, tall grass, glass and ice nothing; and what nothing breaks, air, water
    /// and bedrock, nothing.
    /// </summary>
    public static Block DropOf(Block block) => block switch
    {
        Block.Grass or Block.SnowGrass => Block.Dirt,
        Block.TorchNorth or Block.TorchSouth or Block.TorchEast or Block.TorchWest => Block.Torch,
        Block.LadderSouth or Block.LadderEast or Block.LadderWest => Block.Ladder,
        Block.Stone => Block.Cobblestone,
        Block.Air or Block.Water or Block.Bedrock or Block.Leaves or Block.TallGrass or Block.Glass or Block.Ice or Block.DoorTop => Block.Air,
        _ => block,
    };

    /// <summary>
    /// What a block is carried as, picked with the middle button: a torch or a ladder on a wall the one
    /// carried, a door's upper half the door, and air and water nothing. Every block carried is its own.
    /// </summary>
    public static Block ItemOf(Block block) => block switch
    {
        Block.TorchNorth or Block.TorchSouth or Block.TorchEast or Block.TorchWest => Block.Torch,
        Block.LadderSouth or Block.LadderEast or Block.LadderWest => Block.Ladder,
        Block.DoorTop => Block.Door,
        Block.Water => Block.Air,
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
        Block.Torch or Block.TorchNorth or Block.TorchSouth or Block.TorchEast or Block.TorchWest => 0f,
        Block.Crystal => 0.45f,
        Block.Lantern or Block.Nuke => 0.8f,
        Block.Ladder or Block.LadderSouth or Block.LadderEast or Block.LadderWest => 0.4f,
        Block.Door or Block.DoorTop => 1.2f,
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
        BlockKind Torch(Block id) =>
            new(id, "Torch", Addresses.Blocks.Torch, Addresses.Blocks.Torch, Addresses.Blocks.Torch, BlockShape.Torch, BlockLayer.Cutout, Solid: false, Opaque: false);
        BlockKind Door(Block id) =>
            new(id, "Door", Addresses.Blocks.DoorTop, Addresses.Blocks.Door, Addresses.Blocks.DoorBottom, BlockShape.Door, BlockLayer.Cutout, Solid: false, Opaque: false);
        BlockKind Ladder(Block id) =>
            new(id, "Ladder", Addresses.Blocks.Ladder, Addresses.Blocks.Ladder, Addresses.Blocks.Ladder, BlockShape.Ladder, BlockLayer.Cutout, Solid: false, Opaque: false);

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
            Torch(Block.Torch),
            Torch(Block.TorchNorth),
            Torch(Block.TorchSouth),
            Torch(Block.TorchEast),
            Torch(Block.TorchWest),
            Cube(Block.Lantern, "Lantern", Addresses.Blocks.Lantern),
            Plant(Block.Crystal, "Crystal", Addresses.Blocks.Crystal),
            Sided(Block.Nuke, "Nuclear Bomb", Addresses.Blocks.NukeTop, Addresses.Blocks.NukeSide, Addresses.Blocks.NukeTop),
            Door(Block.Door),
            Door(Block.DoorTop),
            Ladder(Block.Ladder),
            Ladder(Block.LadderSouth),
            Ladder(Block.LadderEast),
            Ladder(Block.LadderWest),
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
