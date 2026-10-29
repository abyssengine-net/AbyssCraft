using Abyss.Core;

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

/// <summary>A section's meshes, one a layer, or none where the layer has nothing in the section.</summary>
/// <param name="Section">Which section, from 0 at the bottom.</param>
/// <param name="Layers">Its solid, cut-out and water meshes, by <see cref="BlockLayer"/>.</param>
public sealed record SectionMeshes(int Section, MeshBuilder?[] Layers);

/// <summary>
/// Makes a column's meshes: for every block, the faces that show — beside air, water, glass or
/// leaves — with its textures out of the atlas and each corner shaded by the blocks around it.
/// </summary>
/// <remarks>Reads blocks and writes nothing shared, so columns are meshed on worker threads.</remarks>
public static class Mesher
{
    // How much light reaches a corner with none, one, two or three of the blocks around it filled.
    private static readonly float[] Occlusion = [0.42f, 0.6f, 0.8f, 1f];

    // A water surface, a little below its block's top, when no water stands on it.
    private const float WaterTop = 0.875f;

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
        var layers = new MeshBuilder?[3];
        if (around.Middle.Filled[section] == 0)
        {
            return new SectionMeshes(section, layers);
        }

        Span<float> corners = stackalloc float[12];
        Span<float> uvs = stackalloc float[8];
        Span<float> shades = stackalloc float[4];
        int bottom = section * Column.SectionHeight;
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
                    MeshBuilder into = layers[(int)kind.Layer] ??= new MeshBuilder();
                    int localY = y - bottom;
                    if (kind.Shape == BlockShape.Cross)
                    {
                        Cross(into, atlas.Rect(kind.Side), x, localY, z, corners, uvs, shades);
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
                            Shade(around, face, x, y, z, shades);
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

        return new SectionMeshes(section, layers);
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
    // looks into, darken it; both sides filled hide the diagonal, as it cannot be seen past them.
    private static void Shade(Neighborhood around, Face face, int x, int y, int z, Span<float> shades)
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
            shades[i] = Occlusion[open];
        }
    }

    private static bool Fills(Block block) => Blocks.Of(block).Opaque;

    // A plant: two planes crossing on the block's diagonals, lit from above, seen from both sides.
    private static void Cross(MeshBuilder into, TileRect rect, int x, int y, int z, Span<float> corners, Span<float> uvs, Span<float> shades)
    {
        Texture(rect, uvs);
        shades.Fill(1f);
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
