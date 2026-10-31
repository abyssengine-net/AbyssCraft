using System.Numerics;
using System.Text.Json;
using Abyss.Core;
using Abyss.Physics3D;

namespace AbyssCraft;

/// <summary>
/// A world being played: its save, its terrain and the streamer that makes and draws it round the
/// player. Begun from the title — a world made new, or one saved, where the player was and what they
/// carried given back — saved as it goes, and ended, saved, as it is left.
/// </summary>
public sealed class Session
{
    private readonly World _world;

    private Session(World world, WorldSave save, Streamer streamer)
    {
        _world = world;
        Saved = save;
        Streamer = streamer;
    }

    /// <summary>Where it is kept.</summary>
    public WorldSave Saved { get; }

    /// <summary>What makes and draws it.</summary>
    public Streamer Streamer { get; }

    /// <summary>
    /// Begins playing <paramref name="start"/>: a new world made and saved at once, or a saved one
    /// opened; the player put on the nearest dry land to its middle, or where they were. Null where
    /// the save cannot be made or read, which is said.
    /// </summary>
    public static Session? Begin(World world, BlockAtlas atlas, Physics3D physics, WorldStart start)
    {
        WorldSave save;
        PlayerState? player = null;
        IReadOnlyList<DropState> drops = [];
        IReadOnlyList<ArmedState> armed = [];
        IReadOnlyList<DoorState> doors = [];
        try
        {
            save = start.Saved is WorldInfo info
                ? WorldSave.Open(world, info, out player, out drops, out armed, out doors)
                : WorldSave.Create(world, start.Name ?? "New World", start.Seed, start.Mode);
        }
        catch (Exception failed) when (failed is IOException or UnauthorizedAccessException or InvalidOperationException or JsonException or KeyNotFoundException or FormatException)
        {
            Log.Error($"the world could not be {(start.Saved is null ? "made" : "opened")}: {failed.Message}");
            return null;
        }

        var terrain = new Terrain(save.Info.Seed);
        var streamer = new Streamer(world, atlas, terrain, physics, save)
        {
            ViewDistance = world.Preferences.Use<GameSettings>().ViewDistance,
        };

        // A new world's player starts with nothing: what Survival has is dug, and Creative has it all.
        Sea.Clear();
        Inventory.Clear();
        if (player is not null)
        {
            Inventory.Restore(player.Slots, player.Selected);
        }

        Modes.Begin(save.Info.Mode);
        Health.Begin(player?.Life ?? Health.Most, player?.Breath ?? Health.MostBreath);
        Players.Arrive(Land(terrain), player);
        Drops.Clear(world);
        Drops.Restore(world, drops);
        Nukes.Clear(world);
        Nukes.Restore(armed);
        Doors.Clear(world);
        Doors.Restore(doors);
        Sky.Time = save.Info.Time;
        Log.Info($"playing {save.Info.Name} in {Modes.Name(save.Info.Mode)}, seed {save.Info.Seed}, {(player is null ? "new" : "as it was left")}");
        return new Session(world, save, streamer);
    }

    /// <summary>Saves it: every column changed, its mode, where the player is, what they carry and how they are, the items lying about, the bombs armed and the doors.</summary>
    public void Save()
    {
        try
        {
            int columns = Streamer.SaveEdited();
            var player = new PlayerState(Players.Feet, Players.Yaw, Players.Pitch, Inventory.Selected, Inventory.Snapshot(), Players.Flying, Health.Life, Health.Breath);
            Saved.Write(player, Sky.Time, Drops.Saved, Modes.Current, Nukes.Saved, Doors.Saved);
            Log.Info($"saved {Saved.Info.Name}: {columns} columns changed");
        }
        catch (Exception failed) when (failed is IOException or UnauthorizedAccessException)
        {
            Log.Error($"{Saved.Info.Name} could not be saved: {failed.Message}");
        }
    }

    /// <summary>Ends it: saved, and every entity and mesh of it let go of.</summary>
    public void End()
    {
        Save();
        Streamer.Dispose();
        Hands.Hide(_world);
        Drops.Clear(_world);
        Rockets.Clear(_world);
        Nukes.Clear(_world);
        Doors.Clear(_world);
        Sky.Hide(_world);
        Clouds.Hide(_world);
    }

    // The nearest dry land to the middle of the world, found outward in rings: where a new world's
    // player starts.
    private static Vector3 Land(Terrain terrain)
    {
        for (int ring = 0; ring <= 512; ring += 4)
        {
            for (int x = -ring; x <= ring; x += 4)
            {
                foreach (int z in new[] { -ring, ring })
                {
                    if (terrain.HeightAt(x, z) > Terrain.SeaLevel)
                    {
                        return new Vector3(x + 0.5f, terrain.HeightAt(x, z) + 1f, z + 0.5f);
                    }
                }
            }

            for (int z = -ring + 4; z < ring; z += 4)
            {
                foreach (int x in new[] { -ring, ring })
                {
                    if (terrain.HeightAt(x, z) > Terrain.SeaLevel)
                    {
                        return new Vector3(x + 0.5f, terrain.HeightAt(x, z) + 1f, z + 0.5f);
                    }
                }
            }
        }

        return new Vector3(0.5f, terrain.HeightAt(0, 0) + 1f, 0.5f);
    }
}
