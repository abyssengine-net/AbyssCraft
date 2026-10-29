using Abyss.Core;

namespace AbyssCraft;

/// <summary>
/// Makes the world's blocks from its seed, a column at a time and in any order: every column comes
/// out the same whenever it is made, so a world saves only what was changed in it.
/// </summary>
/// <remarks>Safe to use from many threads at once: it keeps nothing but its noises.</remarks>
public sealed class Terrain
{
    /// <summary>Where oceans and lakes fill to: water stands in every block up to here.</summary>
    public const int SeaLevel = 64;

    private readonly int _seed;
    private readonly Noise _continents;
    private readonly Noise _hills;
    private readonly Noise _peaks;
    private readonly Noise _shores;

    /// <summary>The terrain of the world made from <paramref name="seed"/>.</summary>
    public Terrain(int seed)
    {
        _seed = seed;
        _continents = new Noise(seed) { Frequency = 1f / 640, Fractal = NoiseFractal.Fbm, Octaves = 4 };
        _hills = new Noise(seed + 101) { Frequency = 1f / 128, Fractal = NoiseFractal.Fbm, Octaves = 4 };
        _peaks = new Noise(seed + 202) { Frequency = 1f / 320, Fractal = NoiseFractal.Ridged, Octaves = 5 };
        _shores = new Noise(seed + 303) { Frequency = 1f / 48, Fractal = NoiseFractal.Fbm, Octaves = 2 };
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

    /// <summary>Fills a column with its blocks.</summary>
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
    }

    private void FillAt(Column column, int x, int z, int worldX, int worldZ)
    {
        int ground = HeightAt(worldX, worldZ);
        bool shore = ground <= SeaLevel + 1 + (int)(_shores.Sample(worldX, worldZ) * 2f);
        bool underwater = ground < SeaLevel;
        int soil = 3 + (int)(GameRandom.Hash01(_seed, worldX, 0, worldZ) * 2f);

        (Block top, Block below) = (ground, shore, underwater) switch
        {
            (_, _, true) when ground < SeaLevel - 6 => (Block.Gravel, Block.Gravel),
            (_, _, true) => (Block.Sand, Block.Sand),
            (_, true, _) => (Block.Sand, Block.Sand),
            ( > 150, _, _) => (Block.SnowGrass, Block.Dirt),
            ( > 128, _, _) => (Block.Stone, Block.Stone),
            _ => (Block.Grass, Block.Dirt),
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
    }

    private static float SmoothStep(float from, float to, float value)
    {
        float t = Math.Clamp((value - from) / (to - from), 0f, 1f);
        return t * t * (3f - (2f * t));
    }
}
