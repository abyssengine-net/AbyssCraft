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
public sealed class SectionLight
{
    /// <summary>The least light anything has: deep in a cave, under no sky.</summary>
    public const float Darkest = 0.18f;

    // How much light is lost a block, down from the sky or sideways from an open cell.
    private const float Step = 1f / 6f;

    private const int Side = Column.Size + 2;

    private static readonly (int X, int Z)[] Ways = [(1, 0), (-1, 0), (0, 1), (0, -1)];

    private readonly Neighborhood _around;
    private readonly int _bottom;
    private readonly float[] _light = new float[Side * Side * Side];

    /// <summary>The light of the section of <paramref name="around"/>'s middle column whose lowest block is at <paramref name="bottom"/>.</summary>
    public SectionLight(Neighborhood around, int bottom)
    {
        _around = around;
        _bottom = bottom;
        _light.AsSpan().Fill(-1f);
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
    /// A quad of four corners counterclockwise seen from its front, each with its texture coordinate
    /// and shade; split along the diagonal its corners' shades agree on, so occlusion runs smooth
    /// rather than in a crease.
    /// </summary>
    public void Quad(ReadOnlySpan<float> corners, float nx, float ny, float nz, ReadOnlySpan<float> uvs, ReadOnlySpan<float> shades)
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
            uint light = (uint)Math.Clamp(shades[i] * 255f, 0f, 255f);
            _colors[v] = 0xFF000000u | (light << 16) | (light << 8) | light;
        }

        Vertices += 4;
        uint a = (uint)first;
        bool flip = shades[0] + shades[2] < shades[1] + shades[3];
        ReadOnlySpan<uint> order = flip ? [a + 1, a + 2, a + 3, a + 1, a + 3, a] : [a, a + 1, a + 2, a, a + 2, a + 3];
        order.CopyTo(_indices.AsSpan(Indices));
        Indices += 6;
    }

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

        if (facing >= 0f)
        {
            _indices.AddRange([first, first + 1, first + 2, first, first + 2, first + 3]);
        }
        else
        {
            _indices.AddRange([first, first + 2, first + 1, first, first + 3, first + 2]);
        }
    }
}

/// <summary>A section's meshes, one a layer, or none where the layer has nothing in the section.</summary>
/// <param name="Section">Which section, from 0 at the bottom.</param>
/// <param name="Layers">Its solid, cut-out, water and glossy meshes, by <see cref="BlockLayer"/>.</param>
/// <param name="Openings">Which of its faces lead to which through it: see <see cref="AbyssCraft.Openings"/>.</param>
public sealed record SectionMeshes(int Section, MeshBuilder?[] Layers, ulong Openings);

/// <summary>A section's collider, or none where it has nothing solid.</summary>
/// <param name="Section">Which section, from 0 at the bottom.</param>
/// <param name="Collision">The faces of its solid blocks toward what is not solid, merged.</param>
/// <param name="Shape">That mesh as the physics engine takes it, worked out where it was made.</param>
public sealed record SectionShape(int Section, ShapeBuilder? Collision, MeshShape3D? Shape);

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
        if (kind.Shape is BlockShape.Cross or BlockShape.Item)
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

    /// <summary>One section's meshes, its blocks' corners relative to the section's own corner.</summary>
    public static SectionMeshes MeshSection(Neighborhood around, BlockAtlas atlas, int section)
    {
        var layers = new MeshBuilder?[Blocks.Layers];
        if (around.Middle.Filled[section] == 0)
        {
            return new SectionMeshes(section, layers, Openings.All);
        }

        Span<float> corners = stackalloc float[12];
        Span<float> uvs = stackalloc float[8];
        Span<float> shades = stackalloc float[4];
        int bottom = section * Column.SectionHeight;
        var light = new SectionLight(around, bottom);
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

                    BlockKind kind = Blocks.Of(block);
                    if (kind.Shape == BlockShape.Item)
                    {
                        continue;
                    }

                    MeshBuilder into = layers[(int)kind.Layer] ??= new MeshBuilder();
                    int localY = y - bottom;
                    if (kind.Shape == BlockShape.Cross)
                    {
                        Cross(into, atlas.Rect(kind.Side), x, localY, z, light.At(x, y, z), corners, uvs, shades);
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
                        if (kind.Layer == BlockLayer.Water)
                        {
                            shades.Fill(1f);
                        }
                        else
                        {
                            Shade(around, light, face, x, y, z, shades);
                        }

                        into.Quad(corners, face.Nx, face.Ny, face.Nz, uvs, shades);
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

        return new SectionMeshes(section, layers, Openings.Of(around.Middle, section));
    }

    /// <summary>A section's collider: its <see cref="Collision"/> mesh, and the shape the physics engine makes of it, worked out here.</summary>
    public static SectionShape Shape(Neighborhood around, int section)
    {
        ShapeBuilder? collision = Collision(around, section);
        return new SectionShape(section, collision, collision is null ? null : MeshShape3D.Prepare(collision.Data));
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
    // as much of the sky's light as reaches the open cells round the corner, as one.
    private static void Shade(Neighborhood around, SectionLight light, Face face, int x, int y, int z, Span<float> shades)
    {
        int fx = x + face.Nx, fy = y + face.Ny, fz = z + face.Nz;
        float front = light.At(fx, fy, fz);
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
            float sky = front;
            int cells = 1;
            if (!side1)
            {
                (sky, cells) = (sky + light.At(fx + ax, fy + ay, fz + az), cells + 1);
            }

            if (!side2)
            {
                (sky, cells) = (sky + light.At(fx + ux, fy + uy, fz + uz), cells + 1);
            }

            if (!corner && !(side1 && side2))
            {
                (sky, cells) = (sky + light.At(fx + ax + ux, fy + ay + uy, fz + az + uz), cells + 1);
            }

            shades[i] = Occlusion[open] * (sky / cells);
        }
    }

    private static bool Fills(Block block) => Blocks.Of(block).Opaque;

    /// <summary>
    /// A section's collision mesh: every face of a solid block toward one that is not — air, water, a
    /// plant — merged, plane by plane, into the fewest rectangles (greedy meshing). Nothing is drawn
    /// with it, so textures and shading do not keep faces apart: a flat floor of 16 by 16 is one quad.
    /// </summary>
    public static ShapeBuilder? Collision(Neighborhood around, int section)
    {
        if (around.Middle.Filled[section] == 0)
        {
            return null;
        }

        var into = new ShapeBuilder();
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

    // A plant: two planes crossing on the block's diagonals, as lit as the sky reaches it, seen from both sides.
    private static void Cross(MeshBuilder into, TileRect rect, int x, int y, int z, float lit, Span<float> corners, Span<float> uvs, Span<float> shades)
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

    private enum Side : byte
    {
        Top,
        Bottom,
        Side,
    }

    private readonly record struct Face(int Nx, int Ny, int Nz, (int X, int Y, int Z) Base, (int X, int Y, int Z) Across, (int X, int Y, int Z) Up, Side Side);
}
