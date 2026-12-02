using System.Numerics;
using Abyss.Core;

namespace AbyssCraft;

/// <summary>
/// The player's life and breath in Survival, as the genre keeps them: twenty half hearts, and fifteen
/// seconds of breath under water. A landing from higher than three blocks takes a half heart for each
/// block further, one in water nothing; a blast takes more the nearer it goes off (<see cref="Blasted"/>);
/// under water the breath runs out, and then two half hearts go every second. Unhurt for four seconds,
/// a half heart comes back every three. At none the player dies: what they carried drops where they
/// fell, and they come back whole on dry land ten to sixteen blocks away, or the nearest further out
/// where none is so near, as at sea. In Creative nothing hurts.
/// </summary>
public static class Health
{
    /// <summary>The most life there is, in half hearts.</summary>
    public const int Most = 20;

    /// <summary>The most breath there is, in seconds under water.</summary>
    public const float MostBreath = 15f;

    // How far a landing may fall unhurt, in meters, and how fast the body falls, to tell how far one fell
    // from how fast it landed: the player's gravity.
    private const float SafeFall = 3f;
    private const float Gravity = 32f;

    // Drowning: how often, and how much.
    private const float DrownEvery = 1f;
    private const int Drowning = 2;

    // Healing: how long unhurt first, then how often.
    private const float HealAfter = 4f;
    private const float HealEvery = 3f;

    // How many seconds of breath come back each second out of water.
    private const float BreathBack = 5f;

    // How far below the world's bottom a fall ends, and how far from where they died the player comes back.
    private const float Void = -48f;
    private const float BackNear = 10f;
    private const float BackFar = 16f;

    // With no dry land so near, how far out it is looked for, a ring this much wider at a time.
    private const float FarthestBack = 256f;
    private const float RingStep = 8f;

    private static float s_sinceHurt;
    private static float s_healWait;
    private static float s_drownWait;
    private static GameRandom s_random = new(20261031);

    /// <summary>Life left, in half hearts, from 0 to <see cref="Most"/>.</summary>
    public static int Life { get; private set; } = Most;

    /// <summary>Breath left, in seconds, from 0 to <see cref="MostBreath"/>.</summary>
    public static float Breath { get; private set; } = MostBreath;

    /// <summary>Whether the head is under water, as the last frame found it.</summary>
    public static bool Under { get; private set; }

    /// <summary>A number that changes whenever the player is hurt or dies: what the HUD reddens by.</summary>
    public static int Hurts { get; private set; }

    /// <summary>Life and breath as a world starts: as it was saved, or whole.</summary>
    public static void Begin(int life, float breath)
    {
        (Life, Breath, Under) = (Math.Clamp(life, 1, Most), Math.Clamp(breath, 0f, MostBreath), false);
        (s_sinceHurt, s_healWait, s_drownWait) = (HealAfter, HealEvery, 0f);
    }

    /// <summary>Takes <paramref name="amount"/> half hearts in Survival, heard and seen; nothing in Creative.</summary>
    public static void Hurt(World world, int amount)
    {
        if (Modes.Creative || amount <= 0 || Life <= 0)
        {
            return;
        }

        Life = Math.Max(0, Life - amount);
        (s_sinceHurt, s_healWait) = (0f, HealEvery);
        Hurts++;
        Sounds.Hurt(world, Players.Eye);
    }

    /// <summary>A landing at <paramref name="speed"/> meters a second down: a half heart for each block fallen past three.</summary>
    public static void Landed(World world, float speed) =>
        Hurt(world, (int)MathF.Floor((speed * speed / (2f * Gravity)) - SafeFall));

    /// <summary>
    /// A blast at <paramref name="at"/>: up to <paramref name="most"/> half hearts at its middle, fewer
    /// the further from it, none from <paramref name="reach"/> on.
    /// </summary>
    public static void Blasted(World world, Vector3 at, float reach, int most)
    {
        float away = Vector3.Distance(Players.Feet + new Vector3(0f, Players.Height / 2f, 0f), at);
        if (away < reach)
        {
            Hurt(world, (int)MathF.Ceiling(most * (1f - (away / reach))));
        }
    }

    /// <summary>
    /// A frame of the world played: breath used under water and got back out of it, drowning, healing,
    /// a fall out of the world's bottom, and death.
    /// </summary>
    /// <param name="world">The world.</param>
    /// <param name="streamer">The blocks, where the player comes back.</param>
    /// <param name="under">Whether the head is under water.</param>
    /// <param name="elapsed">Seconds since the last, which a paused world gives none of.</param>
    public static void Step(World world, Streamer streamer, bool under, float elapsed)
    {
        Under = under;
        if (Players.Feet.Y < Void)
        {
            if (Modes.Creative)
            {
                Players.Respawn(Above(streamer, Players.Feet));
                return;
            }

            Life = 0;
        }

        if (under && !Modes.Creative)
        {
            Breath = MathF.Max(0f, Breath - elapsed);
            s_drownWait -= elapsed;
            if (Breath <= 0f && s_drownWait <= 0f)
            {
                s_drownWait = DrownEvery;
                Hurt(world, Drowning);
            }
        }
        else
        {
            Breath = MathF.Min(MostBreath, Breath + (elapsed * BreathBack));
            s_drownWait = 0f;
        }

        s_sinceHurt += elapsed;
        if (Life is > 0 and < Most && s_sinceHurt >= HealAfter)
        {
            s_healWait -= elapsed;
            if (s_healWait <= 0f)
            {
                Life++;
                s_healWait = HealEvery;
            }
        }

        if (Life <= 0)
        {
            Die(world, streamer);
        }
    }

    // What they carried thrown down where they fell, unless they fell out of the world; and the player
    // back, whole, on dry land near.
    private static void Die(World world, Streamer streamer)
    {
        Vector3 fell = Players.Feet;
        Stack[] carried = Inventory.Empty();
        if (fell.Y >= 0f)
        {
            foreach (Stack stack in carried)
            {
                Drops.Scatter(world, stack, fell + new Vector3(0f, 0.6f, 0f));
            }
        }

        Players.Respawn(Near(streamer, fell));
        (Life, Breath, s_sinceHurt, s_healWait, s_drownWait) = (Most, MostBreath, HealAfter, HealEvery, 0f);
        Hurts++;
        world.Ui.Find<HudView>()?.Say("You died");
        Log.Info($"died at ({fell.X:F0}, {fell.Y:F0}, {fell.Z:F0})");
    }

    // Dry land ten to sixteen blocks from `near` in a way picked at random. None so near, as out at sea,
    // the nearest further out, a ring at a time, so that a player who drowned is not put back on the
    // water over where they fell, to sink and drown again. Above `near` itself where none is made.
    private static Vector3 Near(Streamer streamer, Vector3 near)
    {
        for (int tries = 0; tries < 48; tries++)
        {
            float angle = s_random.Range(0f, MathF.Tau);
            float away = s_random.Range(BackNear, BackFar);
            if (DryLand(streamer, near, angle, away) is Vector3 land)
            {
                return land;
            }
        }

        for (float away = BackFar + RingStep; away <= FarthestBack; away += RingStep)
        {
            // Two blocks or so apart round the ring, starting from a way picked at random.
            int places = (int)MathF.Ceiling(MathF.Tau * away / 2f);
            float start = s_random.Range(0f, MathF.Tau);
            for (int place = 0; place < places; place++)
            {
                if (DryLand(streamer, near, start + (MathF.Tau * place / places), away) is Vector3 land)
                {
                    return land;
                }
            }
        }

        return Above(streamer, near);
    }

    // Where to stand `away` blocks from `near` the way `angle` points, if it is dry land: a column made,
    // whose top is no water and no tree; standing in a plant on the ground there.
    private static Vector3? DryLand(Streamer streamer, Vector3 near, float angle, float away)
    {
        int x = (int)MathF.Floor(near.X + (MathF.Cos(angle) * away));
        int z = (int)MathF.Floor(near.Z + (MathF.Sin(angle) * away));
        int top = streamer.TopAt(x, z);
        if (top < 0 || top >= Column.Height - 2)
        {
            return null;
        }

        BlockKind ground = Blocks.Of(streamer.BlockAt(x, top, z));
        if (ground.Id is Block.Water or Block.Leaves or Block.Log or Block.Cactus or Block.Nuke or Block.DoorTop)
        {
            return null;
        }

        return new Vector3(x + 0.5f, ground.Solid ? top + 1f : top, z + 0.5f);
    }

    // On top of what is at `near`'s column, or at the world's bottom where nothing is.
    private static Vector3 Above(Streamer streamer, Vector3 near)
    {
        int top = streamer.TopAt((int)MathF.Floor(near.X), (int)MathF.Floor(near.Z));
        return new Vector3(near.X, Math.Max(top + 1, 1), near.Z);
    }
}
