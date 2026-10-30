using Abyss.Core;

namespace AbyssCraft;

/// <summary>What a stretch of land is like: which blocks cover it, and what grows there.</summary>
public enum Biome : byte
{
    /// <summary>Under the sea: sand, and gravel deeper.</summary>
    Ocean,

    /// <summary>Sand at the water's edge.</summary>
    Beach,

    /// <summary>Grass, tall grass and flowers, a tree here and there.</summary>
    Plains,

    /// <summary>Grass under oaks close together.</summary>
    Forest,

    /// <summary>Sand over sandstone, and cactus: hot and dry.</summary>
    Desert,

    /// <summary>Snowy grass under spruces, the sea frozen over: cold.</summary>
    Taiga,

    /// <summary>Bare stone high up, snow on the peaks.</summary>
    Mountains,
}

/// <summary>
/// Makes the world's blocks from its seed, a column at a time and in any order: every column comes
/// out the same whenever it is made, so a world saves only what was changed in it. Its land is cut
/// into biomes by how warm and how wet it is, and covered as each says; caves wind under it, kept
/// from the water, and ore lies in veins in its stone; trees grow on a grid of places the seed
/// jitters, the same for every column, so a tree whose leaves reach into the column beside it is the
/// same tree there.
/// </summary>
/// <remarks>Safe to use from many threads at once: it keeps nothing but its noises.</remarks>
public sealed class Terrain
{
    /// <summary>Where oceans and lakes fill to: water stands in every block up to here.</summary>
    public const int SeaLevel = 64;

    // Above this the land is mountains, bare stone, and above the snow line snow, whatever the biome.
    private const int Rock = 128;
    private const int SnowLine = 150;

    // The most a tree reaches from its trunk, which a column's trees are looked for this far beyond it.
    private const int Reach = 2;

    // Tree places are one a cell of this many blocks each way, jittered within it.
    private const int TreeCell = 5;
    private const int CactusCell = 7;

    private readonly int _seed;
    private readonly Noise _continents;
    private readonly Noise _hills;
    private readonly Noise _peaks;
    private readonly Noise _shores;
    private readonly Noise _warmth;
    private readonly Noise _wetness;
    private readonly Noise _tunnelsA;
    private readonly Noise _tunnelsB;
    private readonly Noise _caverns;
    private readonly Noise _entrances;

    /// <summary>The terrain of the world made from <paramref name="seed"/>.</summary>
    public Terrain(int seed)
    {
        _seed = seed;
        _continents = new Noise(seed) { Frequency = 1f / 640, Fractal = NoiseFractal.Fbm, Octaves = 4 };
        _hills = new Noise(seed + 101) { Frequency = 1f / 128, Fractal = NoiseFractal.Fbm, Octaves = 4 };
        _peaks = new Noise(seed + 202) { Frequency = 1f / 320, Fractal = NoiseFractal.Ridged, Octaves = 5 };
        _shores = new Noise(seed + 303) { Frequency = 1f / 48, Fractal = NoiseFractal.Fbm, Octaves = 2 };
        _warmth = new Noise(seed + 404) { Frequency = 1f / 900, Fractal = NoiseFractal.Fbm, Octaves = 3 };
        _wetness = new Noise(seed + 505) { Frequency = 1f / 700, Fractal = NoiseFractal.Fbm, Octaves = 3 };
        _tunnelsA = new Noise(seed + 606) { Frequency = 1f / 64 };
        _tunnelsB = new Noise(seed + 707) { Frequency = 1f / 64 };
        _caverns = new Noise(seed + 808) { Frequency = 1f / 64, Fractal = NoiseFractal.Fbm, Octaves = 2 };
        _entrances = new Noise(seed + 909) { Frequency = 1f / 96 };
    }

    /// <summary>The seed it was made from.</summary>
    public int Seed => _seed;

    /// <summary>How high the ground is at a world column: the last block of it.</summary>
    public int HeightAt(int x, int z)
    {
        float continent = _continents.Sample(x, z);
        float hills = _hills.Sample(x, z);
        // Mountains rise only where the land is already high, and rise most on the peaks' crests.
        float uplands = SmoothStep(0.1f, 0.55f, continent);
        float peaks = (_peaks.Sample(x, z) + 1f) * 0.5f;
        float height = SeaLevel + 2 + (continent * 22f) + (hills * (5f + (uplands * 7f))) + (uplands * peaks * peaks * 70f);
        return Math.Clamp((int)height, 6, Column.Height - 20);
    }

    /// <summary>The biome at a world column: by how high it is, then how warm and how wet.</summary>
    public Biome BiomeAt(int x, int z) => BiomeAt(x, z, HeightAt(x, z));

    /// <summary>Fills a column with its blocks, then its plants and its trees.</summary>
    public void Fill(Column column)
    {
        for (int z = 0; z < Column.Size; z++)
        {
            for (int x = 0; x < Column.Size; x++)
            {
                int worldX = (column.X * Column.Size) + x;
                int worldZ = (column.Z * Column.Size) + z;
                FillAt(column, x, z, worldX, worldZ);
            }
        }

        Ores(column);
        Crystals(column);
        Trees(column);
        Cacti(column);
    }

    /// <summary>
    /// Whether a cave is cut through (x, y, z): a tunnel where two noises are both near nothing, their
    /// zero surfaces crossing along winding lines a little flattened toward level, or deep down a
    /// cavern where a third is high. Only what <see cref="CaveCeiling"/> allows is cut, and a tunnel's
    /// roof a block higher than this says (see <see cref="Fill"/>).
    /// </summary>
    /// <remarks>
    /// A tunnel is as wide as its threshold over how steeply the noises cross zero, which varies along
    /// it, so it pinches: measured over 36,000 cave floors, the threshold 0.1 at a wavelength of 48 and
    /// the height squeezed by 2 left a third of them a crawl a block high or a slit a block wide. At
    /// 0.08, 64 and 1.25 there are fewer tunnels, each wider and taller, as much rock cut; with the roof
    /// raised a block, one floor in twenty is a crawl or a slit, at the tunnels' edges.
    /// </remarks>
    public bool Cave(int x, int y, int z)
    {
        const float Tunnel = 0.08f, Squeeze = 1.25f;
        if (MathF.Abs(_tunnelsA.Sample(x, y * Squeeze, z)) < Tunnel && MathF.Abs(_tunnelsB.Sample(x, y * Squeeze, z)) < Tunnel)
        {
            return true;
        }

        return y < 44 && _caverns.Sample(x, y * 1.5f, z) > 0.5f;
    }

    /// <summary>
    /// The highest a cave is cut at a world column: four blocks under the ground, or the ground itself
    /// where an entrance may break through; and with water within four blocks, ten blocks under the
    /// lowest ground there, the water's bed, so no cave opens into water.
    /// </summary>
    public int CaveCeiling(int x, int z, int ground)
    {
        int low = ground;
        foreach ((int X, int Z) near in Near)
        {
            low = Math.Min(low, HeightAt(x + near.X, z + near.Z));
        }

        if (low < SeaLevel)
        {
            return low - 10;
        }

        return _entrances.Sample(x, z) > 0.4f ? ground : ground - 4;
    }

    // Where water is looked for round a column that caves are cut in.
    private static readonly (int X, int Z)[] Near = [(4, 0), (-4, 0), (0, 4), (0, -4), (3, 3), (3, -3), (-3, 3), (-3, -3)];

    private Biome BiomeAt(int x, int z, int ground)
    {
        if (ground < SeaLevel)
        {
            return Biome.Ocean;
        }

        if (ground > Rock)
        {
            return Biome.Mountains;
        }

        if (ground <= SeaLevel + 1 + (int)(_shores.Sample(x, z) * 2f))
        {
            return Biome.Beach;
        }

        // Higher is colder.
        float warm = _warmth.Sample(x, z) - ((ground - SeaLevel) / 160f);
        float wet = _wetness.Sample(x, z);
        return warm > 0.3f && wet < 0.05f ? Biome.Desert
            : warm < -0.3f ? Biome.Taiga
            : wet > 0.12f ? Biome.Forest
            : Biome.Plains;
    }

    private void FillAt(Column column, int x, int z, int worldX, int worldZ)
    {
        int ground = HeightAt(worldX, worldZ);
        Biome biome = BiomeAt(worldX, worldZ, ground);
        int soil = 3 + (int)(GameRandom.Hash01(_seed, worldX, 0, worldZ) * 2f);

        (Block top, Block below, Block deep) = biome switch
        {
            Biome.Ocean when ground < SeaLevel - 6 => (Block.Gravel, Block.Gravel, Block.Stone),
            Biome.Ocean or Biome.Beach => (Block.Sand, Block.Sand, Block.Stone),
            Biome.Desert => (Block.Sand, Block.Sand, Block.Sandstone),
            Biome.Mountains when ground > SnowLine => (Block.SnowGrass, Block.Dirt, Block.Stone),
            Biome.Mountains => (Block.Stone, Block.Stone, Block.Stone),
            Biome.Taiga => (Block.SnowGrass, Block.Dirt, Block.Stone),
            _ => (Block.Grass, Block.Dirt, Block.Stone),
        };

        for (int y = 0; y <= ground; y++)
        {
            Block block;
            if (y == 0 || (y < 4 && GameRandom.Hash01(_seed + 7, worldX, y, worldZ) < 0.5f))
            {
                block = Block.Bedrock;
            }
            else if (y == ground)
            {
                block = top;
            }
            else if (y > ground - soil)
            {
                block = below;
            }
            else if (y > ground - (2 * soil) && deep == Block.Sandstone)
            {
                block = Block.Sandstone;
            }
            else
            {
                block = Block.Stone;
            }

            column[x, y, z] = block;
        }

        for (int y = ground + 1; y < SeaLevel; y++)
        {
            column[x, y, z] = Block.Water;
        }

        // Caves, under the crust, or through it where an entrance is; every roof a block above where
        // the noise puts it, so a tunnel is never a crawl.
        bool opened = false, cutBelow = false;
        int ceiling = CaveCeiling(worldX, worldZ, ground);
        for (int y = 6; y <= ceiling; y++)
        {
            bool cave = Cave(worldX, y, worldZ);
            if (cave || cutBelow)
            {
                column[x, y, z] = Block.Air;
                opened |= y == ground;
            }

            cutBelow = cave;
        }

        // A cold sea freezes over at its surface.
        if (ground < SeaLevel - 1 && _warmth.Sample(worldX, worldZ) < -0.35f)
        {
            column[x, SeaLevel - 1, z] = Block.Ice;
        }

        // Grass and flowers on grass, under the open sky, but over a cave's mouth.
        if (top == Block.Grass && !opened && ground + 1 < Column.Height)
        {
            float growth = GameRandom.Hash01(_seed + 11, worldX, ground, worldZ);
            float grass = biome == Biome.Plains ? 0.16f : 0.07f;
            float flowers = biome == Biome.Plains ? 0.025f : 0.008f;
            column[x, ground + 1, z] = growth < flowers ? (growth < flowers * 0.5f ? Block.FlowerRed : Block.FlowerYellow)
                : growth < flowers + grass ? Block.TallGrass
                : Block.Air;
        }
    }

    // Every tree whose trunk or leaves reach this column: oaks in forests and here and there on the
    // plains, spruces in the taiga; each where its cell puts it, on grass or snow, its blocks put
    // only where this column is. Logs take the place of leaves and leaves of plants and air, so trees
    // that meet come out the same whichever column is made first.
    private void Trees(Column column)
    {
        int fromX = (column.X * Column.Size) - Reach, toX = (column.X * Column.Size) + Column.Size - 1 + Reach;
        int fromZ = (column.Z * Column.Size) - Reach, toZ = (column.Z * Column.Size) + Column.Size - 1 + Reach;
        for (int cellZ = FloorDiv(fromZ, TreeCell); cellZ <= FloorDiv(toZ, TreeCell); cellZ++)
        {
            for (int cellX = FloorDiv(fromX, TreeCell); cellX <= FloorDiv(toX, TreeCell); cellX++)
            {
                uint hash = GameRandom.Hash(_seed + 21, cellX, cellZ);
                int x = (cellX * TreeCell) + (int)(hash % TreeCell);
                int z = (cellZ * TreeCell) + (int)((hash / TreeCell) % TreeCell);
                if (x < fromX || x > toX || z < fromZ || z > toZ)
                {
                    continue;
                }

                int ground = HeightAt(x, z);
                Biome biome = BiomeAt(x, z, ground);
                float chance = biome switch
                {
                    Biome.Forest => 0.8f,
                    Biome.Taiga => 0.5f,
                    Biome.Plains => 0.05f,
                    _ => 0f,
                };
                float roll = GameRandom.Hash01(_seed + 22, x, 0, z);
                if (roll >= chance || ground + 12 >= Column.Height || Opened(x, z, ground))
                {
                    continue;
                }

                int tall = 4 + (int)(GameRandom.Hash01(_seed + 23, x, 0, z) * 3f);
                if (biome == Biome.Taiga)
                {
                    Spruce(column, x, ground + 1, z, tall + 2);
                }
                else
                {
                    Oak(column, x, ground + 1, z, tall);
                }
            }
        }
    }

    // An oak: a trunk `tall` blocks high, two wide layers of leaves round its top, two narrow ones
    // over them, their corners left out here and there as the seed says.
    private void Oak(Column column, int x, int y, int z, int tall)
    {
        int top = y + tall - 1;
        for (int layer = top - 2; layer <= top + 1; layer++)
        {
            int radius = layer <= top - 1 ? 2 : 1;
            for (int dz = -radius; dz <= radius; dz++)
            {
                for (int dx = -radius; dx <= radius; dx++)
                {
                    bool corner = Math.Abs(dx) == radius && Math.Abs(dz) == radius;
                    if (corner && (layer == top + 1 || GameRandom.Hash01(_seed + 24, x + dx, layer, z + dz) < 0.5f))
                    {
                        continue;
                    }

                    Put(column, x + dx, layer, z + dz, Block.Leaves);
                }
            }
        }

        for (int trunk = y; trunk <= top; trunk++)
        {
            Put(column, x, trunk, z, Block.Log);
        }
    }

    // A spruce: a trunk `tall` blocks high in leaves that come to a point and below it widen and
    // narrow by turns, the wide layers' corners left out.
    private static void Spruce(Column column, int x, int y, int z, int tall)
    {
        int top = y + tall - 1;
        Put(column, x, top + 1, z, Block.Leaves);
        for (int layer = y + 2; layer <= top; layer++)
        {
            int fromTop = top - layer;
            int radius = fromTop >= 2 && fromTop % 2 == 0 ? 2 : 1;
            for (int dz = -radius; dz <= radius; dz++)
            {
                for (int dx = -radius; dx <= radius; dx++)
                {
                    if (Math.Abs(dx) == radius && Math.Abs(dz) == radius && (radius > 1 || fromTop == 0))
                    {
                        continue;
                    }

                    Put(column, x + dx, layer, z + dz, Block.Leaves);
                }
            }
        }

        for (int trunk = y; trunk <= top; trunk++)
        {
            Put(column, x, trunk, z, Block.Log);
        }
    }

    // Cactus in the desert, one to three blocks tall, on sand with nothing beside it.
    private void Cacti(Column column)
    {
        int fromX = column.X * Column.Size, fromZ = column.Z * Column.Size;
        for (int cellZ = FloorDiv(fromZ, CactusCell); cellZ <= FloorDiv(fromZ + Column.Size - 1, CactusCell); cellZ++)
        {
            for (int cellX = FloorDiv(fromX, CactusCell); cellX <= FloorDiv(fromX + Column.Size - 1, CactusCell); cellX++)
            {
                uint hash = GameRandom.Hash(_seed + 31, cellX, cellZ);
                int x = (cellX * CactusCell) + 1 + (int)(hash % (CactusCell - 2));
                int z = (cellZ * CactusCell) + 1 + (int)((hash / CactusCell) % (CactusCell - 2));
                if (x < fromX || x >= fromX + Column.Size || z < fromZ || z >= fromZ + Column.Size || GameRandom.Hash01(_seed + 32, x, 0, z) >= 0.35f)
                {
                    continue;
                }

                int ground = HeightAt(x, z);
                if (BiomeAt(x, z, ground) != Biome.Desert || ground + 4 >= Column.Height || Opened(x, z, ground))
                {
                    continue;
                }

                int tall = 1 + (int)(GameRandom.Hash01(_seed + 33, x, 0, z) * 3f);
                for (int y = ground + 1; y <= ground + tall; y++)
                {
                    column[x - fromX, y, z - fromZ] = Block.Cactus;
                }
            }
        }
    }

    // Whether a cave's mouth is cut under the ground at a world column, where nothing can stand.
    private bool Opened(int x, int z, int ground) =>
        CaveCeiling(x, z, ground) >= ground - 1 && (Cave(x, ground, z) || Cave(x, ground - 1, z));

    // Crystals on the floors of deep caves, under 40: in pockets, where the seed puts one in a cell
    // of four blocks each way, and there on a third of the floor.
    private void Crystals(Column column)
    {
        const int Deepest = 7, Highest = 40;
        for (int z = 0; z < Column.Size; z++)
        {
            for (int x = 0; x < Column.Size; x++)
            {
                int worldX = (column.X * Column.Size) + x, worldZ = (column.Z * Column.Size) + z;
                for (int y = Deepest; y < Highest; y++)
                {
                    if (column[x, y, z] != Block.Air || column[x, y - 1, z] != Block.Stone)
                    {
                        continue;
                    }

                    bool pocket = GameRandom.Hash01(_seed + 51, worldX >> 2, y >> 2, worldZ >> 2) < 0.07f;
                    if (pocket && GameRandom.Hash01(_seed + 52, worldX, y, worldZ) < 0.35f)
                    {
                        column[x, y, z] = Block.Crystal;
                    }
                }
            }
        }
    }

    // Veins of ore in the stone, which caves cut through after: coal anywhere under 128, iron under
    // 64, gold under 32, each vein a walk of a few blocks from where the seed starts it, kept in the
    // column. The same for a column whenever it is made.
    private void Ores(Column column)
    {
        Vein(column, Block.CoalOre, veins: 20, highest: 128, size: 10, salt: 41);
        Vein(column, Block.IronOre, veins: 12, highest: 64, size: 7, salt: 42);
        Vein(column, Block.GoldOre, veins: 3, highest: 32, size: 6, salt: 43);
    }

    private void Vein(Column column, Block ore, int veins, int highest, int size, int salt)
    {
        var random = new GameRandom(GameRandom.Hash(_seed + salt, column.X, column.Z));
        for (int vein = 0; vein < veins; vein++)
        {
            (int x, int y, int z) = (random.Range(0, Column.Size), random.Range(5, highest), random.Range(0, Column.Size));
            int length = random.Range(size / 2, size + 1);
            for (int step = 0; step < length; step++)
            {
                if (column[x, y, z] == Block.Stone)
                {
                    column[x, y, z] = ore;
                }

                switch (random.Range(0, 3))
                {
                    case 0:
                        x = Math.Clamp(x + (random.Chance(0.5f) ? 1 : -1), 0, Column.Size - 1);
                        break;
                    case 1:
                        y = Math.Clamp(y + (random.Chance(0.5f) ? 1 : -1), 1, Column.Height - 1);
                        break;
                    default:
                        z = Math.Clamp(z + (random.Chance(0.5f) ? 1 : -1), 0, Column.Size - 1);
                        break;
                }
            }
        }
    }

    // A tree's block put where it is, if that is in this column: a log over leaves, a plant or air;
    // leaves over a plant or air; nothing over the ground or another tree's trunk.
    private static void Put(Column column, int x, int y, int z, Block block)
    {
        int localX = x - (column.X * Column.Size), localZ = z - (column.Z * Column.Size);
        if ((uint)localX >= Column.Size || (uint)localZ >= Column.Size || (uint)y >= Column.Height)
        {
            return;
        }

        Block there = column[localX, y, localZ];
        bool yields = there is Block.Air or Block.TallGrass or Block.FlowerRed or Block.FlowerYellow
            || (there == Block.Leaves && block == Block.Log);
        if (yields)
        {
            column[localX, y, localZ] = block;
        }
    }

    private static int FloorDiv(int value, int by) => value >= 0 ? value / by : ((value + 1) / by) - 1;

    private static float SmoothStep(float from, float to, float value)
    {
        float t = Math.Clamp((value - from) / (to - from), 0f, 1f);
        return t * t * (3f - (2f * t));
    }
}
