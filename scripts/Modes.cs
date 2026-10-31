namespace AbyssCraft;

/// <summary>How a world is played: chosen as it is made, kept with it, switched with X.</summary>
public enum Mode
{
    /// <summary>Blocks dug for and used up, items dropping, no flying, and the player hurt by falls, water and blasts.</summary>
    Survival,

    /// <summary>Every block to take, any broken at once, nothing used up or dropped, flying, and nothing hurts.</summary>
    Creative,
}

/// <summary>
/// The mode the world played is in (<see cref="Mode"/>). In Creative the player flies with Jump pressed
/// twice, breaks any block at once, bedrock too, places and fires without using anything up, and
/// nothing drops; E opens every block to take (<see cref="Items"/>), and nothing hurts. In Survival a
/// block takes as long to dig as it is hard, what is placed comes out of the hotbar, what is broken
/// drops, and the player has <see cref="Health"/>.
/// </summary>
public static class Modes
{
    /// <summary>The mode now.</summary>
    public static Mode Current { get; private set; }

    /// <summary>Whether the world is played in Creative.</summary>
    public static bool Creative => Current == Mode.Creative;

    /// <summary>
    /// Every block and item Creative's screen offers, in the order it shows them: what is built with,
    /// a door and a ladder, then what grows, the ores and crystals, the lights, bedrock, and what goes off.
    /// </summary>
    public static IReadOnlyList<Block> Items { get; } =
    [
        Block.Stone, Block.Cobblestone, Block.Bricks, Block.Planks, Block.Log, Block.Glass, Block.Sandstone, Block.Sand, Block.Gravel,
        Block.Door, Block.Ladder, Block.Dirt, Block.Grass, Block.SnowGrass, Block.Snow, Block.Ice, Block.Leaves, Block.Cactus,
        Block.TallGrass, Block.FlowerRed, Block.FlowerYellow, Block.CoalOre, Block.IronOre, Block.GoldOre, Block.Crystal, Block.Torch, Block.Lantern,
        Block.Bedrock, Block.Rocket, Block.Nuke,
    ];

    /// <summary>The mode a world starts in: its own, as it is begun.</summary>
    public static void Begin(Mode mode) => Current = mode;

    /// <summary>The other mode, as X asks: a player flying out of Creative falls (<see cref="Players"/>).</summary>
    public static void Switch() => Current = Creative ? Mode.Survival : Mode.Creative;

    /// <summary>What a mode is called.</summary>
    public static string Name(Mode mode) => mode == Mode.Creative ? "Creative" : "Survival";
}
