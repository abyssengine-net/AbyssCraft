using System.Globalization;
using System.Numerics;
using Abyss.Core;

namespace AbyssCraft;

/// <summary>
/// Bits of a block flung out as it breaks: a burst of the Block Bits emitter
/// (effects/block-bits.prefab), each bit a sixteenth of the block's side texture, falling and
/// settling on the colliders round the player for a second or so. One emitter a texture, made as a
/// block of it is first broken, so the bits of one block keep their look as another is broken.
/// </summary>
/// <remarks>
/// They are drawn with the texture's bits material (effects/bits/&lt;texture&gt;.mat, which
/// tools/BlockTextures.cs writes): Bevy's lit surface, so the sun, the moon, the light everything is
/// seen by and the shadows light them as they light the blocks. A cave's dark is no light, though,
/// but the blocks' own shading (<see cref="SectionLight"/>), so each burst is shaded as deep under the
/// sky as the block was.
/// </remarks>
public static class Bits
{
    // How many bits a block breaks into.
    private const int Count = 28;

    private static PrefabId s_prefab;
    private static ComponentId? s_emitter;
    private static Dictionary<string, ulong> s_emitters = [];

    /// <summary>Starts loading the emitter's prefab: as the game starts.</summary>
    public static void Load(World world)
    {
        s_prefab = world.LoadPrefab(Addresses.Effects.BlockBits);
        s_emitter = world.ComponentByName("ParticleEmitter");
        s_emitters = [];
    }

    /// <summary>
    /// A block of <paramref name="block"/> broken at (x, y, z), shaded <paramref name="shade"/> as
    /// the blocks there are; nothing where it has no side texture or the emitter has not loaded yet.
    /// </summary>
    public static void Burst(World world, Block block, int x, int y, int z, float shade)
    {
        ImageAddress? side = Blocks.Of(block).Side;
        if (side is null || s_emitter is not ComponentId emitterType || world.StateOf(s_prefab) != AssetState.Loaded)
        {
            return;
        }

        var middle = new Vector3(x + 0.5f, y + 0.5f, z + 0.5f);
        if (!s_emitters.TryGetValue(side.Address, out ulong emitter))
        {
            emitter = world.Instantiate(s_prefab, middle, Quaternion.Identity);
            string material = Path.GetFileNameWithoutExtension(side.Address);
            world.SetChoice(emitter, emitterType, "material", $$"""{"material":"effects/bits/{{material}}.mat"}""");
            s_emitters[side.Address] = emitter;
        }

        world.WriteTransform(emitter, Transform.Identity with { TranslationX = middle.X, TranslationY = middle.Y, TranslationZ = middle.Z });
        string gray = shade.ToString("0.###", CultureInfo.InvariantCulture);
        // Linear, as the blocks' shade is in their vertex colors.
        world.SetChoice(emitter, emitterType, "start_color", "{\"Constant\":{\"LinearRgba\":{\"red\":" + gray + ",\"green\":" + gray + ",\"blue\":" + gray + ",\"alpha\":1.0}}}");
        world.Particles.Emit(emitter, Count);
    }
}
