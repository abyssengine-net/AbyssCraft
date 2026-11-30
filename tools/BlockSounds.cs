// Makes AbyssCraft's sounds out of noise, clicks and ringing tones, so the game owes no one for them.
// Run it in the tools folder: `cd tools`, `dotnet run BlockSounds.cs` (in the game's own folder
// `dotnet run` runs the game). It writes assets/sounds/<name>.wav, 16-bit mono at 44.1 kHz, and, for
// a sound that has none yet, its sidecar: addressable, labeled "sounds". The same seed makes the same
// sounds every run; a sound replaced by hand afterwards is kept: pass --force to make every one again.
//
// Each material breaks and is stepped on in four variants: a break is the whole of it, a step a short
// quiet one of the same make. Stone crunches, dry and gritty; wood knocks and rings low; dirt thumps and
// crumbles; gravel crunches in sharp grains; grass rustles high; sand hisses softly; snow squeaks.
// Glass shatters into tinkles, water splashes and bubbles, a menu button clicks, something picked
// up pops, the player grunts as it is hurt, a bomb beeps as it counts down and roars as it goes, and a
// door creaks open and thuds shut.

const int Rate = 44100;

// The game's folder: the nearest above here holding settings/project.json.
string game = Directory.GetCurrentDirectory();
while (!File.Exists(Path.Combine(game, "settings", "project.json")))
{
    game = Path.GetDirectoryName(game) ?? throw new InvalidOperationException("Run it inside the game's folder.");
}

string folder = Path.Combine(game, "assets", "sounds");
bool force = args.Contains("--force");
Directory.CreateDirectory(folder);

var sounds = new List<(string Name, Func<Random, float[]> Make)>();
foreach ((string material, Func<Random, bool, float[]> make) in new (string, Func<Random, bool, float[]>)[]
{
    ("stone", Stone), ("wood", Wood), ("dirt", Dirt), ("gravel", Gravel), ("grass", Grass), ("sand", Sand), ("snow", Snow),
})
{
    for (int variant = 1; variant <= 4; variant++)
    {
        sounds.Add(($"{material}_dig{variant}", random => make(random, false)));
        sounds.Add(($"{material}_step{variant}", random => make(random, true)));
    }
}

for (int variant = 1; variant <= 3; variant++)
{
    sounds.Add(($"glass_break{variant}", GlassBreak));
}

sounds.Add(("splash1", Splash));
sounds.Add(("splash2", Splash));
sounds.Add(("click", MenuClick));
sounds.Add(("pickup", Pickup));
sounds.Add(("launch", Launch));
sounds.Add(("explosion1", Explosion));
sounds.Add(("explosion2", Explosion));
sounds.Add(("hurt1", Hurt));
sounds.Add(("hurt2", Hurt));
sounds.Add(("hurt3", Hurt));
sounds.Add(("beep", Beep));
sounds.Add(("nuke", Nuke));
sounds.Add(("door_open", DoorOpen));
sounds.Add(("door_close", DoorClose));

int written = 0;
for (int i = 0; i < sounds.Count; i++)
{
    (string name, Func<Random, float[]> make) = sounds[i];
    string wav = Path.Combine(folder, name + ".wav");
    if (!force && File.Exists(wav))
    {
        continue;
    }

    float[] samples = make(new Random(20261030 + (i * 7919)));
    Finish(samples);
    WriteWav(wav, samples);
    written++;
    string sidecar = wav + ".abyss";
    if (!File.Exists(sidecar))
    {
        File.WriteAllText(sidecar, $$"""
            {
              "version": 1,
              "guid": "{{Guid.NewGuid():N}}",
              "address": "sounds/{{name}}.wav",
              "labels": [
                "sounds"
              ]
            }

            """);
    }
}

Console.WriteLine($"{written} of {sounds.Count} sounds written to {folder}");

// Stone: a crunch, a click and a short low knock with gritty grains packed close, high and dry, and
// no ringing, which made it sound hollow, like plastic (the person's pick of 2026-10-30).
static float[] Stone(Random random, bool step)
{
    float[] into = Buffer(step ? 0.15 : 0.26);
    double size = step ? 0.55 : 1.0;
    Click(into, random, 0, step ? 0.5 : 0.9, Biquad.HighPass(900, 0.7));
    Thump(into, random, 190 * Vary(random, 0.1), 0.018, 0.45 * size);
    Noise(into, random, 0, 0.001, step ? 0.012 : 0.022, 0.5 * size, Biquad.BandPass(1700 * Vary(random, 0.1), 0.7));
    Grains(into, random, step ? 18 : 40, 0, step ? 0.07 : 0.14, 0.0015, 0.005, 0.25 * size, 0.7 * size, () => Biquad.BandPass(2600 * Vary(random, 0.35), 1.0));
    return into;
}

// Wood: a knock, its low hollow modes ringing a while, and a dull rasp.
static float[] Wood(Random random, bool step)
{
    float[] into = Buffer(step ? 0.18 : 0.34);
    double size = step ? 0.55 : 1.0;
    Click(into, random, 0, step ? 0.45 : 0.8, Biquad.LowPass(4000, 0.7));
    Ring(into, random, 0, (step ? 150 : 185) * Vary(random, 0.08), [1, 2.31, 3.92, 6.2], [0.5, 0.35, 0.2, 0.1], [0.07, 0.045, 0.03, 0.018], size * (step ? 0.7 : 1));
    Noise(into, random, 0, 0.002, step ? 0.018 : 0.03, 0.4 * size, Biquad.LowPass(1500, 0.7));
    return into;
}

// Dirt: a low thump and crumbs falling, many soft grains thinning out.
static float[] Dirt(Random random, bool step)
{
    float[] into = Buffer(step ? 0.17 : 0.3);
    double size = step ? 0.6 : 1.0;
    Thump(into, random, 72 * Vary(random, 0.1), 0.035, 0.6 * size);
    Noise(into, random, 0, 0.003, 0.05, 0.35 * size, Biquad.LowPass(850, 0.7));
    Grains(into, random, step ? 14 : 34, 0, step ? 0.09 : 0.18, 0.004, 0.012, 0.3 * size, 0.8 * size, () => Biquad.LowPass(1200 * Vary(random, 0.2), 0.8));
    return into;
}

// Gravel: a crunch of many sharp grains, a little thump under it.
static float[] Gravel(Random random, bool step)
{
    float[] into = Buffer(step ? 0.18 : 0.32);
    double size = step ? 0.6 : 1.0;
    Thump(into, random, 92 * Vary(random, 0.1), 0.03, 0.3 * size);
    Noise(into, random, 0, 0.004, 0.06, 0.25 * size, Biquad.BandPass(1500, 0.8));
    Grains(into, random, step ? 28 : 60, 0, step ? 0.12 : 0.22, 0.001, 0.004, 0.3 * size, 1.0 * size, () => Biquad.BandPass(2200 * Vary(random, 0.3), 0.9));
    return into;
}

// Grass: a high rustle, short grains of a light crunch over a hiss.
static float[] Grass(Random random, bool step)
{
    float[] into = Buffer(step ? 0.16 : 0.28);
    double size = step ? 0.55 : 1.0;
    Thump(into, random, 110 * Vary(random, 0.1), 0.02, 0.2 * size);
    Noise(into, random, 0, 0.005, 0.06, 0.3 * size, Biquad.BandPass(4000, 0.7));
    Grains(into, random, step ? 20 : 45, 0, step ? 0.1 : 0.17, 0.002, 0.006, 0.2 * size, 0.7 * size, () => Biquad.BandPass(4500 * Vary(random, 0.3), 0.8));
    return into;
}

// Sand: a soft hiss rising and falling, a few dull grains in it.
static float[] Sand(Random random, bool step)
{
    float[] into = Buffer(step ? 0.2 : 0.32);
    double size = step ? 0.6 : 1.0;
    Noise(into, random, 0, step ? 0.01 : 0.015, step ? 0.05 : 0.08, 0.8 * size, Biquad.LowPass(2600, 0.7));
    Grains(into, random, step ? 10 : 25, 0, step ? 0.12 : 0.2, 0.006, 0.015, 0.1 * size, 0.25 * size, () => Biquad.LowPass(2000, 0.7));
    return into;
}

// Snow: a squeaky crunch, grains through a narrow ringing filter.
static float[] Snow(Random random, bool step)
{
    float[] into = Buffer(step ? 0.18 : 0.3);
    double size = step ? 0.6 : 1.0;
    Noise(into, random, 0, 0.004, 0.06, 0.25 * size, Biquad.LowPass(3000, 0.7));
    Grains(into, random, step ? 20 : 40, 0, step ? 0.12 : 0.2, 0.003, 0.008, 0.3 * size, 0.8 * size, () => Biquad.BandPass(1800 * Vary(random, 0.25), 2.2));
    return into;
}

// Glass: a crack, a bright burst, and tinkles falling away.
static float[] GlassBreak(Random random)
{
    float[] into = Buffer(0.6);
    Click(into, random, 0, 1.0, Biquad.HighPass(2000, 0.7));
    Noise(into, random, 0, 0.001, 0.04, 0.5, Biquad.HighPass(3000, 0.7));
    for (int tinkle = 0; tinkle < 36; tinkle++)
    {
        double at = 0.45 * Math.Pow(random.NextDouble(), 1.6);
        double frequency = 2500 + (random.NextDouble() * 6500);
        double amplitude = (0.15 + (random.NextDouble() * 0.35)) * (1 - (at / 0.5));
        Ring(into, random, at, frequency, [1, 2.76], [1, 0.3], [0.015 + (random.NextDouble() * 0.065), 0.01], amplitude);
    }

    return into;
}

// Water: a body of noise swelling and falling, spray over it, and bubbles rising after.
static float[] Splash(Random random)
{
    float[] into = Buffer(0.7);
    Noise(into, random, 0, 0.015, 0.14, 0.7, Biquad.BandPass(900, 0.6));
    Noise(into, random, 0, 0.002, 0.06, 0.3, Biquad.HighPass(3000, 0.7));
    for (int bubble = 0; bubble < 12; bubble++)
    {
        double at = 0.05 + (random.NextDouble() * 0.45);
        double from = 300 + (random.NextDouble() * 600);
        Chirp(into, at, from, from * 1.6, 0.03, 0.012, 0.15 + (random.NextDouble() * 0.2));
    }

    return into;
}

// A rocket fired: a pop, then a rushing hiss rising in pitch as it goes and falling away.
static float[] Launch(Random random)
{
    float[] into = Buffer(0.7);
    Thump(into, random, 120 * Vary(random, 0.1), 0.03, 0.5);

    // The hiss's pitch rising: the noise through a low band fading out and a high one fading in.
    Biquad low = Biquad.BandPass(1200, 0.9), high = Biquad.BandPass(3400, 0.9);
    for (int i = 0; i < into.Length; i++)
    {
        double t = (double)i / Rate;
        double envelope = Math.Min(1, t / 0.04) * Math.Exp(-t / 0.22);
        double noise = (random.NextDouble() * 2) - 1;
        double rise = Math.Min(1, t / 0.4);
        into[i] += (float)(((low.Run(noise) * (1 - rise)) + (high.Run(noise) * rise)) * envelope * 0.9);
    }

    return into;
}

// An explosion: a deep boom falling in pitch, a roar of low noise dying over most of a second, and
// debris crackling down after it.
static float[] Explosion(Random random)
{
    float[] into = Buffer(1.6);
    Thump(into, random, 55 * Vary(random, 0.1), 0.35, 1.2);
    Click(into, random, 0, 0.8, Biquad.LowPass(3000, 0.7));
    Noise(into, random, 0, 0.004, 0.45, 0.9, Biquad.LowPass(500 * Vary(random, 0.1), 0.7));
    Noise(into, random, 0, 0.002, 0.12, 0.35, Biquad.BandPass(1400, 0.7));
    Grains(into, random, 40, 0.15, 1.2, 0.002, 0.01, 0.06, 0.25, () => Biquad.BandPass(1800 * Vary(random, 0.4), 0.9));
    return into;
}

// The player hurt: a dull blow and a short grunt, a low voice falling, breathy.
static float[] Hurt(Random random)
{
    float[] into = Buffer(0.24);
    Thump(into, random, 110 * Vary(random, 0.1), 0.045, 0.9);
    Chirp(into, 0.01, 240 * Vary(random, 0.08), 140 * Vary(random, 0.08), 0.13, 0.07, 0.55);
    Noise(into, random, 0.01, 0.006, 0.06, 0.3, Biquad.BandPass(650 * Vary(random, 0.15), 1.2));
    return into;
}

// A bomb's countdown: a short hard beep, a tone with its odd overtones, as a timer's buzzer has.
static float[] Beep(Random random)
{
    float[] into = Buffer(0.12);
    double phase = random.NextDouble() * Math.Tau;
    for (int i = 0; i < into.Length; i++)
    {
        double t = (double)i / Rate;
        phase += Math.Tau * 1320 / Rate;
        double envelope = Math.Min(1, t / 0.004) * Math.Min(1, (0.12 - t) / 0.015);
        double tone = Math.Sin(phase) + (Math.Sin(3 * phase) / 3) + (Math.Sin(5 * phase) / 6);
        into[i] += (float)(tone * envelope * 0.4);
    }

    return into;
}

// A bomb going off: a crack, then a low roar rolling on for seconds and rumbling as it fades.
static float[] Nuke(Random random)
{
    float[] into = Buffer(6.0);
    Click(into, random, 0, 1.0, Biquad.LowPass(5000, 0.7));
    Thump(into, random, 38 * Vary(random, 0.05), 1.2, 1.4);
    Noise(into, random, 0, 0.01, 2.0, 1.0, Biquad.LowPass(220, 0.7));
    Noise(into, random, 0, 0.003, 0.35, 0.6, Biquad.LowPass(1200, 0.7));
    Grains(into, random, 160, 0.2, 5.0, 0.004, 0.03, 0.05, 0.3, () => Biquad.LowPass(400 * Vary(random, 0.4), 0.8));
    return into;
}

// A door opening: the latch knocking, then its hinge creaking, a stutter of short rising squeaks.
static float[] DoorOpen(Random random)
{
    float[] into = Buffer(0.45);
    Click(into, random, 0, 0.5, Biquad.LowPass(3000, 0.7));
    Ring(into, random, 0, 210 * Vary(random, 0.05), [1, 2.31, 3.92], [0.4, 0.25, 0.12], [0.05, 0.03, 0.02], 0.8);
    for (int squeak = 0; squeak < 14; squeak++)
    {
        double from = 300 + (squeak * 14 * Vary(random, 0.1));
        Chirp(into, 0.06 + (squeak * 0.024), from, from * 1.08, 0.02, 0.012, 0.22 * Vary(random, 0.3));
    }

    return into;
}

// A door shutting: a low wooden thud ringing in its boards, and the latch's click.
static float[] DoorClose(Random random)
{
    float[] into = Buffer(0.35);
    Thump(into, random, 95 * Vary(random, 0.05), 0.06, 1.0);
    Ring(into, random, 0, 170 * Vary(random, 0.05), [1, 2.31, 3.92, 6.2], [0.5, 0.35, 0.2, 0.1], [0.08, 0.05, 0.03, 0.02], 0.9);
    Noise(into, random, 0, 0.002, 0.03, 0.4, Biquad.LowPass(1500, 0.7));
    Click(into, random, 0.07, 0.35, Biquad.HighPass(2500, 0.7));
    return into;
}

// Something picked up: a soft pop, a tone gliding up an octave as it dies, as a bubble's does.
static float[] Pickup(Random random)
{
    float[] into = Buffer(0.09);
    double phase = random.NextDouble() * Math.Tau;
    for (int i = 0; i < into.Length; i++)
    {
        double t = (double)i / Rate;
        double frequency = 520 * Math.Pow(2, Math.Min(1, t / 0.05));
        phase += Math.Tau * frequency / Rate;
        double envelope = Math.Min(1, t / 0.003) * Math.Exp(-t / 0.025);
        into[i] += (float)(Math.Sin(phase) * envelope * 0.55);
    }

    Click(into, random, 0, 0.1, Biquad.HighPass(3000, 0.7));
    return into;
}

// A menu button: a short tick.
static float[] MenuClick(Random random)
{
    float[] into = Buffer(0.04);
    Ring(into, random, 0, 1500, [1], [0.7], [0.006], 1);
    Click(into, random, 0, 0.3, Biquad.HighPass(2000, 0.7));
    return into;
}

static float[] Buffer(double seconds) => new float[(int)(seconds * Rate)];

// A share of one either way: 1 give or take `by`.
static double Vary(Random random, double by) => 1 + ((random.NextDouble() * 2) - 1) * by;

// A burst of noise a millisecond and a half long, through `filter`.
static void Click(float[] into, Random random, double at, double amplitude, Biquad filter)
{
    int start = (int)(at * Rate);
    int length = (int)(0.0015 * Rate);
    for (int i = 0; i < length && start + i < into.Length; i++)
    {
        double envelope = 1 - ((double)i / length);
        into[start + i] += (float)(filter.Run((random.NextDouble() * 2) - 1) * envelope * amplitude);
    }
}

// Noise through `filter`, rising over `attack` seconds and falling by e every `decay` after.
static void Noise(float[] into, Random random, double at, double attack, double decay, double amplitude, Biquad filter)
{
    int start = (int)(at * Rate);
    for (int i = start; i < into.Length; i++)
    {
        double t = (double)(i - start) / Rate;
        double envelope = Math.Min(1, t / attack) * Math.Exp(-Math.Max(0, t - attack) / decay);
        into[i] += (float)(filter.Run((random.NextDouble() * 2) - 1) * envelope * amplitude);
    }
}

// Modes ringing from `at`: each a sine at `fundamental` times its ratio, of its amplitude, falling by
// e every its decay; a little out of tune each, as anything struck is.
static void Ring(float[] into, Random random, double at, double fundamental, double[] ratios, double[] amplitudes, double[] decays, double scale)
{
    int start = (int)(at * Rate);
    for (int mode = 0; mode < ratios.Length; mode++)
    {
        double frequency = fundamental * ratios[mode] * Vary(random, 0.02);
        double phase = random.NextDouble() * Math.Tau;
        for (int i = start; i < into.Length; i++)
        {
            double t = (double)(i - start) / Rate;
            double envelope = Math.Exp(-t / decays[mode]);
            if (envelope < 0.001)
            {
                break;
            }

            into[i] += (float)(Math.Sin((Math.Tau * frequency * t) + phase) * envelope * amplitudes[mode] * scale);
        }
    }
}

// A low thump: a sine falling in pitch by a quarter as it dies.
static void Thump(float[] into, Random random, double frequency, double decay, double amplitude)
{
    double phase = 0;
    for (int i = 0; i < into.Length; i++)
    {
        double t = (double)i / Rate;
        double envelope = Math.Min(1, t / 0.002) * Math.Exp(-t / decay);
        if (t > 0.01 && envelope < 0.001)
        {
            break;
        }

        phase += Math.Tau * frequency * (1 - (0.25 * Math.Min(1, t / (decay * 3)))) / Rate;
        into[i] += (float)(Math.Sin(phase) * envelope * amplitude);
    }
}

// A bubble: a sine sliding from `from` to `to` over `glide` seconds, dying by e every `decay`.
static void Chirp(float[] into, double at, double from, double to, double glide, double decay, double amplitude)
{
    int start = (int)(at * Rate);
    double phase = 0;
    for (int i = start; i < into.Length; i++)
    {
        double t = (double)(i - start) / Rate;
        double envelope = Math.Min(1, t / 0.002) * Math.Exp(-t / decay);
        if (t > 0.01 && envelope < 0.001)
        {
            break;
        }

        phase += Math.Tau * (from + ((to - from) * Math.Min(1, t / glide))) / Rate;
        into[i] += (float)(Math.Sin(phase) * envelope * amplitude);
    }
}

// `count` grains of filtered noise between `from` and `to` seconds, more of them early, each from
// `shortest` to `longest` long and between the two amplitudes: crumbs, crunch, rustle.
static void Grains(float[] into, Random random, int count, double from, double to, double shortest, double longest, double quietest, double loudest, Func<Biquad> filter)
{
    for (int grain = 0; grain < count; grain++)
    {
        double at = from + ((to - from) * Math.Pow(random.NextDouble(), 1.8));
        double length = shortest + (random.NextDouble() * (longest - shortest));
        double amplitude = quietest + (random.NextDouble() * (loudest - quietest));
        Biquad through = filter();
        int start = (int)(at * Rate);
        int samples = (int)(length * Rate);
        for (int i = 0; i < samples && start + i < into.Length; i++)
        {
            double t = (double)i / samples;
            double envelope = Math.Min(1, t * 20) * Math.Exp(-t * 4);
            into[start + i] += (float)(through.Run((random.NextDouble() * 2) - 1) * envelope * amplitude);
        }
    }
}

// Every sound as loud at its loudest, a tenth under full, and faded out over its last 5 milliseconds.
static void Finish(float[] samples)
{
    float peak = samples.Max(Math.Abs);
    float gain = peak > 0 ? 0.9f / peak : 1f;
    int fade = Math.Min(samples.Length, (int)(0.005 * Rate));
    for (int i = 0; i < samples.Length; i++)
    {
        float tail = i >= samples.Length - fade ? (float)(samples.Length - i) / fade : 1f;
        samples[i] *= gain * tail;
    }
}

static void WriteWav(string path, float[] samples)
{
    using var file = new BinaryWriter(File.Create(path));
    int bytes = samples.Length * 2;
    file.Write("RIFF"u8);
    file.Write(36 + bytes);
    file.Write("WAVE"u8);
    file.Write("fmt "u8);
    file.Write(16);
    file.Write((short)1);
    file.Write((short)1);
    file.Write(Rate);
    file.Write(Rate * 2);
    file.Write((short)2);
    file.Write((short)16);
    file.Write("data"u8);
    file.Write(bytes);
    foreach (float sample in samples)
    {
        file.Write((short)Math.Round(Math.Clamp(sample, -1f, 1f) * short.MaxValue));
    }
}

// A second-order filter, as Robert Bristow-Johnson's cookbook gives one.
sealed class Biquad
{
    private const double Rate = 44100;
    private readonly double _b0, _b1, _b2, _a1, _a2;
    private double _x1, _x2, _y1, _y2;

    private Biquad(double b0, double b1, double b2, double a0, double a1, double a2) =>
        (_b0, _b1, _b2, _a1, _a2) = (b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0);

    public static Biquad LowPass(double frequency, double q)
    {
        (double cos, double alpha) = Shape(frequency, q);
        return new Biquad((1 - cos) / 2, 1 - cos, (1 - cos) / 2, 1 + alpha, -2 * cos, 1 - alpha);
    }

    public static Biquad HighPass(double frequency, double q)
    {
        (double cos, double alpha) = Shape(frequency, q);
        return new Biquad((1 + cos) / 2, -(1 + cos), (1 + cos) / 2, 1 + alpha, -2 * cos, 1 - alpha);
    }

    // Its peak at a gain of one.
    public static Biquad BandPass(double frequency, double q)
    {
        (double cos, double alpha) = Shape(frequency, q);
        return new Biquad(alpha, 0, -alpha, 1 + alpha, -2 * cos, 1 - alpha);
    }

    public double Run(double x)
    {
        double y = (_b0 * x) + (_b1 * _x1) + (_b2 * _x2) - (_a1 * _y1) - (_a2 * _y2);
        (_x2, _x1, _y2, _y1) = (_x1, x, _y1, y);
        return y;
    }

    private static (double Cos, double Alpha) Shape(double frequency, double q)
    {
        double w = Math.Tau * Math.Min(frequency, Rate * 0.45) / Rate;
        return (Math.Cos(w), Math.Sin(w) / (2 * q));
    }
}
