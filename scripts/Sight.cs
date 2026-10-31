using System.Numerics;

namespace AbyssCraft;

/// <summary>
/// Which of a section's six faces lead to which others through blocks that are not opaque: a section
/// of solid rock leads nowhere, one of air everywhere, and one a cave runs through from the faces it
/// comes in by to those it goes out by. Faces are numbered -X, +X, -Y, +Y, -Z, +Z.
/// </summary>
public static class Openings
{
    /// <summary>Every face leading to every other.</summary>
    public const ulong All = (1UL << 36) - 1;

    private const int Cells = Column.Size * Column.SectionHeight * Column.Size;

    // A step each way from a cell, (y * 16 + z) * 16 + x within the section.
    private static readonly int[] Steps = [-1, 1, -256, 256, -16, 16];

    /// <summary>Whether a way through leads from face <paramref name="from"/> to face <paramref name="to"/>.</summary>
    public static bool Join(ulong openings, int from, int to) => (openings & (1UL << ((from * 6) + to))) != 0;

    /// <summary>The openings of section <paramref name="section"/> of <paramref name="column"/>: each body of open blocks in it filled, joining the faces it touches.</summary>
    public static ulong Of(Column column, int section)
    {
        if (column.Filled[section] == 0)
        {
            return All;
        }

        int bottom = section * Column.SectionHeight;
        Span<bool> seen = stackalloc bool[Cells];
        Span<short> waiting = stackalloc short[Cells];
        ulong openings = 0;
        for (int start = 0; start < Cells; start++)
        {
            if (seen[start] || Closed(column, start, bottom))
            {
                continue;
            }

            int faces = 0, count = 0;
            seen[start] = true;
            waiting[count++] = (short)start;
            while (count > 0)
            {
                int at = waiting[--count];
                int x = at & 15, z = (at >> 4) & 15, y = at >> 8;
                faces |= (x == 0 ? 1 : x == 15 ? 2 : 0) | (y == 0 ? 4 : y == 15 ? 8 : 0) | (z == 0 ? 16 : z == 15 ? 32 : 0);
                for (int way = 0; way < 6; way++)
                {
                    bool inside = way switch { 0 => x > 0, 1 => x < 15, 2 => y > 0, 3 => y < 15, 4 => z > 0, _ => z < 15 };
                    int next = at + Steps[way];
                    if (inside && !seen[next] && !Closed(column, next, bottom))
                    {
                        seen[next] = true;
                        waiting[count++] = (short)next;
                    }
                }
            }

            for (int from = 0; from < 6; from++)
            {
                for (int to = 0; to < 6 && (faces & (1 << from)) != 0; to++)
                {
                    if ((faces & (1 << to)) != 0)
                    {
                        openings |= 1UL << ((from * 6) + to);
                    }
                }
            }

            if (openings == All)
            {
                return All;
            }
        }

        return openings;
    }

    private static bool Closed(Column column, int cell, int bottom) =>
        Blocks.Of(column[cell & 15, bottom + (cell >> 8), (cell >> 4) & 15]).Opaque;
}

/// <summary>
/// The sections the eye can see into, the genre's cave culling: a search out from the eye's section
/// through the faces each section's open blocks join, never turning back the way it came along any
/// axis, as no line of sight does. Caves sealed in the rock are not drawn from above the ground, nor
/// the ground from deep in a cave; nor do they cast shadows, which none of them could be seen in.
/// </summary>
/// <remarks>
/// <b>A section is searched on from each face it is come into by</b>, once a face. One holding open
/// blocks apart — a crater a rocket left and a cave beside it — leads from each face only where that
/// face's open blocks go; searched on only from the face it was first come into by, it hid whatever
/// lay beyond its other open blocks, and a crater's wall was a hole to the sky.
/// </remarks>
public sealed class Sight
{
    private const byte Reached = 0x80;

    private static readonly (int X, int Y, int Z)[] Steps = [(-1, 0, 0), (1, 0, 0), (0, -1, 0), (0, 1, 0), (0, 0, -1), (0, 0, 1)];

    // Each column of the square searched, its sections' openings; null where none are known, which
    // is open.
    private ulong[]?[] _columns = [];

    // Each section of the square: the faces it was come into by, a bit a face, and Reached.
    private byte[] _entered = [];

    // Each section's face come into by: the ways the search went to reach it there, a bit a direction.
    private byte[] _ways = [];

    // What is still to be searched on from: a section and the face it was come into by, six a section.
    private int[] _waiting = [];
    private int _radius = -1;
    private int _side;
    private (int X, int Z) _center;
    private bool _everything;

    /// <summary>
    /// Searches the square of columns <paramref name="radius"/> out from <paramref name="center"/>
    /// from the section <paramref name="eye"/> is in; <paramref name="openingsOf"/> gives a column's
    /// sections' openings, or null where it has none yet.
    /// </summary>
    public void Look(Vector3 eye, (int X, int Z) center, int radius, Func<int, int, ulong[]?> openingsOf)
    {
        if (radius != _radius)
        {
            _radius = radius;
            _side = (2 * radius) + 1;
            _columns = new ulong[]?[_side * _side];
            _entered = new byte[_side * _side * Column.Sections];
            _ways = new byte[_entered.Length * 6];
            _waiting = new int[_ways.Length];
        }

        _center = center;
        for (int gz = 0; gz < _side; gz++)
        {
            for (int gx = 0; gx < _side; gx++)
            {
                _columns[(gz * _side) + gx] = openingsOf(center.X + gx - radius, center.Z + gz - radius);
            }
        }

        Array.Clear(_entered);
        int eyeX = FloorDiv(eye.X) - center.X + radius, eyeZ = FloorDiv(eye.Z) - center.Z + radius;
        int eyeY = (int)MathF.Floor(eye.Y / Column.SectionHeight);
        _everything = eyeY < 0 || (uint)eyeX >= (uint)_side || (uint)eyeZ >= (uint)_side;
        if (_everything)
        {
            return;
        }

        int count = 0;
        if (eyeY >= Column.Sections)
        {
            // Above the world: in through the top of every column.
            for (int column = 0; column < _side * _side; column++)
            {
                Reach(((column + 1) * Column.Sections) - 1, ways: 1 << 2, from: 3);
            }
        }
        else
        {
            int start = Cell(eyeX, eyeY, eyeZ);
            _entered[start] = Reached;
            for (int way = 0; way < 6; way++)
            {
                if (Next(start, way) is int next and >= 0)
                {
                    Reach(next, ways: 1 << way, from: way ^ 1);
                }
            }
        }

        for (int head = 0; head < count; head++)
        {
            (int at, int from) = (_waiting[head] / 6, _waiting[head] % 6);
            ulong openings = _columns[at / Column.Sections]?[at % Column.Sections] ?? Openings.All;
            int ways = _ways[_waiting[head]];
            for (int way = 0; way < 6; way++)
            {
                if ((ways & (1 << (way ^ 1))) == 0 && Openings.Join(openings, from, way) && Next(at, way) is int next and >= 0)
                {
                    Reach(next, ways | (1 << way), way ^ 1);
                }
            }
        }

        // Into a section by a face, searched on from there unless it was come into by that face before.
        void Reach(int cell, int ways, int from)
        {
            if ((_entered[cell] & (1 << from)) != 0)
            {
                return;
            }

            _entered[cell] |= (byte)((1 << from) | Reached);
            _ways[(cell * 6) + from] = (byte)ways;
            _waiting[count++] = (cell * 6) + from;
        }
    }

    /// <summary>Whether the last search reached section <paramref name="section"/> of column (<paramref name="x"/>, <paramref name="z"/>); everything is seen outside its square.</summary>
    public bool Sees(int x, int z, int section)
    {
        int gx = x - _center.X + _radius, gz = z - _center.Z + _radius;
        return _everything || (uint)gx >= (uint)_side || (uint)gz >= (uint)_side || _entered[Cell(gx, section, gz)] != 0;
    }

    private int Cell(int gx, int section, int gz) => (((gz * _side) + gx) * Column.Sections) + section;

    // The section a step one way from a cell, or -1 off the square or out of the world.
    private int Next(int cell, int way)
    {
        int section = (cell % Column.Sections) + Steps[way].Y;
        int column = cell / Column.Sections;
        int gx = (column % _side) + Steps[way].X, gz = (column / _side) + Steps[way].Z;
        return (uint)section < Column.Sections && (uint)gx < (uint)_side && (uint)gz < (uint)_side ? Cell(gx, section, gz) : -1;
    }

    private static int FloorDiv(float value) => (int)MathF.Floor(value / Column.Size);
}
