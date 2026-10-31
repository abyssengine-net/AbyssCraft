using System.Numerics;
using Abyss.Core;

namespace AbyssCraft;

/// <summary>
/// The sounds of the world: a block broken, put down and walked on, by what it is made of; water
/// splashed into; a menu's button clicked; the player hurt; a bomb counting down and going off; a door
/// opened and shut. Made
/// by tools/BlockSounds.cs, four of each but glass's three, water's two and the player's three, one
/// picked at random and played a little higher or lower each time, so none is heard twice the same.
/// A block's sounds are where it is, heard out to 16 blocks.
/// </summary>
public static class Sounds
{
    // What a block sounds like, broken and walked on.
    private enum Material
    {
        Stone,
        Wood,
        Dirt,
        Gravel,
        Grass,
        Sand,
        Snow,
    }

    private static AudioClipId[][] s_digs = [];
    private static AudioClipId[][] s_steps = [];
    private static AudioClipId[] s_glass = [];
    private static AudioClipId[] s_splashes = [];
    private static AudioClipId[] s_pickups = [];
    private static AudioClipId[] s_launches = [];
    private static AudioClipId[] s_explosions = [];
    private static AudioClipId[] s_hurts = [];
    private static AudioClipId[] s_beeps = [];
    private static AudioClipId[] s_nukes = [];
    private static AudioClipId[] s_doorOpens = [];
    private static AudioClipId[] s_doorShuts = [];
    private static AudioClipId s_click;
    private static GameRandom s_random = new(20261030);
    private static World? s_world;

    /// <summary>Starts loading every sound; each plays from when it has landed.</summary>
    public static void Load(World world)
    {
        s_world = world;
        AudioClipId[] Load(params AudioAddress[] clips) => [.. clips.Select(world.LoadAudioClip)];

        s_digs =
        [
            Load(Addresses.Sounds.StoneDig1, Addresses.Sounds.StoneDig2, Addresses.Sounds.StoneDig3, Addresses.Sounds.StoneDig4),
            Load(Addresses.Sounds.WoodDig1, Addresses.Sounds.WoodDig2, Addresses.Sounds.WoodDig3, Addresses.Sounds.WoodDig4),
            Load(Addresses.Sounds.DirtDig1, Addresses.Sounds.DirtDig2, Addresses.Sounds.DirtDig3, Addresses.Sounds.DirtDig4),
            Load(Addresses.Sounds.GravelDig1, Addresses.Sounds.GravelDig2, Addresses.Sounds.GravelDig3, Addresses.Sounds.GravelDig4),
            Load(Addresses.Sounds.GrassDig1, Addresses.Sounds.GrassDig2, Addresses.Sounds.GrassDig3, Addresses.Sounds.GrassDig4),
            Load(Addresses.Sounds.SandDig1, Addresses.Sounds.SandDig2, Addresses.Sounds.SandDig3, Addresses.Sounds.SandDig4),
            Load(Addresses.Sounds.SnowDig1, Addresses.Sounds.SnowDig2, Addresses.Sounds.SnowDig3, Addresses.Sounds.SnowDig4),
        ];
        s_steps =
        [
            Load(Addresses.Sounds.StoneStep1, Addresses.Sounds.StoneStep2, Addresses.Sounds.StoneStep3, Addresses.Sounds.StoneStep4),
            Load(Addresses.Sounds.WoodStep1, Addresses.Sounds.WoodStep2, Addresses.Sounds.WoodStep3, Addresses.Sounds.WoodStep4),
            Load(Addresses.Sounds.DirtStep1, Addresses.Sounds.DirtStep2, Addresses.Sounds.DirtStep3, Addresses.Sounds.DirtStep4),
            Load(Addresses.Sounds.GravelStep1, Addresses.Sounds.GravelStep2, Addresses.Sounds.GravelStep3, Addresses.Sounds.GravelStep4),
            Load(Addresses.Sounds.GrassStep1, Addresses.Sounds.GrassStep2, Addresses.Sounds.GrassStep3, Addresses.Sounds.GrassStep4),
            Load(Addresses.Sounds.SandStep1, Addresses.Sounds.SandStep2, Addresses.Sounds.SandStep3, Addresses.Sounds.SandStep4),
            Load(Addresses.Sounds.SnowStep1, Addresses.Sounds.SnowStep2, Addresses.Sounds.SnowStep3, Addresses.Sounds.SnowStep4),
        ];
        s_glass = Load(Addresses.Sounds.GlassBreak1, Addresses.Sounds.GlassBreak2, Addresses.Sounds.GlassBreak3);
        s_splashes = Load(Addresses.Sounds.Splash1, Addresses.Sounds.Splash2);
        s_pickups = Load(Addresses.Sounds.Pickup);
        s_launches = Load(Addresses.Sounds.Launch);
        s_explosions = Load(Addresses.Sounds.Explosion1, Addresses.Sounds.Explosion2);
        s_hurts = Load(Addresses.Sounds.Hurt1, Addresses.Sounds.Hurt2, Addresses.Sounds.Hurt3);
        s_beeps = Load(Addresses.Sounds.Beep);
        s_nukes = Load(Addresses.Sounds.Nuke);
        s_doorOpens = Load(Addresses.Sounds.DoorOpen);
        s_doorShuts = Load(Addresses.Sounds.DoorClose);
        s_click = world.LoadAudioClip(Addresses.Sounds.Click);
        s_random = new GameRandom(20261030);
    }

    /// <summary>A block broken at (x, y, z): glass, ice, crystals and a lantern's panes shatter.</summary>
    public static void Broken(World world, Block block, int x, int y, int z)
    {
        AudioClipId[]? clips = block is Block.Glass or Block.Ice or Block.Crystal or Block.Lantern ? s_glass : DigsOf(block);
        Play(world, clips, Middle(x, y, z), volume: 1f, pitch: s_random.Range(0.75f, 0.9f));
    }

    /// <summary>A block at (x, y, z) knocked at as it is dug: its step, quieter and lower.</summary>
    public static void Hit(World world, Block block, int x, int y, int z) =>
        Play(world, StepsOf(block), Middle(x, y, z), volume: 0.22f, pitch: s_random.Range(0.7f, 0.8f), heard: 12f);

    /// <summary>An item picked up at <paramref name="at"/>: a soft pop, a little higher or lower each time.</summary>
    public static void PickedUp(World world, Vector3 at) =>
        Play(world, s_pickups, at, volume: 0.4f, pitch: s_random.Range(0.8f, 1.3f), heard: 8f);

    /// <summary>A rocket fired from <paramref name="at"/>: a pop and a rushing hiss.</summary>
    public static void Launched(World world, Vector3 at) =>
        Play(world, s_launches, at, volume: 0.7f, pitch: s_random.Range(0.9f, 1.1f), heard: 24f);

    /// <summary>A rocket gone off at <paramref name="at"/>: a boom heard far off, a little higher or lower each time.</summary>
    public static void Exploded(World world, Vector3 at) =>
        Play(world, s_explosions, at, volume: 1f, pitch: s_random.Range(0.85f, 1.1f), heard: 96f);

    /// <summary>A door opened at <paramref name="at"/>: its latch and its hinge's creak.</summary>
    public static void DoorOpened(World world, Vector3 at) =>
        Play(world, s_doorOpens, at, volume: 0.8f, pitch: s_random.Range(0.9f, 1.1f));

    /// <summary>A door shut at <paramref name="at"/>: a thud and its latch.</summary>
    public static void DoorShut(World world, Vector3 at) =>
        Play(world, s_doorShuts, at, volume: 0.8f, pitch: s_random.Range(0.9f, 1.1f));

    /// <summary>The player hurt, heard at its head: a blow and a grunt.</summary>
    public static void Hurt(World world, Vector3 at) =>
        Play(world, s_hurts, at, volume: 0.8f, pitch: s_random.Range(0.9f, 1.1f), heard: 8f);

    /// <summary>A bomb at <paramref name="at"/> counting down, a beep at <paramref name="pitch"/>.</summary>
    public static void Beeped(World world, Vector3 at, float pitch) =>
        Play(world, s_beeps, at, volume: 0.6f, pitch: pitch, heard: 40f);

    /// <summary>A bomb gone off at <paramref name="at"/>: a crack and a roar rolling on, and a boom an octave down, heard across the world.</summary>
    public static void Nuked(World world, Vector3 at)
    {
        Play(world, s_nukes, at, volume: 1f, pitch: s_random.Range(0.95f, 1.05f), heard: 640f);
        Play(world, s_explosions, at, volume: 1f, pitch: 0.5f, heard: 320f);
    }

    /// <summary>A block put down at (x, y, z).</summary>
    public static void Placed(World world, Block block, int x, int y, int z) =>
        Play(world, DigsOf(block), Middle(x, y, z), volume: 0.9f, pitch: s_random.Range(0.8f, 0.95f));

    /// <summary>A step onto <paramref name="block"/> at the feet, <paramref name="loudness"/> as loud as a step is: more for landing.</summary>
    public static void Stepped(World world, Block block, Vector3 feet, float loudness = 1f) =>
        Play(world, StepsOf(block), feet, volume: 0.32f * loudness, pitch: s_random.Range(0.9f, 1.1f), heard: 12f);

    /// <summary>Water splashed into at <paramref name="at"/>, <paramref name="loudness"/> as loud as a fall into it is.</summary>
    public static void Splashed(World world, Vector3 at, float loudness = 1f) =>
        Play(world, s_splashes, at, volume: 0.55f * loudness, pitch: s_random.Range(0.85f, 1.15f));

    /// <summary>A menu's button clicked: heard the same wherever the eye is.</summary>
    public static void Clicked()
    {
        if (s_world is not null && !s_click.IsNone)
        {
            s_world.Audio.Play(s_click, new PlayOptions { Volume = 0.5f, SpatialBlend = 0f });
        }
    }

    private static void Play(World world, AudioClipId[]? clips, Vector3 at, float volume, float pitch, float heard = 16f)
    {
        if (clips is not { Length: > 0 })
        {
            return;
        }

        AudioClipId clip = clips[s_random.Range(0, clips.Length)];
        world.Audio.PlayAt(clip, at, new PlayOptions { Volume = volume, Pitch = pitch, Rolloff = Rolloff.Linear, MinDistance = 1f, MaxDistance = heard });
    }

    private static AudioClipId[]? DigsOf(Block block) => MaterialOf(block) is Material material && s_digs.Length > 0 ? s_digs[(int)material] : null;

    private static AudioClipId[]? StepsOf(Block block) => MaterialOf(block) is Material material && s_steps.Length > 0 ? s_steps[(int)material] : null;

    // Ice, glass, crystals and lanterns sound as stone underfoot and put down, as the genre's do, and a
    // torch as wood; water and air as nothing.
    private static Material? MaterialOf(Block block) => block switch
    {
        Block.Stone or Block.Cobblestone or Block.Bedrock or Block.Sandstone or Block.CoalOre or Block.IronOre or Block.GoldOre
            or Block.Bricks or Block.Ice or Block.Glass or Block.Crystal or Block.Lantern or Block.Nuke => Material.Stone,
        Block.Log or Block.Planks or Block.Torch or Block.TorchNorth or Block.TorchSouth or Block.TorchEast or Block.TorchWest
            or Block.Door or Block.DoorTop or Block.Ladder or Block.LadderSouth or Block.LadderEast or Block.LadderWest => Material.Wood,
        Block.Dirt => Material.Dirt,
        Block.Gravel => Material.Gravel,
        Block.Grass or Block.Leaves or Block.TallGrass or Block.FlowerRed or Block.FlowerYellow or Block.Cactus => Material.Grass,
        Block.Sand => Material.Sand,
        Block.Snow or Block.SnowGrass => Material.Snow,
        _ => null,
    };

    private static Vector3 Middle(int x, int y, int z) => new(x + 0.5f, y + 0.5f, z + 0.5f);
}
