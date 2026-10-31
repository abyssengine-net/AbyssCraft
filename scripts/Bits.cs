using System.Globalization;
using System.Numerics;
using Abyss.Core;

namespace AbyssCraft;

/// <summary>
/// Bits of a block flung out as it breaks, or kicked up as the player comes down hard on it: a burst of the Block Bits emitter
/// (effects/block-bits.prefab), each bit a sixteenth of the block's side texture, falling and
/// settling on the colliders round the player for a second or so. One emitter a texture, made as a
/// block of it is first broken, so the bits of one block keep their look as another is broken.
/// </summary>
/// <remarks>
/// They are drawn with the texture's bits material (effects/bits/&lt;texture&gt;.mat, which
/// tools/BlockTextures.cs writes), running the terrain's shader, cut out: so the sun, the moon, the
/// light everything is seen by and the shadows light them as they light the blocks, and each burst
/// is lit as the block was, by the sky as deep as it reaches and by the lamps round it, which their
/// color carries as a face's corners do (<see cref="Light.Color"/>), and by what the hand holds.
/// </remarks>
public static class Bits
{
    // How many bits a block breaks into.
    private const int Count = 28;

    /// <summary>How fast the player comes down for bits of what it lands on to fly up, in meters a second: about three blocks' fall.</summary>
    public const float LandingSpeed = 13f;

    private static PrefabId s_prefab;
    private static ComponentId? s_emitter;
    // Each block's side texture's bits' material, as tools/BlockTextures.cs writes one for each.
    private static readonly Dictionary<string, MaterialAddress> Materials = new (ImageAddress Texture, MaterialAddress Bits)[]
    {
        (Addresses.Blocks.Stone, Addresses.Effects.Bits.Stone),
        (Addresses.Blocks.Cobblestone, Addresses.Effects.Bits.Cobblestone),
        (Addresses.Blocks.Dirt, Addresses.Effects.Bits.Dirt),
        (Addresses.Blocks.GrassSide, Addresses.Effects.Bits.GrassSide),
        (Addresses.Blocks.SnowGrassSide, Addresses.Effects.Bits.SnowGrassSide),
        (Addresses.Blocks.Sand, Addresses.Effects.Bits.Sand),
        (Addresses.Blocks.SandstoneSide, Addresses.Effects.Bits.SandstoneSide),
        (Addresses.Blocks.Gravel, Addresses.Effects.Bits.Gravel),
        (Addresses.Blocks.Bedrock, Addresses.Effects.Bits.Bedrock),
        (Addresses.Blocks.LogSide, Addresses.Effects.Bits.LogSide),
        (Addresses.Blocks.Planks, Addresses.Effects.Bits.Planks),
        (Addresses.Blocks.Leaves, Addresses.Effects.Bits.Leaves),
        (Addresses.Blocks.CoalOre, Addresses.Effects.Bits.CoalOre),
        (Addresses.Blocks.IronOre, Addresses.Effects.Bits.IronOre),
        (Addresses.Blocks.GoldOre, Addresses.Effects.Bits.GoldOre),
        (Addresses.Blocks.Snow, Addresses.Effects.Bits.Snow),
        (Addresses.Blocks.Ice, Addresses.Effects.Bits.Ice),
        (Addresses.Blocks.CactusSide, Addresses.Effects.Bits.CactusSide),
        (Addresses.Blocks.TallGrass, Addresses.Effects.Bits.TallGrass),
        (Addresses.Blocks.FlowerRed, Addresses.Effects.Bits.FlowerRed),
        (Addresses.Blocks.FlowerYellow, Addresses.Effects.Bits.FlowerYellow),
        (Addresses.Blocks.Glass, Addresses.Effects.Bits.Glass),
        (Addresses.Blocks.Bricks, Addresses.Effects.Bits.Bricks),
        (Addresses.Blocks.Rocket, Addresses.Effects.Bits.Rocket),
        (Addresses.Blocks.Torch, Addresses.Effects.Bits.Torch),
        (Addresses.Blocks.Lantern, Addresses.Effects.Bits.Lantern),
        (Addresses.Blocks.Crystal, Addresses.Effects.Bits.Crystal),
    }.ToDictionary(pair => pair.Texture.Address, pair => pair.Bits, StringComparer.Ordinal);

    private static Dictionary<string, ulong> s_emitters = [];
    private static BlockAtlas? s_atlas;

    /// <summary>Starts loading the emitter's prefab, and remembers whose lighting the bits follow: as the game starts.</summary>
    public static void Load(World world, BlockAtlas atlas)
    {
        s_prefab = world.LoadPrefab(Addresses.Effects.BlockBits);
        s_emitter = world.ComponentByName("ParticleEmitter");
        s_emitters = [];
        s_atlas = atlas;
    }

    /// <summary>
    /// A block of <paramref name="block"/> broken at (x, y, z), lit by <paramref name="light"/> as the
    /// blocks there are; nothing where it has no side texture or the emitter has not loaded yet.
    /// </summary>
    public static void Burst(World world, Block block, int x, int y, int z, Light light) =>
        Spray(world, block, new Vector3(x + 0.5f, y + 0.5f, z + 0.5f), light, Count);

    /// <summary>
    /// The player come down on <paramref name="block"/> at <paramref name="speed"/> meters a second,
    /// its feet at <paramref name="feet"/>: from <see cref="LandingSpeed"/> on, bits of it kicked up
    /// round the feet, more the harder it fell, lit by <paramref name="light"/>.
    /// </summary>
    public static void Landed(World world, Block block, Vector3 feet, float speed, Light light)
    {
        if (speed >= LandingSpeed)
        {
            // Above the ground the feet are on, the emitter's box round the legs.
            Spray(world, block, feet + new Vector3(0f, 0.45f, 0f), light, (int)Math.Clamp(10f + ((speed - LandingSpeed) * 2.5f), 10f, 40f));
        }
    }

    // Bits of a block's side texture, as many as asked, from the emitter's box round the middle given.
    private static void Spray(World world, Block block, Vector3 middle, Light light, int count)
    {
        ImageAddress? side = Blocks.Of(block).Side;
        if (side is null || !Materials.TryGetValue(side.Address, out MaterialAddress? bits) || s_emitter is not ComponentId emitterType || world.StateOf(s_prefab) != AssetState.Loaded)
        {
            return;
        }

        if (!s_emitters.TryGetValue(side.Address, out ulong emitter))
        {
            emitter = world.Instantiate(s_prefab, middle, Quaternion.Identity);
            world.SetChoice(emitter, emitterType, "material", $$"""{"material":"{{bits.Address}}"}""");
            s_atlas?.Follow(world, world.LoadMaterial(bits));
            s_emitters[side.Address] = emitter;
        }

        world.WriteTransform(emitter, Transform.Identity with { TranslationX = middle.X, TranslationY = middle.Y, TranslationZ = middle.Z });

        // Linear, as the shader reads a face's light out of its corners' colors.
        Vector4 lit = light.Color(Blocks.Glows(block));
        string Number(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);
        world.SetChoice(emitter, emitterType, "start_color", "{\"Constant\":{\"LinearRgba\":{\"red\":" + Number(lit.X) + ",\"green\":" + Number(lit.Y) + ",\"blue\":" + Number(lit.Z) + ",\"alpha\":" + Number(lit.W) + "}}}");
        world.Particles.Emit(emitter, count);
    }
}
