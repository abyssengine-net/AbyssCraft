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
    private readonly short[] _sky = new short[Size * Size];

    // Where each section's blocks that give light are, found when first asked for and again once one
    // of them is put or taken away; null until then.
    private readonly int[]?[] _lamps = new int[]?[Sections];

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

    /// <summary>How many blocks of each section give light (<see cref="Blocks.Shines"/>): only those with some are looked through for lamps.</summary>
    public int[] Shining { get; } = new int[Sections];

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
            Shining[section] += (Blocks.Shines(was) ? -1 : 0) + (Blocks.Shines(value) ? 1 : 0);
            if (Blocks.Shines(was) || Blocks.Shines(value))
            {
                _lamps[section] = null;
            }
        }
    }

    /// <summary>
    /// Where the blocks of a section that give light are (<see cref="Blocks.Shines"/>), each as
    /// <c>(y * Size + z) * Size + x</c> in the column, y from its bottom; empty for a section with
    /// none. Found once and kept until a lamp of it is put or taken away, so lighting a section looks
    /// at its lamps rather than at every block; what it gives is never changed after, so a worker may
    /// read it as the column changes.
    /// </summary>
    public int[] LampsIn(int section)
    {
        if (Shining[section] == 0)
        {
            return [];
        }

        if (_lamps[section] is { } found)
        {
            return found;
        }

        var lamps = new List<int>(Shining[section]);
        int first = section * SectionHeight * Size * Size;
        for (int at = first; at < first + (SectionHeight * Size * Size); at++)
        {
            if (Blocks.Shines(_blocks[at]))
            {
                lamps.Add(at);
            }
        }

        return _lamps[section] = [.. lamps];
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

    /// <summary>
    /// How high the sky reaches down at (x, z): the highest block there that hides it, an opaque
    /// one, or -1 for none. What is under it is in shade the deeper it is; leaves, water and glass
    /// let the sky through.
    /// </summary>
    public int SkyAt(int x, int z) => _sky[(z * Size) + x];

    /// <summary>
    /// The lowest and highest sections the sky reaches down into anywhere in the column: those
    /// holding its roof, the opaque blocks that shade everything under them.
    /// </summary>
    public (int Low, int High) Roof { get; private set; }

    /// <summary>Finds where the sky reaches down to everywhere in the column: once it is made or read.</summary>
    public void FindSky()
    {
        for (int z = 0; z < Size; z++)
        {
            for (int x = 0; x < Size; x++)
            {
                _sky[(z * Size) + x] = (short)Shelter(x, Height - 1, z);
            }
        }

        FindRoof();
    }

    /// <summary>
    /// Where the sky reaches down to at (x, z) after the block at (x, y, z) changed: higher for a
    /// block that hides it put above where it reached, lower for the one that hid it taken away. The
    /// heights before and after.
    /// </summary>
    public (int Was, int Now) SkyChanged(int x, int y, int z)
    {
        int was = _sky[(z * Size) + x];
        int now = Blocks.Of(this[x, y, z]).Opaque ? Math.Max(was, y) : y == was ? Shelter(x, y - 1, z) : was;
        _sky[(z * Size) + x] = (short)now;
        if (now != was)
        {
            FindRoof();
        }

        return (was, now);
    }

    private void FindRoof()
    {
        int low = Height, high = 0;
        foreach (short sky in _sky)
        {
            (low, high) = (Math.Min(low, Math.Max(sky, (short)0)), Math.Max(high, sky));
        }

        Roof = (low / SectionHeight, high / SectionHeight);
    }

    // The highest opaque block at (x, z) from `from` down; -1 for none.
    private int Shelter(int x, int from, int z)
    {
        for (int y = from; y >= 0; y--)
        {
            if (Blocks.Of(_blocks[Index(x, y, z)]).Opaque)
            {
                return y;
            }
        }

        return -1;
    }

    /// <summary>Its blocks as bytes, two a block, as they are kept: what a save writes.</summary>
    public ReadOnlySpan<byte> Bytes => System.Runtime.InteropServices.MemoryMarshal.AsBytes(_blocks.AsSpan());

    /// <summary>Takes its blocks from <paramref name="bytes"/>, as <see cref="Bytes"/> gave them, each section's counted again.</summary>
    /// <exception cref="InvalidDataException">The bytes are not a column's.</exception>
    public void Read(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != _blocks.Length * sizeof(Block))
        {
            throw new InvalidDataException($"a column is {_blocks.Length * sizeof(Block)} bytes, not {bytes.Length}");
        }

        bytes.CopyTo(System.Runtime.InteropServices.MemoryMarshal.AsBytes(_blocks.AsSpan()));
        Array.Clear(Filled);
        Array.Clear(Shining);
        Array.Clear(_lamps);
        for (int at = 0; at < _blocks.Length; at++)
        {
            if (_blocks[at] != Block.Air)
            {
                Filled[at / (Size * Size * SectionHeight)]++;
            }

            if (Blocks.Shines(_blocks[at]))
            {
                Shining[at / (Size * Size * SectionHeight)]++;
            }
        }
    }

    private static int Index(int x, int y, int z) => (((y * Size) + z) * Size) + x;
}
