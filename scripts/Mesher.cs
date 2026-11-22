using System.Numerics;
using Abyss.Core;
using Abyss.Physics3D;

namespace AbyssCraft;

/// <summary>A column and the eight around it: what meshing a column's edge reads across into.</summary>
/// <param name="Columns">Three by three, west to east and then north to south; the middle is the one meshed.</param>
public readonly record struct Neighborhood(Column[] Columns)
{
    /// <summary>The middle column.</summary>
    public Column Middle => Columns[4];

    /// <summary>
    /// The block at (x, y, z) of the middle column's space, x and z from -1 to 16; below the world is
    /// bedrock, so nothing faces down out of it, and above it is air.
    /// </summary>
    public Block At(int x, int y, int z)
    {
        if (y < 0)
        {
            return Block.Bedrock;
        }

        int dx = x < 0 ? -1 : x >= Column.Size ? 1 : 0;
        int dz = z < 0 ? -1 : z >= Column.Size ? 1 : 0;
        return Columns[((dz + 1) * 3) + dx + 1][x - (dx * Column.Size), y, z - (dz * Column.Size)];
    }

    /// <summary>Where the sky reaches down to at (x, z) of the middle column's space, across all nine columns; see <see cref="Column.SkyAt"/>.</summary>
    public int SkyAt(int x, int z)
    {
        int dx = x < 0 ? -1 : x >= Column.Size ? 1 : 0;
        int dz = z < 0 ? -1 : z >= Column.Size ? 1 : 0;
        return Columns[((dz + 1) * 3) + dx + 1].SkyAt(x - (dx * Column.Size), z - (dz * Column.Size));
    }
}

/// <summary>
/// How much of the sky's light reaches each cell of a section and one block round it, from a tenth to
/// all of it, worked out as a face asks and kept. Under where the sky reaches down to, light fades a
/// sixth a block deeper; and a cell takes the light of an open cell up to two blocks beside it, a
/// sixth less a block, through air only: so a cave is dark, its mouth dim, and the ground under a
/// floating block in soft shade rather than black. The genre's skylight, without its flood fill.
/// </summary>
/// <remarks>
/// And the lamps' light, fire's and the crystals' apart (<see cref="Blocks.LightOf"/>): flooded out
/// from every lamp near enough to reach the section, a level less a block through whatever is not
/// opaque, once, as the first face asks; a section with no lamp within reach floods nothing.
/// </remarks>
public sealed class SectionLight
{
    /// <summary>The least light anything has: deep in a cave, under no sky.</summary>
    public const float Darkest = 0.18f;

    // How much light is lost a block, down from the sky or sideways from an open cell.
    private const float Step = 1f / 6f;

    private const int Side = Column.Size + 2;

    // How far round the cells a face reads lamps are looked for: as far as the brightest one's light
    // goes. The flood covers the section, a block round it, and that.
    private const int Margin = Blocks.Brightest - 1;
    private const int Low = -1 - Margin;
    private const int High = Column.Size + Margin;
    private const int Box = High - Low + 1;

    private static readonly (int X, int Y, int Z)[] Steps = [(1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1)];

    private static readonly (int X, int Z)[] Ways = [(1, 0), (-1, 0), (0, 1), (0, -1)];

    private readonly float[] _light = new float[Side * Side * Side];
    private readonly List<(int X, int Y, int Z, int Level)> _fireLamps = [];
    private readonly List<(int X, int Y, int Z, int Level)> _coldLamps = [];
    private readonly Queue<(int X, int Y, int Z)> _queue = new();
    private Neighborhood _around;
    private int _bottom;
    private byte[]? _fireRoom;
    private byte[]? _coldRoom;
    private byte[]? _fire;
    private byte[]? _cold;
    private bool _flooded;

    /// <summary>The light of the section of <paramref name="around"/>'s middle column whose lowest block is at <paramref name="bottom"/>.</summary>
    public SectionLight(Neighborhood around, int bottom) => Reset(around, bottom);

    /// <summary>
    /// Takes the light of another section, keeping the room the last one's took: what meshing one
    /// section after another on a thread does, so it makes no garbage.
    /// </summary>
    public void Reset(Neighborhood around, int bottom)
    {
        _around = around;
        _bottom = bottom;
        _light.AsSpan().Fill(-1f);
        _fire = null;
        _cold = null;
        _flooded = false;
    }

    /// <summary>The light at (x, y, z) of the middle column's space, x and z from -1 to 16 and y from a block below the section to a block above it.</summary>
    public float At(int x, int y, int z)
    {
        int at = ((((y - _bottom + 1) * Side) + z + 1) * Side) + x + 1;
        if (_light[at] < 0f)
        {
            _light[at] = Find(x, y, z);
        }

        return _light[at];
    }

    /// <summary>How much fire's light reaches (x, y, z), as <see cref="At"/> takes it, from 0 to 1: a torch's own cell 14 of 15.</summary>
    public float FireAt(int x, int y, int z)
    {
        Flood();
        return _fire is null ? 0f : _fire[Cell(x, y, z)] / (float)Blocks.Brightest;
    }

    /// <summary>How much of the crystals' light reaches (x, y, z), from 0 to 1.</summary>
    public float ColdAt(int x, int y, int z)
    {
        Flood();
        return _cold is null ? 0f : _cold[Cell(x, y, z)] / (float)Blocks.Brightest;
    }

    /// <summary>
    /// The lamps' light in each of the section's own cells, fire's level in the high half of a byte
    /// and the crystals' in the low, a cell <c>(y * 16 + z) * 16 + x</c> up from the section's
    /// bottom; none where no lamp reaches it. What things moving through it are lit by.
    /// </summary>
    public byte[]? Lamps()
    {
        Flood();
        if (_fire is null && _cold is null)
        {
            return null;
        }

        byte[] lamps = new byte[Column.Size * Column.SectionHeight * Column.Size];
        for (int y = 0; y < Column.SectionHeight; y++)
        {
            for (int z = 0; z < Column.Size; z++)
            {
                for (int x = 0; x < Column.Size; x++)
                {
                    int cell = Cell(x, _bottom + y, z);
                    lamps[(((y * Column.Size) + z) * Column.Size) + x] = (byte)(((_fire?[cell] ?? 0) << 4) | (_cold?[cell] ?? 0));
                }
            }
        }

        return lamps;
    }

    private int Cell(int x, int y, int z) => ((((y - _bottom - Low) * Box) + z - Low) * Box) + x - Low;

    // Every lamp in reach, from the sections of the nine columns that have any, flooded outward.
    private void Flood()
    {
        if (_flooded)
        {
            return;
        }

        _flooded = true;
        int from = Math.Max(0, _bottom + Low), to = Math.Min(Column.Height - 1, _bottom + High);
        _fireLamps.Clear();
        _coldLamps.Clear();
        for (int dz = -1; dz <= 1; dz++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                Column column = _around.Columns[((dz + 1) * 3) + dx + 1];
                for (int section = from / Column.SectionHeight; section <= to / Column.SectionHeight; section++)
                {
                    foreach (int at in column.LampsIn(section))
                    {
                        int x = at % Column.Size, z = at / Column.Size % Column.Size, y = at / (Column.Size * Column.Size);
                        (int ax, int az) = (x + (dx * Column.Size), z + (dz * Column.Size));
                        if (y < from || y > to || ax < Low || ax > High || az < Low || az > High)
                        {
                            continue;
                        }

                        (int warm, int chill) = Blocks.LightOf(column[x, y, z]);
                        if (warm > 0)
                        {
                            _fireLamps.Add((ax, y, az, warm));
                        }

                        if (chill > 0)
                        {
                            _coldLamps.Add((ax, y, az, chill));
                        }
                    }
                }
            }
        }

        _fire = _fireLamps.Count == 0 ? null : Spread(_fireLamps, ref _fireRoom);
        _cold = _coldLamps.Count == 0 ? null : Spread(_coldLamps, ref _coldRoom);
    }

    // The light of the lamps given, from each, a level less a step into each cell that is not opaque;
    // in `room`, made the first time and cleared each time after, as it is 46 cubed and far from free.
    private byte[] Spread(List<(int X, int Y, int Z, int Level)> lamps, ref byte[]? room)
    {
        byte[] levels = room ??= new byte[Box * Box * Box];
        Array.Clear(levels);
        Queue<(int X, int Y, int Z)> queue = _queue;
        queue.Clear();
        foreach ((int x, int y, int z, int level) in lamps)
        {
            int cell = Cell(x, y, z);
            if (levels[cell] < level)
            {
                levels[cell] = (byte)level;
                queue.Enqueue((x, y, z));
            }
        }

        while (queue.TryDequeue(out (int X, int Y, int Z) at))
        {
            int next = levels[Cell(at.X, at.Y, at.Z)] - 1;
            if (next <= 0)
            {
                continue;
            }

            foreach ((int sx, int sy, int sz) in Steps)
            {
                (int x, int y, int z) = (at.X + sx, at.Y + sy, at.Z + sz);
                if (x < Low || x > High || z < Low || z > High || y < _bottom + Low || y > _bottom + High || (uint)y >= Column.Height)
                {
                    continue;
                }

                int cell = Cell(x, y, z);
                if (levels[cell] >= next || Blocks.Of(_around.At(x, y, z)).Opaque)
                {
                    continue;
                }

                levels[cell] = (byte)next;
                queue.Enqueue((x, y, z));
            }
        }

        return levels;
    }

    private float Find(int x, int y, int z)
    {
        float best = Open(x, y, z);
        foreach ((int X, int Z) first in Ways)
        {
            (int x1, int z1) = (x + first.X, z + first.Z);
            if (Blocks.Of(_around.At(x1, y, z1)).Opaque)
            {
                continue;
            }

            best = MathF.Max(best, Open(x1, y, z1) - Step);
            foreach ((int X, int Z) second in Ways)
            {
                if (second.X == -first.X && second.Z == -first.Z)
                {
                    continue;
                }

                (int x2, int z2) = (x1 + second.X, z1 + second.Z);
                if (!Blocks.Of(_around.At(x2, y, z2)).Opaque)
                {
                    best = MathF.Max(best, Open(x2, y, z2) - (2f * Step));
                }
            }
        }

        return MathF.Max(best, Darkest);
    }

    // The sky's light straight down at a cell: all of it above where the sky reaches down to, less a
    // sixth a block below.
    private float Open(int x, int y, int z)
    {
        int sky = _around.SkyAt(x, z);
        return y > sky ? 1f : MathF.Max(Darkest, 1f - ((sky - y) * Step));
    }
}

/// <summary>
/// How much light there is somewhere, each from 0 to 1: the sky's, as far as it reaches down, and the
/// lamps', fire's and the crystals'. What a thing moving through the world is lit by, as a block's
/// face is by its corners' (<see cref="Streamer.LightAt"/>).
/// </summary>
public readonly record struct Light(float Sky, float Fire, float Cold)
{
    /// <summary>The brighter of each kind.</summary>
    public Light Max(Light other) => new(MathF.Max(Sky, other.Sky), MathF.Max(Fire, other.Fire), MathF.Max(Cold, other.Cold));

    /// <summary>Each kind to a fifteenth, as one whole number: lights the eye cannot tell apart are one.</summary>
    public int Steps => (Step(Sky) << 8) | (Step(Fire) << 4) | Step(Cold);

    /// <summary>
    /// As the terrain's shader reads a light (shaders/lighting.wgsl), each kind to a fifteenth, and
    /// unshaded; or glowing of itself, where <paramref name="glows"/>.
    /// </summary>
    public Vector4 Color(bool glows) =>
        glows ? new Vector4(1f, 0f, 0f, MeshBuilder.Glows) : new Vector4(Step(Sky) / 15f, Step(Fire) / 15f, Step(Cold) / 15f, 1f);

    private static int Step(float value) => (int)MathF.Round(Math.Clamp(value, 0f, 1f) * 15f);
}

/// <summary>One mesh's vertices and triangles as they are gathered: grown as it goes.</summary>
public sealed class MeshBuilder
{
    private float[] _positions = new float[1024 * 3];
    private float[] _normals = new float[1024 * 3];
    private float[] _uvs = new float[1024 * 2];
    private uint[] _colors = new uint[1024];
    private uint[] _indices = new uint[1536];

    /// <summary>Vertices gathered.</summary>
    public int Vertices { get; private set; }

    /// <summary>Indices gathered, three a triangle.</summary>
    public int Indices { get; private set; }

    /// <summary>Whether it has nothing to draw.</summary>
    public bool IsEmpty => Indices == 0;

    /// <summary>Forgets what it gathered and keeps the room it grew to, to gather another mesh in.</summary>
    public void Clear()
    {
        Vertices = 0;
        Indices = 0;
    }

    /// <summary>What it gathered, as the engine takes a mesh.</summary>
    public MeshData Data => new()
    {
        Positions = _positions.AsSpan(0, Vertices * 3),
        Normals = _normals.AsSpan(0, Vertices * 3),
        Uvs = _uvs.AsSpan(0, Vertices * 2),
        Colors32 = _colors.AsSpan(0, Vertices),
        Indices = _indices.AsSpan(0, Indices),
    };

    /// <summary>
    /// A corner of the terrain's light, as its shader reads the vertex color: the sky's light in red,
    /// fire's in green and the crystals' in blue, each from 0 to 1, and how much the blocks round it
    /// hide it in alpha (<c>shaders/terrain.wgsl</c>).
    /// </summary>
    public static uint Lit(float sky, float fire, float cold, float occlusion) =>
        Byte(sky) | (Byte(fire) << 8) | (Byte(cold) << 16) | (Byte(occlusion) << 24);

    /// <summary>A corner of a face that glows of itself: an alpha the shader takes as none of the blocks' shade can be.</summary>
    public const uint Glow = 0x300000FFu;

    /// <summary><see cref="Glow"/>'s alpha, from 0 to 1.</summary>
    public const float Glows = 0x30 / 255f;

    /// <summary>
    /// A quad of four corners counterclockwise seen from its front, each with its texture coordinate
    /// and shade, gray; see the other.
    /// </summary>
    public void Quad(ReadOnlySpan<float> corners, float nx, float ny, float nz, ReadOnlySpan<float> uvs, ReadOnlySpan<float> shades)
    {
        Span<uint> colors = stackalloc uint[4];
        for (int i = 0; i < 4; i++)
        {
            uint light = Byte(shades[i]);
            colors[i] = 0xFF000000u | (light << 16) | (light << 8) | light;
        }

        Quad(corners, nx, ny, nz, uvs, colors);
    }

    /// <summary>
    /// A quad of four corners counterclockwise seen from its front, each with its texture coordinate
    /// and color; split along the diagonal its corners' light agrees on, so occlusion runs smooth
    /// rather than in a crease.
    /// </summary>
    public void Quad(ReadOnlySpan<float> corners, float nx, float ny, float nz, ReadOnlySpan<float> uvs, ReadOnlySpan<uint> colors)
    {
        Grow();
        int first = Vertices;
        for (int i = 0; i < 4; i++)
        {
            int v = first + i;
            _positions[v * 3] = corners[i * 3];
            _positions[(v * 3) + 1] = corners[(i * 3) + 1];
            _positions[(v * 3) + 2] = corners[(i * 3) + 2];
            _normals[v * 3] = nx;
            _normals[(v * 3) + 1] = ny;
            _normals[(v * 3) + 2] = nz;
            _uvs[v * 2] = uvs[i * 2];
            _uvs[(v * 2) + 1] = uvs[(i * 2) + 1];
            _colors[v] = colors[i];
        }

        Vertices += 4;
        uint a = (uint)first;
        bool flip = Bright(colors[0]) + Bright(colors[2]) < Bright(colors[1]) + Bright(colors[3]);
        ReadOnlySpan<uint> order = flip ? [a + 1, a + 2, a + 3, a + 1, a + 3, a] : [a, a + 1, a + 2, a, a + 2, a + 3];
        order.CopyTo(_indices.AsSpan(Indices));
        Indices += 6;
    }

    private static uint Byte(float value) => (uint)Math.Clamp((value * 255f) + 0.5f, 0f, 255f);

    // How bright a corner is, roughly: its light, all three kinds, shaded.
    private static uint Bright(uint color) => ((color & 0xFF) + ((color >> 8) & 0xFF) + ((color >> 16) & 0xFF)) * (color >> 24);

    private void Grow()
    {
        if (Vertices + 4 > _colors.Length)
        {
            int size = _colors.Length * 2;
            Array.Resize(ref _positions, size * 3);
            Array.Resize(ref _normals, size * 3);
            Array.Resize(ref _uvs, size * 2);
            Array.Resize(ref _colors, size);
        }

        if (Indices + 6 > _indices.Length)
        {
            Array.Resize(ref _indices, _indices.Length * 2);
        }
    }
}

/// <summary>A collider's mesh as it is gathered: corners and triangles, nothing to draw it with.</summary>
public sealed class ShapeBuilder
{
    private readonly List<float> _positions = [];
    private readonly List<uint> _indices = [];

    /// <summary>Quads gathered.</summary>
    public int Quads => _indices.Count / 6;

    /// <summary>Forgets what it gathered and keeps the room it grew to, to gather another mesh in.</summary>
    public void Clear()
    {
        _positions.Clear();
        _indices.Clear();
    }

    /// <summary>What it gathered, as the engine takes a mesh.</summary>
    public MeshData Data => new()
    {
        Positions = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_positions),
        Indices = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_indices),
    };

    /// <summary>
    /// A rectangle of four corners going round it, turned so it faces along (nx, ny, nz): the physics
    /// engine meets a triangle from its front alone.
    /// </summary>
    public void Quad(ReadOnlySpan<float> corners, int nx, int ny, int nz)
    {
        float ax = corners[3] - corners[0], ay = corners[4] - corners[1], az = corners[5] - corners[2];
        float bx = corners[6] - corners[0], by = corners[7] - corners[1], bz = corners[8] - corners[2];
        float facing = (((ay * bz) - (az * by)) * nx) + (((az * bx) - (ax * bz)) * ny) + (((ax * by) - (ay * bx)) * nz);
        uint first = (uint)(_positions.Count / 3);
        for (int i = 0; i < 12; i++)
        {
            _positions.Add(corners[i]);
        }

        // As a span: a list's own AddRange takes the six as a new array each quad.
        ReadOnlySpan<uint> triangles = facing >= 0f
            ? [first, first + 1, first + 2, first, first + 2, first + 3]
            : [first, first + 2, first + 1, first, first + 3, first + 2];
        _indices.AddRange(triangles);
    }
}

/// <summary>A section's meshes, one a layer, or none where the layer has nothing in the section.</summary>
/// <param name="Section">Which section, from 0 at the bottom.</param>
/// <param name="Layers">Its solid, cut-out, water and glossy meshes, by <see cref="BlockLayer"/>.</param>
/// <param name="Openings">Which of its faces lead to which through it: see <see cref="AbyssCraft.Openings"/>.</param>
/// <param name="Lamps">The lamps' light in its cells, or none where none reaches it: see <see cref="SectionLight.Lamps"/>.</param>
public sealed record SectionMeshes(int Section, MeshBuilder?[] Layers, ulong Openings, byte[]? Lamps);

/// <summary>A section's collider, or none where it has nothing solid.</summary>
/// <param name="Section">Which section, from 0 at the bottom.</param>
/// <param name="Collision">The faces of its solid blocks toward what is not solid, merged.</param>
/// <param name="Shape">That mesh as the physics engine takes it, worked out where it was made.</param>
public sealed record SectionShape(int Section, ShapeBuilder? Collision, MeshShape3D? Shape);

/// <summary>
/// What meshing sections one after another on one thread gathers into and keeps — the light, a
/// builder a layer and the collider's — so that meshing a section again makes no garbage: the sea
/// flooding a shore meshes dozens of sections a step, and every one made new filled the heap with
/// what the collector then had to stop the game for. What <see cref="Mesher.MeshSection"/> and
/// <see cref="Mesher.Shape"/> hand back out of it holds until the next section is meshed with it:
/// drawn or made into a collider at once, never kept.
/// </summary>
public sealed class MeshScratch
{
    private readonly MeshBuilder?[] _builders = new MeshBuilder?[Blocks.Layers];

    /// <summary>The light of the section being meshed.</summary>
    public SectionLight Light { get; } = new(default, 0);

    /// <summary>The section's meshes, one a layer, as <see cref="SectionMeshes.Layers"/> hands them on.</summary>
    public MeshBuilder?[] Layers { get; } = new MeshBuilder?[Blocks.Layers];

    /// <summary>The section's collider's mesh.</summary>
    public ShapeBuilder Collision { get; } = new();

    /// <summary>The builder kept for <paramref name="layer"/>, emptied.</summary>
    public MeshBuilder Builder(int layer)
    {
        MeshBuilder builder = _builders[layer] ??= new MeshBuilder();
        builder.Clear();
        return builder;
    }
}

/// <summary>
/// Makes a column's meshes: for every block, the faces that show — beside air, water, glass or
/// leaves — with its textures out of the atlas and each corner shaded by the blocks around it.
/// </summary>
/// <remarks>Reads blocks and writes nothing shared, so columns are meshed on worker threads.</remarks>
public static class Mesher
{
    // How much light reaches a corner with none, one, two or three of the blocks around it filled.
    private static readonly float[] Occlusion = [0.42f, 0.6f, 0.8f, 1f];

    /// <summary>How high in its block a water surface is when no water stands on it: a little below its top.</summary>
    public const float WaterTop = 0.875f;

    // The six faces: normal, then the corner the quad starts at and the two directions it spans,
    // across (the texture's right) and up (the texture's top), whose cross product is the normal.
    private static readonly Face[] Faces =
    [
        new(0, 1, 0, Base: (0, 1, 1), Across: (1, 0, 0), Up: (0, 0, -1), Side.Top),
        new(0, -1, 0, Base: (0, 0, 0), Across: (1, 0, 0), Up: (0, 0, 1), Side.Bottom),
        new(1, 0, 0, Base: (1, 0, 1), Across: (0, 0, -1), Up: (0, 1, 0), Side.Side),
        new(-1, 0, 0, Base: (0, 0, 0), Across: (0, 0, 1), Up: (0, 1, 0), Side.Side),
        new(0, 0, 1, Base: (0, 0, 1), Across: (1, 0, 0), Up: (0, 1, 0), Side.Side),
        new(0, 0, -1, Base: (1, 0, 0), Across: (-1, 0, 0), Up: (0, 1, 0), Side.Side),
    ];

    /// <summary>
    /// A block's item as it lies in the world (<see cref="Drops"/>): a cube <paramref name="size"/>
    /// meters across round its middle, each face the block's, or a plant's or an item's two planes crossing, all
    /// lit as the open air is.
    /// </summary>
    public static MeshBuilder Item(BlockKind kind, BlockAtlas atlas, float size)
    {
        var into = new MeshBuilder();
        Span<float> corners = stackalloc float[12];
        Span<float> uvs = stackalloc float[8];
        Span<float> shades = stackalloc float[4];
        shades.Fill(1f);
        float half = size / 2f;
        if (kind.Shape is BlockShape.Cross or BlockShape.Item or BlockShape.Torch or BlockShape.Door or BlockShape.Ladder)
        {
            Texture(atlas.Rect(kind.Side), uvs);
            ReadOnlySpan<float> first = [-half, -half, -half, half, -half, half, half, half, half, -half, half, -half];
            ReadOnlySpan<float> second = [-half, -half, half, half, -half, -half, half, half, -half, -half, half, half];
            first.CopyTo(corners);
            into.Quad(corners, 0f, 1f, 0f, uvs, shades);
            second.CopyTo(corners);
            into.Quad(corners, 0f, 1f, 0f, uvs, shades);
            return into;
        }

        foreach (Face face in Faces)
        {
            Corners(face, 0, 0, 0, 1f, corners);
            for (int i = 0; i < corners.Length; i++)
            {
                corners[i] = (corners[i] - 0.5f) * size;
            }

            Texture(atlas.Rect(face.Side switch { Side.Top => kind.Top, Side.Bottom => kind.Bottom, _ => kind.Side }), uvs);
            into.Quad(corners, face.Nx, face.Ny, face.Nz, uvs, shades);
        }

        return into;
    }

    /// <summary>Every section of the middle column, those with no blocks given no meshes.</summary>
    public static List<SectionMeshes> Mesh(Neighborhood around, BlockAtlas atlas)
    {
        var sections = new List<SectionMeshes>(Column.Sections);
        for (int section = 0; section < Column.Sections; section++)
        {
            sections.Add(MeshSection(around, atlas, section));
        }

        return sections;
    }

    /// <summary>
    /// One section's meshes, its blocks' corners relative to the section's own corner; gathered into
    /// <paramref name="scratch"/> where one is given, and good until it meshes the next section.
    /// </summary>
    public static SectionMeshes MeshSection(Neighborhood around, BlockAtlas atlas, int section, MeshScratch? scratch = null)
    {
        MeshBuilder?[] layers = scratch?.Layers ?? new MeshBuilder?[Blocks.Layers];
        Array.Clear(layers);
        if (around.Middle.Filled[section] == 0)
        {
            // Nothing to draw, but a lamp's light may fill its air, where things fly.
            return new SectionMeshes(section, layers, Openings.All, LightOf(scratch, around, section * Column.SectionHeight).Lamps());
        }

        Span<float> corners = stackalloc float[12];
        Span<float> uvs = stackalloc float[8];
        Span<uint> colors = stackalloc uint[4];
        int bottom = section * Column.SectionHeight;
        SectionLight light = LightOf(scratch, around, bottom);
        for (int y = bottom; y < bottom + Column.SectionHeight; y++)
        {
            for (int z = 0; z < Column.Size; z++)
            {
                for (int x = 0; x < Column.Size; x++)
                {
                    Block block = around.Middle[x, y, z];
                    if (block == Block.Air)
                    {
                        continue;
                    }

                    // An item is never placed, and a door is drawn as a panel of its own (Doors).
                    BlockKind kind = Blocks.Of(block);
                    if (kind.Shape is BlockShape.Item or BlockShape.Door)
                    {
                        continue;
                    }

                    MeshBuilder into = layers[(int)kind.Layer] ??= scratch?.Builder((int)kind.Layer) ?? new MeshBuilder();
                    int localY = y - bottom;
                    if (kind.Shape == BlockShape.Cross)
                    {
                        uint lit = Blocks.Glows(block) ? MeshBuilder.Glow : MeshBuilder.Lit(light.At(x, y, z), light.FireAt(x, y, z), light.ColdAt(x, y, z), 1f);
                        Cross(into, atlas.Rect(kind.Side), x, localY, z, lit, corners, uvs, colors);
                        continue;
                    }

                    if (kind.Shape == BlockShape.Torch)
                    {
                        Torch(into, atlas.Rect(kind.Side), x, localY, z, Blocks.LeanOf(block), corners, uvs, colors);
                        continue;
                    }

                    if (kind.Shape == BlockShape.Ladder)
                    {
                        uint lit = MeshBuilder.Lit(light.At(x, y, z), light.FireAt(x, y, z), light.ColdAt(x, y, z), 1f);
                        Ladder(into, atlas.Rect(kind.Side), x, localY, z, Blocks.LeanOf(block), lit, corners, uvs, colors);
                        continue;
                    }

                    float top = block == Block.Water && around.At(x, y + 1, z) != Block.Water ? WaterTop : 1f;
                    foreach (Face face in Faces)
                    {
                        BlockKind neighbor = Blocks.Of(around.At(x + face.Nx, y + face.Ny, z + face.Nz));
                        if (!kind.ShowsFaceTo(neighbor) && !(face.Side == Side.Top && top < 1f))
                        {
                            continue;
                        }

                        TileRect rect = atlas.Rect(face.Side switch { Side.Top => kind.Top, Side.Bottom => kind.Bottom, _ => kind.Side });
                        Corners(face, x, localY, z, top, corners);
                        Texture(rect, uvs);
                        if (Blocks.Glows(block))
                        {
                            colors.Fill(MeshBuilder.Glow);
                        }
                        else if (kind.Layer == BlockLayer.Water)
                        {
                            colors.Fill(MeshBuilder.Lit(1f, light.FireAt(x, y, z), light.ColdAt(x, y, z), 1f));
                        }
                        else
                        {
                            Shade(around, light, face, x, y, z, colors);
                        }

                        into.Quad(corners, face.Nx, face.Ny, face.Nz, uvs, colors);
                    }
                }
            }
        }

        for (int layer = 0; layer < layers.Length; layer++)
        {
            if (layers[layer]?.IsEmpty == true)
            {
                layers[layer] = null;
            }
        }

        return new SectionMeshes(section, layers, Openings.Of(around.Middle, section), light.Lamps());
    }

    /// <summary>
    /// A section's collider: its <see cref="Collision"/> mesh, and the shape the physics engine makes
    /// of it, worked out here; the mesh gathered into <paramref name="scratch"/> where one is given.
    /// </summary>
    public static SectionShape Shape(Neighborhood around, int section, MeshScratch? scratch = null)
    {
        ShapeBuilder? collision = Collision(around, section, scratch?.Collision);
        return new SectionShape(section, collision, collision is null ? null : MeshShape3D.Prepare(collision.Data));
    }

    // A section's light: the scratch's, taken over, where there is one.
    private static SectionLight LightOf(MeshScratch? scratch, Neighborhood around, int bottom)
    {
        if (scratch is null)
        {
            return new SectionLight(around, bottom);
        }

        scratch.Light.Reset(around, bottom);
        return scratch.Light;
    }

    // A face's corners: from its base, across, then up, then back; the tops of water lowered.
    private static void Corners(Face face, int x, int y, int z, float top, Span<float> corners)
    {
        for (int i = 0; i < 4; i++)
        {
            int across = i is 1 or 2 ? 1 : 0;
            int up = i >= 2 ? 1 : 0;
            float cx = face.Base.X + (across * face.Across.X) + (up * face.Up.X);
            float cy = face.Base.Y + (across * face.Across.Y) + (up * face.Up.Y);
            float cz = face.Base.Z + (across * face.Across.Z) + (up * face.Up.Z);
            corners[i * 3] = x + cx;
            corners[(i * 3) + 1] = y + MathF.Min(cy, top);
            corners[(i * 3) + 2] = z + cz;
        }
    }

    // The tile's corners in the order a face's are: bottom left, bottom right, top right, top left.
    private static void Texture(TileRect rect, Span<float> uvs)
    {
        (uvs[0], uvs[1]) = (rect.U0, rect.V1);
        (uvs[2], uvs[3]) = (rect.U1, rect.V1);
        (uvs[4], uvs[5]) = (rect.U1, rect.V0);
        (uvs[6], uvs[7]) = (rect.U0, rect.V0);
    }

    // Each corner's light: the two blocks beside it and the one diagonal to it, in the layer the face
    // looks into, darken it; both sides filled hide the diagonal, as it cannot be seen past them. And
    // as much of the sky's light, and of each lamp's, as reaches the open cells round the corner, as one.
    private static void Shade(Neighborhood around, SectionLight light, Face face, int x, int y, int z, Span<uint> colors)
    {
        int fx = x + face.Nx, fy = y + face.Ny, fz = z + face.Nz;
        for (int i = 0; i < 4; i++)
        {
            int su = i is 1 or 2 ? 1 : -1;
            int sv = i >= 2 ? 1 : -1;
            (int ax, int ay, int az) = (su * face.Across.X, su * face.Across.Y, su * face.Across.Z);
            (int ux, int uy, int uz) = (sv * face.Up.X, sv * face.Up.Y, sv * face.Up.Z);
            bool side1 = Fills(around.At(fx + ax, fy + ay, fz + az));
            bool side2 = Fills(around.At(fx + ux, fy + uy, fz + uz));
            bool corner = Fills(around.At(fx + ax + ux, fy + ay + uy, fz + az + uz));
            int open = side1 && side2 ? 0 : 3 - ((side1 ? 1 : 0) + (side2 ? 1 : 0) + (corner ? 1 : 0));
            (float sky, float fire, float cold) = (light.At(fx, fy, fz), light.FireAt(fx, fy, fz), light.ColdAt(fx, fy, fz));
            int cells = 1;
            if (!side1)
            {
                Add(fx + ax, fy + ay, fz + az);
            }

            if (!side2)
            {
                Add(fx + ux, fy + uy, fz + uz);
            }

            if (!corner && !(side1 && side2))
            {
                Add(fx + ax + ux, fy + ay + uy, fz + az + uz);
            }

            colors[i] = MeshBuilder.Lit(sky / cells, fire / cells, cold / cells, Occlusion[open]);

            void Add(int cx, int cy, int cz)
            {
                (sky, fire, cold, cells) = (sky + light.At(cx, cy, cz), fire + light.FireAt(cx, cy, cz), cold + light.ColdAt(cx, cy, cz), cells + 1);
            }
        }
    }

    private static bool Fills(Block block) => Blocks.Of(block).Opaque;

    /// <summary>
    /// A section's collision mesh: every face of a solid block toward one that is not — air, water, a
    /// plant — merged, plane by plane, into the fewest rectangles (greedy meshing). Nothing is drawn
    /// with it, so textures and shading do not keep faces apart: a flat floor of 16 by 16 is one quad.
    /// Gathered into <paramref name="reuse"/>, emptied first, where one is given.
    /// </summary>
    public static ShapeBuilder? Collision(Neighborhood around, int section, ShapeBuilder? reuse = null)
    {
        if (around.Middle.Filled[section] == 0)
        {
            return null;
        }

        ShapeBuilder into = reuse ?? new ShapeBuilder();
        into.Clear();
        Span<bool> mask = stackalloc bool[Column.Size * Column.Size];
        Span<float> corners = stackalloc float[12];
        int bottom = section * Column.SectionHeight;

        // Each axis the faces look along, each way, each plane of blocks across it.
        for (int axis = 0; axis < 3; axis++)
        {
            int u = (axis + 1) % 3, v = (axis + 2) % 3;
            for (int sign = -1; sign <= 1; sign += 2)
            {
                for (int layer = 0; layer < Column.Size; layer++)
                {
                    mask.Clear();
                    bool any = false;
                    for (int b = 0; b < Column.Size; b++)
                    {
                        for (int a = 0; a < Column.Size; a++)
                        {
                            Span<int> at = [0, 0, 0];
                            at[axis] = layer;
                            at[u] = a;
                            at[v] = b;
                            int y = bottom + at[1];
                            if (!Solid(around.Middle[at[0], y, at[2]]))
                            {
                                continue;
                            }

                            at[axis] += sign;
                            if (!Solid(around.At(at[0], bottom + at[1], at[2])))
                            {
                                mask[(b * Column.Size) + a] = true;
                                any = true;
                            }
                        }
                    }

                    if (any)
                    {
                        Merge(into, mask, axis, u, v, layer + (sign > 0 ? 1 : 0), sign, corners);
                    }
                }
            }
        }

        return into.Quads == 0 ? null : into;
    }

    // The faces of one plane, marked in `mask` by (a along u, b along v), as rectangles: each grown
    // along u as far as it goes, then along v while every face under it is marked.
    private static void Merge(ShapeBuilder into, Span<bool> mask, int axis, int u, int v, int plane, int sign, Span<float> corners)
    {
        for (int b = 0; b < Column.Size; b++)
        {
            for (int a = 0; a < Column.Size;)
            {
                if (!mask[(b * Column.Size) + a])
                {
                    a++;
                    continue;
                }

                int width = 1;
                while (a + width < Column.Size && mask[(b * Column.Size) + a + width])
                {
                    width++;
                }

                int height = 1;
                while (b + height < Column.Size && Row(mask, a, width, b + height))
                {
                    height++;
                }

                for (int row = b; row < b + height; row++)
                {
                    mask.Slice((row * Column.Size) + a, width).Clear();
                }

                ReadOnlySpan<(int A, int B)> round = [(a, b), (a + width, b), (a + width, b + height), (a, b + height)];
                for (int i = 0; i < 4; i++)
                {
                    Span<float> corner = corners.Slice(i * 3, 3);
                    corner[axis] = plane;
                    corner[u] = round[i].A;
                    corner[v] = round[i].B;
                }

                into.Quad(corners, axis == 0 ? sign : 0, axis == 1 ? sign : 0, axis == 2 ? sign : 0);
                a += width;
            }
        }
    }

    private static bool Row(Span<bool> mask, int a, int width, int b)
    {
        foreach (bool marked in mask.Slice((b * Column.Size) + a, width))
        {
            if (!marked)
            {
                return false;
            }
        }

        return true;
    }

    private static bool Solid(Block block) => Blocks.Of(block).Solid;

    // A plant: two planes crossing on the block's diagonals, as lit as its cell is, seen from both sides.
    private static void Cross(MeshBuilder into, TileRect rect, int x, int y, int z, uint lit, Span<float> corners, Span<float> uvs, Span<uint> shades)
    {
        Texture(rect, uvs);
        shades.Fill(lit);
        const float In = 0.15f, Out = 0.85f;
        ReadOnlySpan<float> first = [x + In, y, z + In, x + Out, y, z + Out, x + Out, y + 1, z + Out, x + In, y + 1, z + In];
        ReadOnlySpan<float> second = [x + In, y, z + Out, x + Out, y, z + In, x + Out, y + 1, z + In, x + In, y + 1, z + Out];
        first.CopyTo(corners);
        into.Quad(corners, 0f, 1f, 0f, uvs, shades);
        second.CopyTo(corners);
        into.Quad(corners, 0f, 1f, 0f, uvs, shades);
    }

    // A ladder: one plane a texel out from the wall behind it, facing out along `facing`, the right way up and
    // round from in front, as lit as its cell is; seen from behind too, as its layer is.
    private static void Ladder(MeshBuilder into, TileRect rect, int x, int y, int z, (int X, int Z) facing, uint lit, Span<float> corners, Span<float> uvs, Span<uint> shades)
    {
        const float Off = 1f / 16f;
        Texture(rect, uvs);
        shades.Fill(lit);
        (float x0, float x1, float y0, float y1, float z0, float z1) = (x, x + 1f, y, y + 1f, z, z + 1f);
        ReadOnlySpan<float> quad = facing switch
        {
            (0, -1) => [x1, y0, z1 - Off, x0, y0, z1 - Off, x0, y1, z1 - Off, x1, y1, z1 - Off],
            (0, 1) => [x0, y0, z0 + Off, x1, y0, z0 + Off, x1, y1, z0 + Off, x0, y1, z0 + Off],
            (1, 0) => [x0 + Off, y0, z1, x0 + Off, y0, z0, x0 + Off, y1, z0, x0 + Off, y1, z1],
            _ => [x1 - Off, y0, z0, x1 - Off, y0, z1, x1 - Off, y1, z1, x1 - Off, y1, z0],
        };
        quad.CopyTo(corners);
        into.Quad(corners, facing.X, 0f, facing.Z, uvs, shades);
    }

    // A torch: a stick two texels square and ten tall, out of columns 7 and 8 of its texture with the
    // burning end at its top, glowing. Standing up in the middle of its block, or leaning out an
    // eighth of a half turn from the wall behind it, its foot against the wall three texels up.
    private static void Torch(MeshBuilder into, TileRect rect, int x, int y, int z, (int X, int Z) lean, Span<float> corners, Span<float> uvs, Span<uint> colors)
    {
        const float Thick = 2f / 16f, Tall = 10f / 16f;
        bool standing = lean == (0, 0);
        (float sin, float cos) = MathF.SinCos(standing ? 0f : MathF.PI / 8f);
        (float lx, float lz) = standing ? (1f, 0f) : (lean.X, lean.Z);
        Vector3 foot = standing
            ? new Vector3(x + 0.5f, y, z + 0.5f)
            : new Vector3(x + 0.5f - (lean.X * (0.5f - (Thick / 2f))), y + (3f / 16f), z + 0.5f - (lean.Z * (0.5f - (Thick / 2f))));
        colors.Fill(MeshBuilder.Glow);

        foreach (Face face in Faces)
        {
            // The face of the upright stick round its foot, then leaned over, about the line across the lean.
            for (int i = 0; i < 4; i++)
            {
                int across = i is 1 or 2 ? 1 : 0;
                int up = i >= 2 ? 1 : 0;
                float px = (face.Base.X + (across * face.Across.X) + (up * face.Up.X) - 0.5f) * Thick;
                float py = (face.Base.Y + (across * face.Across.Y) + (up * face.Up.Y)) * Tall;
                float pz = (face.Base.Z + (across * face.Across.Z) + (up * face.Up.Z) - 0.5f) * Thick;
                Vector3 at = foot + Leaned(px, py, pz);
                (corners[i * 3], corners[(i * 3) + 1], corners[(i * 3) + 2]) = (at.X, at.Y, at.Z);
            }

            Vector3 normal = Leaned(face.Nx, face.Ny, face.Nz);
            Texture(face.Side switch
            {
                Side.Top => Texel(rect, 7, 6, 9, 8),
                Side.Bottom => Texel(rect, 7, 14, 9, 16),
                _ => Texel(rect, 7, 6, 9, 16),
            }, uvs);
            into.Quad(corners, normal.X, normal.Y, normal.Z, uvs, colors);
        }

        // A point about the foot turned so the stick's top goes out along the lean.
        Vector3 Leaned(float px, float py, float pz)
        {
            float along = (px * lx) + (pz * lz);
            float side = (pz * lx) - (px * lz);
            (float along2, float up2) = ((along * cos) + (py * sin), (py * cos) - (along * sin));
            return new Vector3((along2 * lx) - (side * lz), up2, (along2 * lz) + (side * lx));
        }
    }

    // The part of a tile from texel (left, top) to before (right, bottom).
    private static TileRect Texel(TileRect tile, int left, int top, int right, int bottom)
    {
        float width = tile.U1 - tile.U0, height = tile.V1 - tile.V0;
        return new TileRect(
            tile.U0 + (width * left / BlockAtlas.Tile),
            tile.V0 + (height * top / BlockAtlas.Tile),
            tile.U0 + (width * right / BlockAtlas.Tile),
            tile.V0 + (height * bottom / BlockAtlas.Tile));
    }

    private enum Side : byte
    {
        Top,
        Bottom,
        Side,
    }

    private readonly record struct Face(int Nx, int Ny, int Nz, (int X, int Y, int Z) Base, (int X, int Y, int Z) Across, (int X, int Y, int Z) Up, Side Side);
}
