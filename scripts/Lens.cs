using System.Numerics;
using Abyss.Core;

namespace AbyssCraft;

/// <summary>
/// What the camera draws over the world, each switched in the settings: bloom, so what is drawn
/// brighter than white — the sun, a blast's fire, a bomb's flash — spreads a glow while the rest
/// stays as drawn; and depth of field, sharp where the crosshair is and blurring nearer and farther,
/// the focus following what is looked at as a camera's autofocus does.
/// </summary>
public static class Lens
{
    // Only what is brighter than white glows, added over the world as drawn.
    private static readonly CameraBloom Glow = CameraBloom.Natural with
    {
        Intensity = 0.3f,
        Threshold = 1f,
        ThresholdSoftness = 0.2f,
        Composite = BloomComposite.Additive,
    };

    // The lens's f-number: far wider than a real camera's, whose view as wide as the game's keeps all
    // but the nearest sharp. Focused four blocks away, the horizon blurs about ten pixels at 1080p.
    private const float FStops = 0.25f;

    // How quickly the focus follows what is looked at, in a fifth of a second or so.
    private const float FocusSpeed = 10f;

    // The nearest the focus comes, in meters.
    private const float Nearest = 0.3f;

    private static float s_focus;

    /// <summary>Whether what is brighter than white glows: the settings' Bloom.</summary>
    public static bool Bloom { get; set; } = true;

    /// <summary>Whether what is out of focus blurs: the settings' Depth of Field.</summary>
    public static bool DepthOfField { get; set; }

    /// <summary>Where the focus was is forgotten, as a game on its own starts.</summary>
    public static void Reset() => (s_focus, Bloom, DepthOfField) = (0f, true, false);

    /// <summary>
    /// A frame of the lens: the camera's bloom as the settings say, and with <paramref name="streamer"/>'s
    /// world played, its depth of field, focused a little nearer or farther toward what the crosshair
    /// is on; none at the title. Told every frame, which writes nothing that is so already.
    /// </summary>
    public static void Step(World world, Streamer? streamer)
    {
        ulong camera = Players.Camera;
        if (camera == 0)
        {
            return;
        }

        world.SetBloom(camera, Bloom ? Glow : null);

        if (!DepthOfField || streamer is null)
        {
            world.SetDepthOfField(camera, null);
            s_focus = 0f;
            return;
        }

        // The sky as far as the world is drawn, so it blurs as the world's edge does.
        float far = streamer.ViewDistance * Column.Size;
        float wanted = Seen(streamer, Players.Eye, Players.Facing, far);

        // Eased by how many times nearer or farther, as a lens's focus turns: a block to the horizon
        // as quickly as one block to the next.
        float follow = 1f - MathF.Exp(-FocusSpeed * world.Time.UnscaledDeltaTime);
        s_focus = s_focus <= 0f ? wanted : MathF.Exp(MathF.Log(s_focus) + ((MathF.Log(wanted) - MathF.Log(s_focus)) * follow));
        world.SetDepthOfField(camera, CameraDepthOfField.Focused(s_focus, FStops, DepthOfFieldMode.Bokeh, far));
    }

    // How far the eye at `from` sees along `way`: to the first block drawn, the water's surface among
    // them but for an eye in water, which sees through it; or `far`, where nothing is. Stepped from
    // block to block as the hands' ray is (Hands.Cast).
    private static float Seen(Streamer streamer, Vector3 from, Vector3 way, float far)
    {
        (int x, int y, int z) = ((int)MathF.Floor(from.X), (int)MathF.Floor(from.Y), (int)MathF.Floor(from.Z));
        bool inWater = streamer.BlockAt(x, y, z) == Block.Water;
        (int stepX, float nextX, float eachX) = Hands.Axis(from.X, way.X, x);
        (int stepY, float nextY, float eachY) = Hands.Axis(from.Y, way.Y, y);
        (int stepZ, float nextZ, float eachZ) = Hands.Axis(from.Z, way.Z, z);
        float travelled = 0f;
        while (travelled <= far)
        {
            Block block = streamer.BlockAt(x, y, z);
            if (Blocks.Of(block).Shape != BlockShape.None && !(inWater && block == Block.Water))
            {
                return MathF.Max(travelled, Nearest);
            }

            if (nextX < nextY && nextX < nextZ)
            {
                (x, travelled, nextX) = (x + stepX, nextX, nextX + eachX);
            }
            else if (nextY < nextZ)
            {
                (y, travelled, nextY) = (y + stepY, nextY, nextY + eachY);
            }
            else
            {
                (z, travelled, nextZ) = (z + stepZ, nextZ, nextZ + eachZ);
            }
        }

        return far;
    }
}
