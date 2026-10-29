namespace AbyssCraft;

/// <summary>
/// A column of the world: 16 by 16 blocks across and 256 high, two bytes a block — 128 KB — cut
/// into 16 sections of 16³, each meshed and collided on its own so an edit rebuilds one section.
/// </summary>
public sealed class Column
{
    /// <summary>Blocks across, each way.</summary>
    public const int Size = 16;

    /// <summary>Blocks high.</summary>
    public const int Height = 256;

    /// <summary>A section's height: a cube of 16.</summary>
    public const int SectionHeight = 16;

    /// <summary>Sections a column is cut into.</summary>
    public const int Sections = Height / SectionHeight;

    private readonly Block[] _blocks = new Block[Size * Height * Size];

    /// <summary>A column of air at column (<paramref name="x"/>, <paramref name="z"/>), each a column's width.</summary>
    public Column(int x, int z)
    {
        X = x;
        Z = z;
    }

    /// <summary>Which column along x: its blocks start at <c>X * 16</c>.</summary>
    public int X { get; }

    /// <summary>Which column along z: its blocks start at <c>Z * 16</c>.</summary>
    public int Z { get; }

    /// <summary>How many blocks of each section are not air: a section with none is not meshed.</summary>
    public int[] Filled { get; } = new int[Sections];

    /// <summary>The block at (x, y, z) inside the column; air above and below it.</summary>
    public Block this[int x, int y, int z]
    {
        get => (uint)y < Height ? _blocks[Index(x, y, z)] : Block.Air;
        set
        {
            int at = Index(x, y, z);
            Block was = _blocks[at];
            _blocks[at] = value;
            int section = y / SectionHeight;
            Filled[section] += (was == Block.Air ? 0 : -1) + (value == Block.Air ? 0 : 1);
        }
    }

    /// <summary>The highest block that is not air at (x, z), or -1 for none.</summary>
    public int Top(int x, int z)
    {
        for (int y = Height - 1; y >= 0; y--)
        {
            if (_blocks[Index(x, y, z)] != Block.Air)
            {
                return y;
            }
        }

        return -1;
    }

    private static int Index(int x, int y, int z) => (((y * Size) + z) * Size) + x;
}
