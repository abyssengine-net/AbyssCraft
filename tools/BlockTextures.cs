// Draws AbyssCraft's block textures: 16 by 16 pixel art, four shades a material, marks in clusters
// so each pixel reads at a glance. Run it in the tools folder: `cd tools`, `dotnet run BlockTextures.cs`
// (in the game's own folder `dotnet run` runs the game). It writes assets/blocks/<name>.png and, for
// a texture that has none yet, its sidecar: imported uncompressed and point-filtered, addressable,
// labeled "blocks", which the game builds its atlas from. A texture painted by hand afterwards is
// kept: pass --force to draw over every one.

using System.IO.Compression;
using static Palettes;

const int Size = 16;
const int CrackStages = 10;
const int WaterFrames = 16;

// The game's folder: the nearest above here holding settings/project.json.
string game = Directory.GetCurrentDirectory();
while (!File.Exists(Path.Combine(game, "settings", "project.json")))
{
    game = Path.GetDirectoryName(game) ?? throw new InvalidOperationException("Run it inside the game's folder.");
}

string folder = Path.Combine(game, "assets", "blocks");
bool force = args.Contains("--force");
Directory.CreateDirectory(folder);

var tiles = new (string Name, Func<Rgba[]> Draw)[]
{
    ("stone", Stone),
    ("cobblestone", Cobblestone),
    ("dirt", Dirt),
    ("grass_top", GrassTop),
    ("grass_side", () => GrassSide(Grass)),
    ("snow_grass_side", () => GrassSide(SnowRamp)),
    ("sand", Sand),
    ("sandstone_side", SandstoneSide),
    ("sandstone_top", SandstoneTop),
    ("gravel", Gravel),
    ("bedrock", Bedrock),
    ("log_side", LogSide),
    ("log_top", LogTop),
    ("planks", Planks),
    ("leaves", Leaves),
    ("water", Water),
    ("coal_ore", () => Ore(Coal, 11)),
    ("iron_ore", () => Ore(Iron, 12)),
    ("gold_ore", () => Ore(Gold, 13)),
    ("snow", Snow),
    ("ice", Ice),
    ("cactus_side", CactusSide),
    ("cactus_top", CactusTop),
    ("tall_grass", TallGrass),
    ("flower_red", () => Flower(Red)),
    ("flower_yellow", () => Flower(Yellow)),
    ("glass", Glass),
    ("bricks", Bricks),
    ("rocket", Rocket),
    ("torch", Torch),
    ("lantern", Lantern),
    ("crystal", Crystal),
    ("nuke_side", NukeSide),
    ("nuke_top", NukeTop),
    ("door_bottom", DoorBottom),
    ("door_top", DoorTop),
    ("door", DoorItem),
    ("ladder", Ladder),
};

// The ten stages a block cracks through as it is dug at (scripts/Hands.cs), drawn over it darkening
// what they cover: into the atlas with the blocks, but no block's and with no bits.
var cracks = Enumerable.Range(0, CrackStages).Select(stage => ($"crack_{stage}", (Func<Rgba[]>)(() => Crack(stage)))).ToArray();

int written = 0;
foreach ((string name, Func<Rgba[]> draw) in tiles.Concat(cracks))
{
    string png = Path.Combine(folder, name + ".png");
    if (!force && File.Exists(png))
    {
        continue;
    }

    File.WriteAllBytes(png, Png.Encode(draw(), Size, Size));
    written++;
    string sidecar = png + ".abyss";
    if (!File.Exists(sidecar))
    {
        File.WriteAllText(sidecar, $$"""
            {
              "version": 1,
              "guid": "{{Guid.NewGuid():N}}",
              "import": {
                "filter": "point",
                "wrap": "clamp",
                "mipmaps": "off",
                "compression": "uncompressed"
              },
              "address": "blocks/{{name}}.png",
              "labels": [
                "blocks"
              ]
            }
            """);
    }
}

Console.WriteLine($"{written} of {tiles.Length + cracks.Length} textures drawn into {folder}");

// The textures every block of a kind shows moving, all in step (scripts/Animations.cs): each a strip
// of its frames, one under the next, which the game copies into the atlas over the still texture one
// at a time. Water's ripples drift one way and its speckles the other, wrapping round the tile so the
// blocks beside one another still join; written where there is none yet, or with --force.
var strips = new (string Name, int Frames, Func<int, Rgba[]> Draw)[]
{
    ("water_flow", WaterFrames, WaterFrame),
};

foreach ((string name, int frames, Func<int, Rgba[]> draw) in strips)
{
    string png = Path.Combine(folder, name + ".png");
    if (!force && File.Exists(png))
    {
        continue;
    }

    File.WriteAllBytes(png, Png.Encode([.. Enumerable.Range(0, frames).SelectMany(draw)], Size, Size * frames));
    string sidecar = png + ".abyss";
    if (!File.Exists(sidecar))
    {
        File.WriteAllText(sidecar, $$"""
            {
              "version": 1,
              "guid": "{{Guid.NewGuid():N}}",
              "import": {
                "filter": "point",
                "wrap": "clamp",
                "mipmaps": "off",
                "compression": "uncompressed"
              },
              "address": "blocks/{{name}}.png",
              "labels": [
                "animations"
              ]
            }
            """);
    }

    Console.WriteLine($"{name}: {frames} frames drawn into {png}");
}

// Each texture's bits, as a broken block flies apart (scripts/Bits.cs): the terrain's shader drawing
// the texture, cut out where it is clear, as rough as the blocks are, so the bits are lit as the
// blocks round them are, by the sky, the lamps and what the hand holds. Written where there is none
// yet, or where one runs Bevy's own surface still; addressable so a build packs it, as nothing but the
// game's code names it.
string bits = Path.Combine(game, "assets", "effects", "bits");
Directory.CreateDirectory(bits);
using var terrainSidecar = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(game, "shaders", "terrain.wgsl.abyss")));
string terrain = terrainSidecar.RootElement.GetProperty("guid").GetString()!;
int materials = 0;
foreach ((string name, _) in tiles)
{
    string material = Path.Combine(bits, name + ".mat");
    if (name == "water" || (File.Exists(material) && File.ReadAllText(material).Contains("shaders/terrain.wgsl", StringComparison.Ordinal)))
    {
        continue;
    }

    using var sidecar = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, name + ".png.abyss")));
    string texture = sidecar.RootElement.GetProperty("guid").GetString()!;
    File.WriteAllText(material, $$"""
        {
          "abyssMaterial": 1,
          "ids": {
            "blocks": "{{texture}}",
            "shader": "{{terrain}}"
          },
          "shader": "shaders/terrain.wgsl",
          "textures": {
            "blocks": "blocks/{{name}}.png"
          },
          "values": {
            "alpha_mode": "mask",
            "reflectance": 0.15,
            "roughness": 1
          }
        }

        """);
    if (File.Exists(material + ".abyss"))
    {
        materials++;
        continue;
    }

    File.WriteAllText(material + ".abyss", $$"""
        {
          "version": 1,
          "guid": "{{Guid.NewGuid():N}}",
          "address": "effects/bits/{{name}}.mat",
          "labels": [
            "bits"
          ]
        }

        """);
    materials++;
}

Console.WriteLine($"{materials} bits' materials written into {bits}");

// The game's icon (Player settings, settings/player.json): a grass block as the inventory draws one
// (scripts/Icons.cs), seen from above and to the side, its sides shaded, at 256 pixels, each texel
// a block of them; written where there is none yet, or with --force.
string icon = Path.Combine(game, "assets", "icon.png");
if (force || !File.Exists(icon))
{
    File.WriteAllBytes(icon, Png.Encode(IconOf(GrassTop(), GrassSide(Grass), 256), 256, 256));
    if (!File.Exists(icon + ".abyss"))
    {
        File.WriteAllText(icon + ".abyss", $$"""
            {
              "version": 1,
              "guid": "{{Guid.NewGuid():N}}"
            }

            """);
    }

    Console.WriteLine($"the icon drawn into {icon}");
}

// A cube filling a square of `size`: its top a diamond twice as wide as it is tall, its two sides
// below it, each pixel the texel under its middle, the left side a fifth darker and the right more.
static Rgba[] IconOf(Rgba[] top, Rgba[] side, int size)
{
    var pixels = new Rgba[size * size];
    float margin = size / 32f;
    float wide = size - (2f * margin);
    float half = wide / 2f, quarter = wide / 4f, tall = wide / 2f;
    float middle = size / 2f;
    // Down a little, so the cube stands in the middle of its square: it is as tall as it is wide.
    float lift = (size - (quarter * 2f) - tall) / 2f;
    for (int py = 0; py < size; py++)
    {
        for (int px = 0; px < size; px++)
        {
            float x = px + 0.5f - middle, y = py + 0.5f - lift;
            float u = ((x / half) + (y / quarter)) / 2f, v = ((y / quarter) - (x / half)) / 2f;
            if (u is >= 0f and < 1f && v is >= 0f and < 1f)
            {
                pixels[(py * size) + px] = Texel(top, u, v, 1f);
                continue;
            }

            float across = (x + half) / half;
            float down = (y - quarter - (across * quarter)) / tall;
            if (across is >= 0f and < 1f && down is >= 0f and < 1f)
            {
                pixels[(py * size) + px] = Texel(side, across, down, 0.8f);
                continue;
            }

            across = x / half;
            down = (y - (2f * quarter) + (across * quarter)) / tall;
            if (across is >= 0f and < 1f && down is >= 0f and < 1f)
            {
                pixels[(py * size) + px] = Texel(side, across, down, 0.62f);
            }
        }
    }

    return pixels;
}

static Rgba Texel(Rgba[] texture, float u, float v, float light)
{
    Rgba texel = texture[(Math.Min((int)(v * Size), Size - 1) * Size) + Math.Min((int)(u * Size), Size - 1)];
    return new Rgba((byte)(texel.R * light), (byte)(texel.G * light), (byte)(texel.B * light), texel.A);
}



// ---------------------------------------------------------------------------------------------
// Tiles
// ---------------------------------------------------------------------------------------------

static Rgba[] Stone()
{
    Rgba[] p = Fill(StoneRamp[2]);
    Speckle(p, StoneRamp, 1, seed: 1, cells: 2);
    // A few short dark cracks and light chips, readable at a glance.
    Stroke(p, StoneRamp[0], (2, 3), (4, 4), (5, 4));
    Stroke(p, StoneRamp[0], (10, 1), (11, 2), (11, 3));
    Stroke(p, StoneRamp[0], (7, 11), (8, 11), (9, 12));
    Stroke(p, StoneRamp[0], (13, 8), (14, 9));
    Stroke(p, StoneRamp[3], (3, 9), (4, 9));
    Stroke(p, StoneRamp[3], (12, 13), (13, 13));
    Stroke(p, StoneRamp[3], (8, 6));
    return p;
}

static Rgba[] Cobblestone()
{
    // Stones as cells of a grid jittered by a hash, each its own shade, mortar where cells meet.
    Rgba[] p = new Rgba[Size * Size];
    (int X, int Y)[] centers = [.. Enumerable.Range(0, 9).Select(i => (2 + (i % 3 * 5) + (int)(Hash(i, 0, 7) % 3), 2 + (i / 3 * 5) + (int)(Hash(i, 1, 7) % 3)))];
    for (int y = 0; y < Size; y++)
    {
        for (int x = 0; x < Size; x++)
        {
            int nearest = 0, second = 0;
            int best = int.MaxValue, next = int.MaxValue;
            for (int i = 0; i < centers.Length; i++)
            {
                int dx = Math.Min(Math.Abs(x - centers[i].X), Size - Math.Abs(x - centers[i].X));
                int dy = Math.Min(Math.Abs(y - centers[i].Y), Size - Math.Abs(y - centers[i].Y));
                int d = (dx * dx) + (dy * dy);
                if (d < best) { (next, second) = (best, nearest); (best, nearest) = (d, i); }
                else if (d < next) { (next, second) = (d, i); }
            }

            bool edge = next - best <= 3;
            int shade = edge ? 0 : 1 + (int)(Hash(nearest, 3, 7) % 3);
            p[(y * Size) + x] = StoneRamp[shade];
            _ = second;
        }
    }

    // A highlight at each stone's top left.
    foreach ((int cx, int cy) in centers)
    {
        Set(p, cx - 1, cy - 1, StoneRamp[3]);
    }

    return p;
}

static Rgba[] Dirt()
{
    Rgba[] p = Fill(DirtRamp[2]);
    Speckle(p, DirtRamp, 1, seed: 2, cells: 2);
    Dots(p, DirtRamp[3], seed: 3, count: 7, length: 2);
    Dots(p, DirtRamp[0], seed: 4, count: 6, length: 1);
    return p;
}

static Rgba[] GrassTop()
{
    Rgba[] p = Fill(Grass[2]);
    Speckle(p, Grass, 1, seed: 5, cells: 1, share: 0.35);
    // Blades: short light and dark upright strokes.
    for (int i = 0; i < 14; i++)
    {
        int x = (int)(Hash(i, 0, 6) % Size), y = (int)(Hash(i, 1, 6) % Size);
        Rgba blade = i % 3 == 0 ? Grass[0] : Grass[3];
        Set(p, x, y, blade);
        Set(p, x, y + 1, blade);
    }

    return p;
}

static Rgba[] GrassSide(Rgba[] top)
{
    Rgba[] p = Dirt();
    for (int x = 0; x < Size; x++)
    {
        // The top three rows green, then a drip of one to three more.
        int drip = 3 + (int)(Hash(x, 0, 8) % 3) - (x % 4 == 0 ? 1 : 0);
        for (int y = 0; y < drip; y++)
        {
            int shade = y == 0 ? 3 : y == drip - 1 ? 1 : 2;
            if (y == 1 && Hash(x, y, 9) % 4 == 0) shade = 3;
            Set(p, x, y, top[shade]);
        }

        // A dark lip under the drip, so the edge reads.
        if (Hash(x, 1, 10) % 3 == 0) Set(p, x, drip, top[0]);
    }

    return p;
}

static Rgba[] Sand()
{
    Rgba[] p = Fill(SandRamp[2]);
    Speckle(p, SandRamp, 1, seed: 11, cells: 1, share: 0.22);
    Dots(p, SandRamp[3], seed: 12, count: 10, length: 1);
    Dots(p, SandRamp[0], seed: 13, count: 5, length: 1);
    return p;
}

static Rgba[] SandstoneSide()
{
    Rgba[] p = Fill(SandRamp[2]);
    for (int x = 0; x < Size; x++)
    {
        Set(p, x, 0, SandRamp[3]);
        Set(p, x, 1, SandRamp[3]);
        Set(p, x, 2, SandRamp[1]);
        Set(p, x, 9, SandRamp[1]);
        Set(p, x, 14, SandRamp[1]);
        Set(p, x, 15, SandRamp[0]);
    }

    Dots(p, SandRamp[1], seed: 14, count: 6, length: 2, top: 3, bottom: 8);
    Dots(p, SandRamp[3], seed: 15, count: 4, length: 1, top: 10, bottom: 13);
    return p;
}

static Rgba[] SandstoneTop()
{
    Rgba[] p = Fill(SandRamp[2]);
    Speckle(p, SandRamp, 3, seed: 16, cells: 2, share: 0.2);
    Frame(p, SandRamp[1]);
    return p;
}

static Rgba[] Gravel()
{
    Rgba[] p = Fill(StoneRamp[1]);
    // Pebbles of three by two, each its own shade, a dark pixel under each.
    for (int y = 0; y < Size; y += 3)
    {
        for (int x = (y / 3 % 2) * 2; x < Size; x += 4)
        {
            Rgba[] ramp = Hash(x, y, 17) % 4 == 0 ? DirtRamp : StoneRamp;
            Rgba shade = ramp[1 + (int)(Hash(x, y, 18) % 3)];
            for (int dy = 0; dy < 2; dy++)
            {
                for (int dx = 0; dx < 3; dx++)
                {
                    Set(p, x + dx, y + dy, shade);
                }
            }

            Set(p, x + 1, y + 2, StoneRamp[0]);
            Set(p, x, y, ramp[3]);
        }
    }

    return p;
}

static Rgba[] Bedrock()
{
    Rgba[] ramp = Palettes.Ramp(0x141416, 0x26262a, 0x3d3d43, 0x5c5c63);
    Rgba[] p = Fill(ramp[1]);
    Speckle(p, ramp, 0, seed: 19, cells: 2, share: 0.35);
    Speckle(p, ramp, 2, seed: 20, cells: 2, share: 0.25);
    Dots(p, ramp[3], seed: 21, count: 5, length: 2);
    return p;
}

static Rgba[] LogSide()
{
    Rgba[] p = new Rgba[Size * Size];
    for (int x = 0; x < Size; x++)
    {
        // Grooves every few columns, the bark between them lighter in the middle.
        bool groove = x % 4 == 0;
        for (int y = 0; y < Size; y++)
        {
            int shade = groove ? 0 : x % 4 == 2 ? 3 : 2;
            if (!groove && Hash(x, y / 3, 22) % 5 == 0) shade = 1;
            if (groove && Hash(x, y, 23) % 6 == 0) shade = 1;
            p[(y * Size) + x] = BarkRamp[shade];
        }
    }

    return p;
}

static Rgba[] LogTop()
{
    Rgba[] p = new Rgba[Size * Size];
    for (int y = 0; y < Size; y++)
    {
        for (int x = 0; x < Size; x++)
        {
            float dx = x - 7.5f, dy = y - 7.5f;
            float r = MathF.Max(MathF.Abs(dx), MathF.Abs(dy)) * 0.7f + (MathF.Sqrt((dx * dx) + (dy * dy)) * 0.3f);
            bool bark = x == 0 || y == 0 || x == Size - 1 || y == Size - 1;
            p[(y * Size) + x] = bark ? BarkRamp[Hash(x, y, 24) % 3 == 0 ? 1 : 2] : WoodRamp[(int)r % 2 == 0 ? 3 : 1];
        }
    }

    Set(p, 7, 7, WoodRamp[0]);
    Set(p, 8, 8, WoodRamp[0]);
    return p;
}

static Rgba[] Planks()
{
    Rgba[] p = new Rgba[Size * Size];
    for (int board = 0; board < 4; board++)
    {
        int shade = 1 + (int)(Hash(board, 0, 25) % 3);
        int seam = (int)(Hash(board, 1, 25) % 12) + 2;
        for (int y = board * 4; y < (board * 4) + 4; y++)
        {
            for (int x = 0; x < Size; x++)
            {
                bool gap = y == (board * 4) + 3 || (x == seam && board % 2 == 0) || (x == (seam + 8) % Size && board % 2 == 1);
                int s = gap ? 0 : shade;
                if (!gap && Hash(x / 3, y, 26) % 7 == 0) s = Math.Max(1, shade - 1);
                p[(y * Size) + x] = PlankRamp[s];
            }
        }
    }

    return p;
}

static Rgba[] Leaves()
{
    Rgba[] p = Fill(LeafRamp[2]);
    Speckle(p, LeafRamp, 1, seed: 27, cells: 1, share: 0.4);
    Speckle(p, LeafRamp, 3, seed: 28, cells: 1, share: 0.15);
    Speckle(p, LeafRamp, 0, seed: 29, cells: 1, share: 0.12);
    // Holes to see through, in clusters, so the cut-out reads as foliage.
    for (int i = 0; i < 9; i++)
    {
        int x = (int)(Hash(i, 0, 30) % Size), y = (int)(Hash(i, 1, 30) % Size);
        Set(p, x, y, Rgba.Clear);
        if (i % 2 == 0) Set(p, x + 1, y, Rgba.Clear);
        if (i % 3 == 0) Set(p, x, y + 1, Rgba.Clear);
    }

    return p;
}

static Rgba[] Water()
{
    Rgba[] p = Fill(WaterRamp[1]);
    Speckle(p, WaterRamp, 2, seed: 31, cells: 2, share: 0.3);
    // Ripples: short light strokes across.
    for (int i = 0; i < 6; i++)
    {
        int x = (int)(Hash(i, 0, 32) % 12), y = (int)(Hash(i, 1, 32) % Size);
        for (int dx = 0; dx < 3 + (i % 2); dx++) Set(p, x + dx, y, WaterRamp[3]);
    }

    return p;
}

// A frame of the water moving: the still texture's speckles drifting a pixel down and to the right a
// frame and its ripples a pixel to the left, both wrapping round the tile, so the sixteenth frame
// leads back into the first; and a glint here and there, a frame long.
static Rgba[] WaterFrame(int frame)
{
    Rgba[] p = Fill(WaterRamp[1]);
    for (int y = 0; y < Size; y++)
    {
        for (int x = 0; x < Size; x++)
        {
            // The speckles: two-pixel cells, as the still texture's, where they are now.
            int fromX = (x - frame + Size) % Size, fromY = (y - frame + Size) % Size;
            if (Hash(fromX / 2 * 2, fromY / 2 * 2, 31) % 1000 < 300)
            {
                Set(p, x, y, WaterRamp[2]);
            }
        }
    }

    // The ripples: short light strokes across, each where its place has drifted to.
    for (int i = 0; i < 6; i++)
    {
        int x = (int)(Hash(i, 0, 32) % Size), y = (int)(Hash(i, 1, 32) % Size);
        for (int dx = 0; dx < 3 + (i % 2); dx++)
        {
            Set(p, (x + dx - frame + (Size * 2)) % Size, y, WaterRamp[3]);
        }
    }

    for (int i = 0; i < 2; i++)
    {
        Set(p, (int)(Hash(i, frame, 33) % Size), (int)(Hash(i, frame, 34) % Size), WaterRamp[3]);
    }

    return p;
}

static Rgba[] Ore(Rgba[] mineral, int seed)
{
    Rgba[] p = Stone();
    // Four clusters, each a small diamond of the mineral with a light pixel.
    for (int i = 0; i < 4; i++)
    {
        int x = 2 + (int)(Hash(i, 0, seed) % 11), y = 2 + (int)(Hash(i, 1, seed) % 11);
        Set(p, x, y, mineral[1]);
        Set(p, x + 1, y, mineral[2]);
        Set(p, x, y + 1, mineral[0]);
        Set(p, x + 1, y + 1, mineral[1]);
        Set(p, x - 1, y + 1, mineral[2]);
        Set(p, x + 1, y - 1, mineral[3]);
    }

    return p;
}

static Rgba[] Snow()
{
    Rgba[] p = Fill(SnowRamp[2]);
    Speckle(p, SnowRamp, 3, seed: 33, cells: 2, share: 0.3);
    Dots(p, SnowRamp[1], seed: 34, count: 8, length: 1);
    Dots(p, SnowRamp[0], seed: 35, count: 3, length: 1);
    return p;
}

static Rgba[] Ice()
{
    Rgba[] p = Fill(IceRamp[1]);
    Speckle(p, IceRamp, 2, seed: 36, cells: 2, share: 0.35);
    // Diagonal glints.
    for (int i = 0; i < 3; i++)
    {
        int x = 2 + (i * 5), y = 3 + (i * 4 % 9);
        for (int d = 0; d < 4; d++) Set(p, x + d, y - d, IceRamp[3]);
    }

    Frame(p, IceRamp[0], every: 3);
    return p;
}

static Rgba[] CactusSide()
{
    Rgba[] p = new Rgba[Size * Size];
    for (int x = 0; x < Size; x++)
    {
        int shade = x is 0 or 15 ? 0 : x % 5 == 2 ? 3 : x % 5 == 0 ? 1 : 2;
        for (int y = 0; y < Size; y++) p[(y * Size) + x] = CactusRamp[shade];
    }

    Rgba spine = Rgba.Hex(0xe8e6b0);
    for (int y = 1; y < Size; y += 4)
    {
        Set(p, 2, y, spine);
        Set(p, 7, y + 2, spine);
        Set(p, 12, y, spine);
    }

    return p;
}

static Rgba[] CactusTop()
{
    Rgba[] p = Fill(CactusRamp[2]);
    Frame(p, CactusRamp[0]);
    for (int i = 3; i < 13; i++)
    {
        Set(p, i, 7, CactusRamp[3]);
        Set(p, 7, i, CactusRamp[3]);
    }

    Set(p, 7, 7, CactusRamp[1]);
    return p;
}

static Rgba[] TallGrass()
{
    Rgba[] p = Fill(Rgba.Clear);
    // Blades rising from the bottom, leaning a little, each two shades.
    int[] roots = [1, 3, 5, 6, 8, 10, 11, 13, 14];
    foreach (int root in roots)
    {
        int height = 6 + (int)(Hash(root, 0, 37) % 9);
        int lean = (int)(Hash(root, 1, 37) % 3) - 1;
        for (int h = 0; h < height; h++)
        {
            int x = root + (h > height / 2 ? lean : 0);
            Set(p, x, Size - 1 - h, Grass[h < 3 ? 1 : h > height - 3 ? 3 : 2]);
        }
    }

    return p;
}

static Rgba[] Flower(Rgba[] petals)
{
    Rgba[] p = Fill(Rgba.Clear);
    for (int y = 7; y < Size; y++) Set(p, 7, y, Grass[1]);
    Set(p, 6, 11, Grass[2]);
    Set(p, 5, 10, Grass[2]);
    Set(p, 8, 12, Grass[2]);
    Set(p, 9, 11, Grass[2]);
    // Petals round a center.
    (int X, int Y)[] petal = [(7, 3), (6, 4), (8, 4), (5, 5), (9, 5), (6, 6), (8, 6), (7, 7)];
    foreach ((int x, int y) in petal) Set(p, x, y, petals[2]);
    Set(p, 6, 5, petals[1]);
    Set(p, 8, 5, petals[1]);
    Set(p, 7, 4, petals[3]);
    Set(p, 7, 5, Rgba.Hex(0xf6e7a1));
    Set(p, 7, 6, petals[0]);
    return p;
}

static Rgba[] Glass()
{
    Rgba[] p = Fill(Rgba.Clear);
    Rgba frame = Rgba.Hex(0xd4ecf4);
    Rgba shade = Rgba.Hex(0x9cc4d4);
    for (int i = 0; i < Size; i++)
    {
        Set(p, i, 0, frame);
        Set(p, 0, i, frame);
        Set(p, i, Size - 1, shade);
        Set(p, Size - 1, i, shade);
    }

    // Glints across the pane.
    for (int d = 0; d < 4; d++)
    {
        Set(p, 3 + d, 6 - d, frame with { A = 200 });
        Set(p, 9 + d, 13 - d, frame with { A = 200 });
    }

    Set(p, 11, 11, frame with { A = 200 });
    return p;
}

// A rocket standing up on nothing, as the hotbar shows it and as it flies (scripts/Rockets.cs): a
// grey nose, a red body lit from the right with two white bands, dark fins out to each side and a
// sooty nozzle.
static Rgba[] Rocket()
{
    Rgba[] p = Fill(Rgba.Clear);
    Rgba light = Rgba.Hex(0xe8e8e4), grey = Rgba.Hex(0xb4b4b0), dark = Rgba.Hex(0x7a1a16), shadow = Rgba.Hex(0x9a231d);
    Rgba red = Rgba.Hex(0xc8322b), lit = Rgba.Hex(0xe2574a), band = Rgba.Hex(0xf2f2ee), soot = Rgba.Hex(0x4a4644);
    Stroke(p, light, (7, 1), (8, 1));
    Stroke(p, grey, (6, 2), (6, 3));
    Stroke(p, light, (7, 2), (8, 2), (7, 3), (8, 3), (9, 2), (9, 3));
    for (int y = 4; y <= 11; y++)
    {
        bool banded = y is 6 or 9;
        Set(p, 6, y, banded ? grey : shadow);
        Set(p, 7, y, banded ? band : red);
        Set(p, 8, y, banded ? band : red);
        Set(p, 9, y, banded ? band : lit);
    }

    Stroke(p, dark, (5, 9), (10, 9), (4, 10), (5, 10), (10, 10), (11, 10), (4, 11), (5, 11), (10, 11), (11, 11), (4, 12), (11, 12));
    Stroke(p, soot, (7, 12), (8, 12), (6, 13), (7, 13), (8, 13), (9, 13));
    return p;
}

// A torch standing up on nothing (scripts/Mesher.cs draws its stick from columns 7 and 8, rows 6 to
// 15): a stick of wood lit from the right, its top two rows the burning end, white hot to orange,
// and a flame over it that only the inventory and a torch lying on the ground show.
static Rgba[] Torch()
{
    Rgba[] p = Fill(Rgba.Clear);
    for (int y = 8; y < Size; y++)
    {
        Set(p, 7, y, WoodRamp[y % 3 == 0 ? 0 : 1]);
        Set(p, 8, y, WoodRamp[y % 3 == 1 ? 2 : 3]);
    }

    Stroke(p, Rgba.Hex(0xffd04a), (7, 7), (8, 6));
    Stroke(p, Rgba.Hex(0xfff6c8), (8, 7), (7, 6));
    Stroke(p, Rgba.Hex(0xff9a2a), (7, 5), (8, 5), (6, 6), (9, 6));
    Stroke(p, Rgba.Hex(0xffc23a), (7, 4), (8, 4));
    Stroke(p, Rgba.Hex(0xff7a1e), (8, 3));
    return p;
}

// A lantern block: a dark iron frame round four panes of warm glass, brightest at the middle, the
// frame's bars crossing between them with a rivet where they meet the edge.
static Rgba[] Lantern()
{
    Rgba iron = Rgba.Hex(0x34343b), rim = Rgba.Hex(0x4c4c55), rivet = Rgba.Hex(0x7a7a84);
    Rgba[] glass = Ramp(0xe0782a, 0xf2a03a, 0xffc75a, 0xffe7a0);
    Rgba[] p = Fill(iron);
    for (int y = 1; y < Size - 1; y++)
    {
        for (int x = 1; x < Size - 1; x++)
        {
            if (x is 7 or 8 || y is 7 or 8)
            {
                Set(p, x, y, x is 7 or 8 && y is 7 or 8 ? rim : iron);
                continue;
            }

            // How near the middle of its pane, of the four: the glow strongest there.
            int px = x < 7 ? x - 1 : x - 9, py = y < 7 ? y - 1 : y - 9;
            int edge = Math.Min(Math.Min(px, 5 - px), Math.Min(py, 5 - py));
            Set(p, x, y, glass[Math.Clamp(edge + (x > 8 ? 1 : 0), 0, 3)]);
        }
    }

    Frame(p, rim);
    Stroke(p, rivet, (7, 0), (8, 0), (0, 7), (0, 8), (7, 15), (8, 15), (15, 7), (15, 8));
    return p;
}

// A cluster of crystals growing up from a cave's floor: five shards of pale blue glass, each lit down
// one side and white at its tip, on nothing.
static Rgba[] Crystal()
{
    Rgba[] p = Fill(Rgba.Clear);
    Rgba[] ice = Ramp(0x2a7fa8, 0x47b3d6, 0x86dcf2, 0xe4fbff);
    (int Root, int Height, int Lean)[] shards = [(7, 11, 0), (4, 7, -1), (10, 8, 1), (2, 4, -1), (13, 5, 1)];
    foreach ((int root, int height, int lean) in shards)
    {
        for (int h = 0; h < height; h++)
        {
            int x = root + (lean * h / 4);
            int y = Size - 1 - h;
            bool tip = h >= height - 2;
            Set(p, x, y, tip ? ice[3] : ice[h % 4 == 3 ? 2 : 1]);
            if (h < height - 2)
            {
                Set(p, x + 1, y, ice[h < 2 ? 1 : 2]);
                Set(p, x - 1, y, ice[0]);
            }
        }
    }

    return p;
}

// A nuclear bomb's side: a steel drum banded top and bottom with yellow and black hazard stripes, and
// in the middle a dark display, its unlit segments faintly red, where its countdown glows once it
// is armed: scripts/Nukes.cs draws the digits over it, two of three by five at x 4 and 8, y 6.
static Rgba[] NukeSide()
{
    Rgba[] steel = Ramp(0x3a3f45, 0x4b5158, 0x5d646c, 0x70777f);
    Rgba yellow = Rgba.Hex(0xf2c230), black = Rgba.Hex(0x1c1c1e), panel = Rgba.Hex(0x0e1012), unlit = Rgba.Hex(0x2a0c0a), rivet = Rgba.Hex(0x8a9098);
    Rgba[] p = Fill(steel[1]);
    Speckle(p, steel, 2, seed: 71, cells: 2, share: 0.25);
    Speckle(p, steel, 0, seed: 72, cells: 1, share: 0.15);
    for (int x = 0; x < Size; x++)
    {
        foreach (int y in (int[])[1, 2, 13, 14])
        {
            Set(p, x, y, ((x + y) / 2) % 2 == 0 ? yellow : black);
        }
    }

    for (int y = 5; y <= 11; y++)
    {
        for (int x = 3; x <= 12; x++)
        {
            Set(p, x, y, panel);
        }
    }

    // Each digit's place an unlit eight: every segment but the two holes in the middle column.
    foreach (int left in (int[])[4, 8])
    {
        for (int y = 0; y < 5; y++)
        {
            for (int x = 0; x < 3; x++)
            {
                if (!(x == 1 && y is 1 or 3))
                {
                    Set(p, left + x, 6 + y, unlit);
                }
            }
        }
    }

    Stroke(p, rivet, (2, 4), (13, 4), (2, 12), (13, 12));
    return p;
}

// A nuclear bomb's top and bottom: steel round a yellow disc with the black trefoil that says what
// it is, three blades round a hub.
static Rgba[] NukeTop()
{
    Rgba[] steel = Ramp(0x3a3f45, 0x4b5158, 0x5d646c, 0x70777f);
    Rgba yellow = Rgba.Hex(0xf2c230), black = Rgba.Hex(0x1c1c1e);
    Rgba[] p = Fill(steel[1]);
    Speckle(p, steel, 2, seed: 73, cells: 2, share: 0.25);
    for (int y = 0; y < Size; y++)
    {
        for (int x = 0; x < Size; x++)
        {
            double dx = x - 7.5, dy = 7.5 - y;
            double away = Math.Sqrt((dx * dx) + (dy * dy));
            if (away > 6.6)
            {
                continue;
            }

            // A blade wherever the angle is within 30 degrees of down, or of a third of a turn either
            // side: one blade below the hub and two above it, as the symbol is drawn.
            double angle = (Math.Atan2(dy, dx) * 180d / Math.PI) + 360d;
            double fromBlade = Math.Abs(((angle - 270d) % 120d + 120d) % 120d - 60d);
            bool blade = away is >= 2.4 and <= 5.4 && fromBlade >= 30d;
            Set(p, x, y, away < 1.4 || blade || away > 6.0 ? black : yellow);
        }
    }

    Frame(p, steel[0]);
    return p;
}

// A door's lower half: vertical boards in a dark frame, crossed by two rails, the iron handle near
// its top on the left, the side away from the hinge (scripts/Doors.cs draws the left away from it).
static Rgba[] DoorBottom()
{
    Rgba frame = Rgba.Hex(0x5e4220), iron = Rgba.Hex(0x3a3a40), shine = Rgba.Hex(0x9a9aa2);
    Rgba[] p = DoorBoards();
    for (int x = 0; x < Size; x++)
    {
        Set(p, x, 15, frame);
        Set(p, x, 4, frame);
        Set(p, x, 11, frame);
    }

    Stroke(p, iron, (2, 1), (3, 1), (2, 2));
    Stroke(p, shine, (3, 2));
    return p;
}

// A door's upper half: its frame round four panes of clear glass, cut out, under a rail, the boards
// below them.
static Rgba[] DoorTop()
{
    Rgba frame = Rgba.Hex(0x5e4220);
    Rgba[] p = DoorBoards();
    for (int x = 0; x < Size; x++)
    {
        Set(p, x, 0, frame);
        Set(p, x, 11, frame);
    }

    for (int y = 2; y <= 9; y++)
    {
        for (int x = 3; x <= 12; x++)
        {
            Set(p, x, y, x is 7 or 8 || y is 5 or 6 ? frame : Rgba.Clear);
        }
    }

    return p;
}

// A door's boards: four of them upright, each a shade of the planks' wood, between the frame's posts.
static Rgba[] DoorBoards()
{
    Rgba frame = Rgba.Hex(0x5e4220);
    Rgba[] p = Fill(WoodRamp[1]);
    for (int y = 0; y < Size; y++)
    {
        for (int x = 0; x < Size; x++)
        {
            int board = (x - 2) / 3;
            Set(p, x, y, x is < 2 or > 13 ? frame : (x - 2) % 3 == 2 ? WoodRamp[0] : WoodRamp[1 + (board % 2)]);
        }
    }

    Speckle(p, WoodRamp, 3, seed: 81, cells: 1, share: 0.08);
    for (int y = 0; y < Size; y++)
    {
        Stroke(p, frame, (0, y), (1, y), (14, y), (15, y));
    }

    return p;
}

// A door as it is carried: the whole of it, narrow, its window above and its handle at the middle,
// on nothing.
static Rgba[] DoorItem()
{
    Rgba frame = Rgba.Hex(0x5e4220), iron = Rgba.Hex(0x3a3a40), glass = Rgba.Hex(0xb8dcef);
    Rgba[] p = Fill(Rgba.Clear);
    for (int y = 0; y < Size; y++)
    {
        for (int x = 3; x <= 12; x++)
        {
            bool edge = x is 3 or 12 || y is 0 or 15;
            bool pane = y is >= 2 and <= 6 && x is >= 5 and <= 10 && x is not (7 or 8) && y != 4;
            Set(p, x, y, edge ? frame : pane ? glass : y is 8 or 12 ? frame : WoodRamp[1 + ((x - 4) / 3 % 2)]);
        }
    }

    Stroke(p, iron, (5, 9), (5, 10));
    return p;
}

// A ladder: two rails up its sides and four rungs between them, on nothing.
static Rgba[] Ladder()
{
    Rgba[] p = Fill(Rgba.Clear);
    for (int y = 0; y < Size; y++)
    {
        Stroke(p, WoodRamp[2], (2, y), (12, y));
        Stroke(p, WoodRamp[0], (3, y), (13, y));
    }

    foreach (int y in (int[])[2, 6, 10, 14])
    {
        for (int x = 4; x <= 11; x++)
        {
            Set(p, x, y, WoodRamp[3]);
            Set(p, x, y + 1, WoodRamp[1]);
        }
    }

    return p;
}

static Rgba[] Bricks()
{
    Rgba mortar = Rgba.Hex(0xb5ada2);
    Rgba[] p = Fill(mortar);
    for (int row = 0; row < 4; row++)
    {
        int offset = row % 2 == 0 ? 0 : 4;
        for (int brick = -1; brick < 2; brick++)
        {
            int left = offset + (brick * 8);
            int shade = 1 + (int)(Hash(row, brick + 1, 38) % 3);
            for (int y = (row * 4) + 1; y < (row * 4) + 4; y++)
            {
                for (int x = left + 1; x < left + 8; x++)
                {
                    if (x is >= 0 and < Size)
                    {
                        int s = y == (row * 4) + 1 && x == left + 1 ? 3 : y == (row * 4) + 3 ? shade - 1 : shade;
                        Set(p, x, y, BrickRamp[Math.Clamp(s, 0, 3)]);
                    }
                }
            }
        }
    }

    return p;
}

// ---------------------------------------------------------------------------------------------
// Drawing
// ---------------------------------------------------------------------------------------------

// A stage of the cracks: each pixel of them grown by the stage's tenth of their reach, the oldest
// darkest and the newest fainter, on nothing.
static Rgba[] Crack(int stage)
{
    Rgba deep = new(18, 16, 14, 225), fresh = new(18, 16, 14, 140);
    Rgba[] p = Fill(Rgba.Clear);
    List<(int X, int Y, int Time)> grown = CrackPaths();
    float reach = (stage + 1) * (grown.Max(pixel => pixel.Time) + 1) / (float)CrackStages;
    foreach ((int x, int y, int time) in grown.Where(pixel => pixel.Time < reach))
    {
        Set(p, x, y, time < reach - 2 ? deep : fresh);
    }

    return p;
}

// Where the cracks run and when each pixel of them opens: five from the middle, winding out to the
// edges, a short one off some of them, each pixel as many steps from the middle as it took to reach.
static List<(int X, int Y, int Time)> CrackPaths()
{
    var grown = new Dictionary<(int X, int Y), int> { [(7, 7)] = 0, [(8, 8)] = 0 };

    void Grow(int x, int y, double way, int length, int time, int seed, bool branch)
    {
        // Each crack keeps to its own way, bending slowly to one side and wobbling either side of it,
        // so no two run together.
        double bend = ((Hash(0, 6, seed) % 1000 / 1000.0) - 0.5) * 0.12;
        double angle = way;
        for (int step = 0; step < length; step++)
        {
            // A pixel on each step, to whichever of the eight beside it the crack's way is nearest: a
            // line one pixel thin.
            angle = way + (bend * step) + (((Hash(step, 1, seed) % 1000 / 1000.0) - 0.5) * 0.9);
            int toward = ((int)Math.Round(angle / (Math.PI / 4)) % 8 + 8) % 8;
            x += toward is 0 or 1 or 7 ? 1 : toward is 3 or 4 or 5 ? -1 : 0;
            y += toward is 1 or 2 or 3 ? 1 : toward is 5 or 6 or 7 ? -1 : 0;
            (int X, int Y) at = (x, y);
            if (at.X is < 0 or >= Size || at.Y is < 0 or >= Size)
            {
                return;
            }

            if (!grown.TryGetValue(at, out int was) || was > time + step)
            {
                grown[at] = time + step;
            }

            if (!branch && step is 2 or 5 && length - step > 3)
            {
                double side = Hash(step, 2, seed) % 2 == 0 ? 1 : -1;
                Grow(x, y, angle + (side * 0.9), 3 + (int)(Hash(step, 3, seed) % 3), time + step + 1, (seed * 31) + step, branch: true);
            }
        }
    }

    for (int crack = 0; crack < 5; crack++)
    {
        double angle = (crack * Math.Tau / 5) + (((Hash(crack, 4, 41) % 1000 / 1000.0) - 0.5) * 0.6);
        Grow(crack % 2 == 0 ? 7 : 8, crack % 2 == 0 ? 7 : 8, angle, 9 + (int)(Hash(crack, 5, 41) % 3), 1, 100 + crack, branch: false);
    }

    return [.. grown.Select(pixel => (pixel.Key.X, pixel.Key.Y, pixel.Value))];
}

static Rgba[] Fill(Rgba color)
{
    var p = new Rgba[Size * Size];
    Array.Fill(p, color);
    return p;
}

static void Set(Rgba[] p, int x, int y, Rgba color)
{
    if (x is >= 0 and < Size && y is >= 0 and < Size)
    {
        p[(y * Size) + x] = color;
    }
}

static void Stroke(Rgba[] p, Rgba color, params (int X, int Y)[] points)
{
    foreach ((int x, int y) in points) Set(p, x, y, color);
}

// Patches of a ramp's shade over cells of `cells` pixels, a `share` of them: variation in clusters.
static void Speckle(Rgba[] p, Rgba[] ramp, int shade, int seed, int cells, double share = 0.3)
{
    for (int y = 0; y < Size; y += cells)
    {
        for (int x = 0; x < Size; x += cells)
        {
            if (Hash(x, y, seed) % 1000 < share * 1000)
            {
                for (int dy = 0; dy < cells; dy++)
                {
                    for (int dx = 0; dx < cells; dx++)
                    {
                        // A cell's last pixel left out now and then, so patches are not squares.
                        if (cells > 1 && dx == cells - 1 && dy == cells - 1 && Hash(x, y, seed + 1) % 2 == 0) continue;
                        Set(p, x + dx, y + dy, ramp[shade]);
                    }
                }
            }
        }
    }
}

// Short horizontal dots: pebbles, specks.
static void Dots(Rgba[] p, Rgba color, int seed, int count, int length, int top = 0, int bottom = Size - 1)
{
    for (int i = 0; i < count; i++)
    {
        int x = (int)(Hash(i, 0, seed) % Size);
        int y = top + (int)(Hash(i, 1, seed) % (uint)(bottom - top + 1));
        for (int dx = 0; dx < length; dx++) Set(p, x + dx, y, color);
    }
}

static void Frame(Rgba[] p, Rgba color, int every = 1)
{
    for (int i = 0; i < Size; i += every)
    {
        Set(p, i, 0, color);
        Set(p, 0, i, color);
        Set(p, i, Size - 1, color);
        Set(p, Size - 1, i, color);
    }
}

static uint Hash(int x, int y, int seed)
{
    uint h = Mix(Mix(Mix((uint)seed) ^ (uint)x) ^ (uint)y);
    return h;

    static uint Mix(uint value)
    {
        value ^= value >> 16;
        value *= 0x7FEB352Du;
        value ^= value >> 15;
        value *= 0x846CA68Bu;
        value ^= value >> 16;
        return value;
    }
}

readonly record struct Rgba(byte R, byte G, byte B, byte A)
{
    public static Rgba Clear => new(0, 0, 0, 0);

    public static Rgba Hex(uint rgb) => new((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
}

static class Png
{
    // A PNG of 8-bit RGBA, no filtering, one IDAT: as small a writer as the format allows.
    public static byte[] Encode(Rgba[] pixels, int width, int height)
    {
        using var raw = new MemoryStream();
        for (int y = 0; y < height; y++)
        {
            raw.WriteByte(0);
            for (int x = 0; x < width; x++)
            {
                Rgba c = pixels[(y * width) + x];
                raw.Write([c.R, c.G, c.B, c.A]);
            }
        }

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            raw.Position = 0;
            raw.CopyTo(zlib);
        }

        using var png = new MemoryStream();
        png.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
        byte[] header = new byte[13];
        WriteBig(header, 0, (uint)width);
        WriteBig(header, 4, (uint)height);
        header[8] = 8;
        header[9] = 6;
        Chunk(png, "IHDR", header);
        Chunk(png, "IDAT", compressed.ToArray());
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    private static void Chunk(Stream png, string type, byte[] data)
    {
        byte[] length = new byte[4];
        WriteBig(length, 0, (uint)data.Length);
        png.Write(length);
        byte[] typed = [.. type.Select(c => (byte)c), .. data];
        png.Write(typed);
        byte[] crc = new byte[4];
        WriteBig(crc, 0, Crc(typed));
        png.Write(crc);
    }

    private static void WriteBig(byte[] into, int at, uint value)
    {
        into[at] = (byte)(value >> 24);
        into[at + 1] = (byte)(value >> 16);
        into[at + 2] = (byte)(value >> 8);
        into[at + 3] = (byte)value;
    }

    private static uint Crc(byte[] data)
    {
        uint crc = 0xFFFFFFFFu;
        foreach (byte b in data)
        {
            crc ^= b;
            for (int k = 0; k < 8; k++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
        }

        return ~crc;
    }
}

// Four shades a material, dark to light.
static class Palettes
{
    public static Rgba[] Ramp(params uint[] colors) => [.. colors.Select(Rgba.Hex)];

    public static Rgba[] StoneRamp => Ramp(0x5c5d63, 0x6f7077, 0x82838a, 0x9a9ba2);
    public static Rgba[] DirtRamp => Ramp(0x4f321d, 0x664127, 0x7b5032, 0x92623f);
    public static Rgba[] Grass => Ramp(0x3a6421, 0x4a7c2b, 0x5c9435, 0x74ad44);
    public static Rgba[] SnowRamp => Ramp(0xc3cfdb, 0xd9e2eb, 0xebf1f6, 0xffffff);
    public static Rgba[] SandRamp => Ramp(0xbda26a, 0xcdb47c, 0xdcc58d, 0xe9d6a2);
    public static Rgba[] BarkRamp => Ramp(0x3b2714, 0x50361d, 0x664627, 0x7a5631);
    public static Rgba[] WoodRamp => Ramp(0x8b6534, 0xa47a42, 0xbb8f51, 0xcfa463);
    public static Rgba[] PlankRamp => Ramp(0x6e4b26, 0x8a6033, 0xa17240, 0xb7864f);
    public static Rgba[] LeafRamp => Ramp(0x24501a, 0x2f6621, 0x3c7d2a, 0x4f9636);
    public static Rgba[] WaterRamp => Ramp(0x24479e, 0x2d58b6, 0x3769c9, 0x5487dd);
    public static Rgba[] Coal => Ramp(0x18181b, 0x26262b, 0x3a3a41, 0x55555d);
    public static Rgba[] Iron => Ramp(0x9a5e3a, 0xbd7f55, 0xd8a079, 0xecc4a2);
    public static Rgba[] Gold => Ramp(0xb08417, 0xd8ac22, 0xf2d03e, 0xfff17f);
    public static Rgba[] IceRamp => Ramp(0x7da8dc, 0x95bce6, 0xadcff0, 0xcbe3f8);
    public static Rgba[] CactusRamp => Ramp(0x255e24, 0x2f752d, 0x3a8c38, 0x4ea64a);
    public static Rgba[] Red => Ramp(0x8e1c22, 0xc0282d, 0xe2483e, 0xff7a62);
    public static Rgba[] Yellow => Ramp(0xb98a12, 0xe0b41c, 0xf8d838, 0xfff27a);
    public static Rgba[] BrickRamp => Ramp(0x6f2a1f, 0x8e3626, 0xa8432e, 0xc05a3d);
}
