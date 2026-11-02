using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using Abyss.Core;

namespace AbyssCraft;

/// <summary>
/// The debug screen, <c>ui/debug.ui</c>, shown with F3 while a world is played: on the left where
/// the player is, which way it faces, what it looks at and how the game keeps up; on the right what
/// the game runs on. Written again ten times a second, in English numbers whatever the system's.
/// </summary>
partial class DebugScreen
{
    // How often the lines are written again, in seconds.
    private const float Every = 0.1f;

    private EngineAbout? _about;
    private float _since = Every;
    private float _slowest;

    /// <summary>Counts this frame, and writes the lines again once they are due.</summary>
    internal void Step(World world)
    {
        float frame = world.Time.UnscaledDeltaTime;
        _slowest = MathF.Max(_slowest, frame);
        _since += frame;
        if (_since < Every)
        {
            return;
        }

        _since = 0f;
        _about ??= world.About();
        Left.SetText(string.Join('\n', Where(world)));
        Right.SetText(string.Join('\n', RunsOn(world, _about)));
        _slowest = 0f;
    }

    private IEnumerable<string> Where(World world)
    {
        CultureInfo english = CultureInfo.InvariantCulture;
        float rate = world.Display.FrameRate;
        yield return $"{world.Application.Product} {world.Application.Version}";
        yield return string.Create(english, $"{rate:F0} fps, {(rate > 0f ? 1000f / rate : 0f):F1} ms a frame, slowest {_slowest * 1000f:F1}");
        yield return string.Empty;

        Vector3 feet = Players.Feet;
        (int x, int y, int z) = ((int)MathF.Floor(feet.X), (int)MathF.Floor(feet.Y), (int)MathF.Floor(feet.Z));
        yield return string.Create(english, $"XYZ: {feet.X:F3} / {feet.Y:F3} / {feet.Z:F3}");
        yield return string.Create(english, $"Block: {x} {y} {z}");
        yield return string.Create(english, $"Column: {(int)MathF.Floor(feet.X / Column.Size)} {(int)MathF.Floor(feet.Z / Column.Size)}, section {(int)MathF.Floor(feet.Y / Column.SectionHeight)}");
        yield return string.Create(english, $"Facing: {Cardinal(Players.Facing)} ({Turned(Players.Yaw):F1} / {Players.Pitch:F1})");
        yield return $"Moving: {Moving()}";
        yield return string.Create(english, $"Time: {Sky.Clock}, daylight {Sky.Daylight * 100f:F0}%");
        yield return $"Biome: {Game.Streamer?.Terrain.BiomeAt(x, z).ToString() ?? "none"}";
        yield return string.Empty;

        Streamer? streamer = Game.Streamer;
        yield return Hands.Looked is Target looked && streamer is not null
            ? string.Create(english, $"Looking at: {Blocks.Of(streamer.BlockAt(looked.X, looked.Y, looked.Z)).Name} at {looked.X} {looked.Y} {looked.Z}")
            : "Looking at: nothing in reach";
        yield return string.Create(english, $"Sections: {streamer?.Sections ?? 0}, {streamer?.Unseen ?? 0} unseen, {world.VisibleCount()} drawn, view distance {streamer?.ViewDistance ?? 0}");
        if (Game.Session is Session session)
        {
            yield return string.Create(english, $"World: {session.Saved.Info.Name}, seed {session.Saved.Info.Seed}");
        }
    }

    private static IEnumerable<string> RunsOn(World world, EngineAbout about)
    {
        CultureInfo english = CultureInfo.InvariantCulture;
        yield return $"AbyssEngine {EngineVersion.Current}, Bevy {about.Bevy}";
        yield return RuntimeInformation.FrameworkDescription;
        yield return RuntimeInformation.OSDescription;
        yield return string.Create(english, $"{Environment.ProcessorCount} threads");
        yield return string.Create(english, $"Memory: {Environment.WorkingSet / (1024 * 1024)} MB, {GC.GetTotalMemory(false) / (1024 * 1024)} MB of it C#'s");
        yield return string.Empty;
        yield return about.Adapter ?? "No GPU";
        yield return about.Backend ?? string.Empty;
        GameDisplay display = world.Display;
        yield return string.Create(english, $"{display.Mode}, VSync {(display.VSync ? "on" : "off")}, {(display.FrameRateCap == 0 ? "no frame cap" : $"capped at {display.FrameRateCap}")}");
    }

    // Which way the player faces along the ground, as the genre names it: north toward -Z.
    private static string Cardinal(Vector3 facing) => MathF.Abs(facing.Z) >= MathF.Abs(facing.X)
        ? facing.Z < 0f ? "north (toward -Z)" : "south (toward +Z)"
        : facing.X > 0f ? "east (toward +X)" : "west (toward -X)";

    // The yaw turned into -180 to 180 degrees, as many turns as the mouse made taken away.
    private static float Turned(float yaw)
    {
        float turned = yaw % 360f;
        return turned >= 180f ? turned - 360f : turned < -180f ? turned + 360f : turned;
    }

    private static string Moving() =>
        Players.Flying ? "flying"
        : Players.Swimming ? "swimming"
        : Players.Climbing ? "climbing"
        : Players.Crouching ? "crouching"
        : Players.Sprinting > 0.5f ? "sprinting"
        : "walking";
}
