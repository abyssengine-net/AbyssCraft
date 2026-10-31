using System.IO.Compression;
using System.Numerics;
using System.Text.Json;
using Abyss.Core;

namespace AbyssCraft;

/// <summary>A world saved: its folder, what it is called, its seed, when it was made and last played, the time of day, and its mode.</summary>
public sealed record WorldInfo(string Folder, string Name, int Seed, DateTime Created, DateTime Played, float Time = Sky.Morning, Mode Mode = Mode.Survival);

/// <summary>
/// Where the player was in a world, which way they looked, what they carried, whether they flew, and
/// how much life (half hearts) and breath (seconds) they had.
/// </summary>
public sealed record PlayerState(Vector3 Feet, float Yaw, float Pitch, int Selected, Stack[] Slots, bool Flying = false, int Life = Health.Most, float Breath = Health.MostBreath);

/// <summary>A block's item lying in a world (<see cref="Drops"/>): what, how many, where, and how long it has lain.</summary>
public sealed record DropState(Block Block, int Count, Vector3 At, float Age);

/// <summary>A bomb armed in a world (<see cref="Nukes"/>): where, and how many seconds it has left.</summary>
public sealed record ArmedState(int X, int Y, int Z, float Left);

/// <summary>A door in a world (<see cref="Doors"/>): its lower half's cell, the way it faces, and whether it is open.</summary>
public sealed record DoorState(int X, int Y, int Z, int FacingX, int FacingZ, bool Open);

/// <summary>
/// A world kept in the player's data folder, under <c>worlds/</c>, a folder each: <c>world.json</c>
/// with its name, seed, times, mode, the player, the items lying about, the bombs armed and the doors, and
/// <c>chunks/</c> with each column changed since it was made, compressed. A column never changed is
/// not kept, as the seed makes it again the same.
/// </summary>
/// <remarks>
/// Each file is written beside itself and moved over the old one once whole, so a game stopped while
/// it saves loses nothing. A column is read on a worker thread as it is made, and written on the
/// engine's as it is let go of.
/// </remarks>
public sealed class WorldSave
{
    private const string WorldsFolder = "worlds";
    private const string WorldFile = "world.json";
    private const string ChunksFolder = "chunks";

    private WorldSave(string root, WorldInfo info)
    {
        Root = root;
        Info = info;
    }

    /// <summary>Its folder, whole.</summary>
    public string Root { get; }

    /// <summary>What it is.</summary>
    public WorldInfo Info { get; private set; }

    /// <summary>The worlds saved, the last played first; none where the game keeps no data.</summary>
    public static IReadOnlyList<WorldInfo> List(World world)
    {
        if (Worlds(world) is not string folder || !Directory.Exists(folder))
        {
            return [];
        }

        List<WorldInfo> found = [];
        foreach (string each in Directory.GetDirectories(folder))
        {
            try
            {
                found.Add(ReadInfo(each, out _, out _, out _, out _));
            }
            catch (Exception unread) when (unread is IOException or JsonException or InvalidDataException or KeyNotFoundException or FormatException)
            {
                Log.Warning($"the world in {Path.GetFileName(each)} could not be read, so it is not listed: {unread.Message}");
            }
        }

        return [.. found.OrderByDescending(info => info.Played)];
    }

    /// <summary>Makes a new world called <paramref name="name"/> of <paramref name="seed"/>, played in <paramref name="mode"/>, in a folder named for it.</summary>
    /// <exception cref="InvalidOperationException">The game keeps no data.</exception>
    public static WorldSave Create(World world, string name, int seed, Mode mode)
    {
        string folder = Worlds(world) ?? throw new InvalidOperationException("the game keeps no data, so a world cannot be saved");
        string stem = string.Concat(name.Trim().Select(c => char.IsLetterOrDigit(c) ? c : '-')).Trim('-');
        stem = stem.Length == 0 ? "world" : stem[..Math.Min(stem.Length, 32)];
        string root = Path.Combine(folder, stem);
        for (int more = 2; Directory.Exists(root); more++)
        {
            root = Path.Combine(folder, $"{stem}-{more}");
        }

        Directory.CreateDirectory(Path.Combine(root, ChunksFolder));
        DateTime now = DateTime.UtcNow;
        var save = new WorldSave(root, new WorldInfo(Path.GetFileName(root), name.Trim().Length > 0 ? name.Trim() : "World", seed, now, now, Mode: mode));
        save.Write(null, Sky.Morning, mode: mode);
        return save;
    }

    /// <summary>Opens a world listed, with where the player was in it, none for a world never played, the items lying in it, the bombs armed and the doors.</summary>
    /// <exception cref="IOException">It cannot be read.</exception>
    public static WorldSave Open(World world, WorldInfo info, out PlayerState? player, out IReadOnlyList<DropState> drops, out IReadOnlyList<ArmedState> armed, out IReadOnlyList<DoorState> doors)
    {
        string root = Path.Combine(Worlds(world) ?? throw new IOException("the game keeps no data"), info.Folder);
        WorldInfo read = ReadInfo(root, out player, out drops, out armed, out doors);
        Directory.CreateDirectory(Path.Combine(root, ChunksFolder));
        return new WorldSave(root, read);
    }

    /// <summary>Deletes a world listed, all of it.</summary>
    public static void Delete(World world, WorldInfo info)
    {
        if (Worlds(world) is string folder && Path.Combine(folder, info.Folder) is { } root && Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>A column as it was saved, or null where it never was: from any thread.</summary>
    public Column? ReadColumn(int x, int z)
    {
        string file = ChunkFile(x, z);
        if (!File.Exists(file))
        {
            return null;
        }

        try
        {
            using FileStream stream = File.OpenRead(file);
            using var unpacked = new BrotliStream(stream, CompressionMode.Decompress);
            using var bytes = new MemoryStream();
            unpacked.CopyTo(bytes);
            var column = new Column(x, z);
            column.Read(bytes.GetBuffer().AsSpan(0, (int)bytes.Length));
            return column;
        }
        catch (Exception unread) when (unread is IOException or InvalidDataException)
        {
            Log.Warning($"column ({x}, {z}) could not be read, so it is made again from the seed: {unread.Message}");
            return null;
        }
    }

    /// <summary>Saves a column, compressed.</summary>
    public void WriteColumn(Column column)
    {
        using var packed = new MemoryStream();
        using (var compressing = new BrotliStream(packed, CompressionLevel.Fastest, leaveOpen: true))
        {
            compressing.Write(column.Bytes);
        }

        Replace(ChunkFile(column.X, column.Z), packed.GetBuffer().AsSpan(0, (int)packed.Length));
    }

    /// <summary>
    /// Saves what the world is, its time of day, its mode (as it was, where none is given), where the
    /// player is in it, the items lying in it, the bombs armed and the doors, played now.
    /// </summary>
    public void Write(PlayerState? player, float time, IReadOnlyList<DropState>? drops = null, Mode? mode = null, IReadOnlyList<ArmedState>? armed = null, IReadOnlyList<DoorState>? doors = null)
    {
        Info = Info with { Played = DateTime.UtcNow, Time = time, Mode = mode ?? Info.Mode };
        using var text = new MemoryStream();
        using (var json = new Utf8JsonWriter(text, new JsonWriterOptions { Indented = true }))
        {
            json.WriteStartObject();
            json.WriteNumber("version", 1);
            json.WriteString("name", Info.Name);
            json.WriteNumber("seed", Info.Seed);
            json.WriteString("created", Info.Created);
            json.WriteString("played", Info.Played);
            json.WriteNumber("time", Info.Time);
            json.WriteString("mode", Info.Mode == Mode.Creative ? "creative" : "survival");
            if (player is not null)
            {
                json.WriteStartObject("player");
                json.WriteNumber("x", player.Feet.X);
                json.WriteNumber("y", player.Feet.Y);
                json.WriteNumber("z", player.Feet.Z);
                json.WriteNumber("yaw", player.Yaw);
                json.WriteNumber("pitch", player.Pitch);
                json.WriteNumber("selected", player.Selected);
                json.WriteBoolean("flying", player.Flying);
                json.WriteNumber("life", player.Life);
                json.WriteNumber("breath", player.Breath);
                json.WriteStartArray("slots");
                foreach (Stack stack in player.Slots)
                {
                    json.WriteStartArray();
                    json.WriteStringValue(stack.IsEmpty ? nameof(Block.Air) : stack.Block.ToString());
                    json.WriteNumberValue(stack.IsEmpty ? 0 : stack.Count);
                    json.WriteEndArray();
                }

                json.WriteEndArray();
                json.WriteEndObject();
            }

            // Each item as [block, count, x, y, z, seconds lain].
            if (drops is { Count: > 0 })
            {
                json.WriteStartArray("drops");
                foreach (DropState drop in drops)
                {
                    json.WriteStartArray();
                    json.WriteStringValue(drop.Block.ToString());
                    json.WriteNumberValue(drop.Count);
                    json.WriteNumberValue(drop.At.X);
                    json.WriteNumberValue(drop.At.Y);
                    json.WriteNumberValue(drop.At.Z);
                    json.WriteNumberValue(drop.Age);
                    json.WriteEndArray();
                }

                json.WriteEndArray();
            }

            // Each bomb as [x, y, z, seconds left].
            if (armed is { Count: > 0 })
            {
                json.WriteStartArray("nukes");
                foreach (ArmedState bomb in armed)
                {
                    json.WriteStartArray();
                    json.WriteNumberValue(bomb.X);
                    json.WriteNumberValue(bomb.Y);
                    json.WriteNumberValue(bomb.Z);
                    json.WriteNumberValue(bomb.Left);
                    json.WriteEndArray();
                }

                json.WriteEndArray();
            }

            // Each door as [x, y, z, facing x, facing z, 1 open or 0 shut].
            if (doors is { Count: > 0 })
            {
                json.WriteStartArray("doors");
                foreach (DoorState door in doors)
                {
                    json.WriteStartArray();
                    json.WriteNumberValue(door.X);
                    json.WriteNumberValue(door.Y);
                    json.WriteNumberValue(door.Z);
                    json.WriteNumberValue(door.FacingX);
                    json.WriteNumberValue(door.FacingZ);
                    json.WriteNumberValue(door.Open ? 1 : 0);
                    json.WriteEndArray();
                }

                json.WriteEndArray();
            }

            json.WriteEndObject();
        }

        Replace(Path.Combine(Root, WorldFile), text.GetBuffer().AsSpan(0, (int)text.Length));
    }

    private string ChunkFile(int x, int z) => Path.Combine(Root, ChunksFolder, $"{x}.{z}.bin");

    private static string? Worlds(World world) => world.Preferences.Folder is string folder ? Path.Combine(folder, WorldsFolder) : null;

    // A world played before there were modes is Survival.
    private static WorldInfo ReadInfo(string root, out PlayerState? player, out IReadOnlyList<DropState> drops, out IReadOnlyList<ArmedState> armed, out IReadOnlyList<DoorState> doors)
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root, WorldFile)));
        JsonElement json = document.RootElement;
        var info = new WorldInfo(
            Path.GetFileName(root),
            json.GetProperty("name").GetString() ?? "World",
            json.GetProperty("seed").GetInt32(),
            json.GetProperty("created").GetDateTime(),
            json.GetProperty("played").GetDateTime(),
            json.TryGetProperty("time", out JsonElement time) && time.TryGetSingle(out float day) ? day % 1f : Sky.Morning,
            json.TryGetProperty("mode", out JsonElement mode) && mode.GetString() == "creative" ? Mode.Creative : Mode.Survival);

        var bombs = new List<ArmedState>();
        if (json.TryGetProperty("nukes", out JsonElement nukes) && nukes.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement bomb in nukes.EnumerateArray())
            {
                if (bomb.ValueKind == JsonValueKind.Array && bomb.GetArrayLength() >= 4
                    && bomb[0].TryGetInt32(out int x) && bomb[1].TryGetInt32(out int y) && bomb[2].TryGetInt32(out int z) && bomb[3].TryGetSingle(out float left))
                {
                    bombs.Add(new ArmedState(x, y, z, left));
                }
            }
        }

        armed = bombs;

        var kept = new List<DoorState>();
        if (json.TryGetProperty("doors", out JsonElement hung) && hung.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement door in hung.EnumerateArray())
            {
                if (door.ValueKind == JsonValueKind.Array && door.GetArrayLength() >= 6
                    && door[0].TryGetInt32(out int x) && door[1].TryGetInt32(out int y) && door[2].TryGetInt32(out int z)
                    && door[3].TryGetInt32(out int fx) && door[4].TryGetInt32(out int fz) && Math.Abs(fx) + Math.Abs(fz) == 1
                    && door[5].TryGetInt32(out int open))
                {
                    kept.Add(new DoorState(x, y, z, fx, fz, open != 0));
                }
            }
        }

        doors = kept;

        var lying = new List<DropState>();
        if (json.TryGetProperty("drops", out JsonElement items) && items.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in items.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Array && item.GetArrayLength() >= 6
                    && Enum.TryParse(item[0].GetString(), out Block block) && block != Block.Air
                    && item[1].TryGetInt32(out int count) && count > 0)
                {
                    lying.Add(new DropState(block, Math.Min(count, Inventory.Most), new Vector3(item[2].GetSingle(), item[3].GetSingle(), item[4].GetSingle()), item[5].GetSingle()));
                }
            }
        }

        drops = lying;
        player = null;
        if (json.TryGetProperty("player", out JsonElement saved))
        {
            var slots = new Stack[Inventory.Size];
            int at = 0;
            foreach (JsonElement slot in saved.GetProperty("slots").EnumerateArray())
            {
                if (at < slots.Length && Enum.TryParse(slot[0].GetString(), out Block block))
                {
                    slots[at] = new Stack(block, Math.Clamp(slot[1].GetInt32(), 0, Inventory.Most));
                }

                at++;
            }

            player = new PlayerState(
                new Vector3(saved.GetProperty("x").GetSingle(), saved.GetProperty("y").GetSingle(), saved.GetProperty("z").GetSingle()),
                saved.GetProperty("yaw").GetSingle(),
                saved.GetProperty("pitch").GetSingle(),
                saved.GetProperty("selected").GetInt32(),
                slots,
                saved.TryGetProperty("flying", out JsonElement flying) && flying.ValueKind == JsonValueKind.True,
                saved.TryGetProperty("life", out JsonElement life) && life.TryGetInt32(out int left) ? Math.Clamp(left, 1, Health.Most) : Health.Most,
                saved.TryGetProperty("breath", out JsonElement breath) && breath.TryGetSingle(out float held) ? Math.Clamp(held, 0f, Health.MostBreath) : Health.MostBreath);
        }

        return info;
    }

    // Written beside itself and moved over what was there once whole.
    private static void Replace(string file, ReadOnlySpan<byte> bytes)
    {
        string writing = file + ".writing";
        using (FileStream stream = File.Create(writing))
        {
            stream.Write(bytes);
        }

        File.Move(writing, file, overwrite: true);
    }
}
