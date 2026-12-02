using Abyss.Core;

namespace AbyssCraft;

/// <summary>
/// What the player sees over the world, <c>ui/hud.ui</c>: the crosshair; the hotbar's nine slots
/// along the bottom, the one held lit, drawn again as the inventory changes; in Survival the
/// player's life as ten hearts above its left end and, while the head is under water or still short
/// of breath, their breath as ten bubbles above its right (<see cref="Health"/>); a line said for a
/// while above them; and the view reddened a moment as the player is hurt and whitened by a bomb.
/// </summary>
partial class HudView
{
    // How long a line said stays, and the view red, in seconds; how long a whole flash takes to fade.
    private const float SayFor = 2.5f;
    private const float RedFor = 0.3f;
    private const float FlashFades = 1.8f;

    // Each mark nine texels square, side by side in one image: a whole heart, a half, an empty one,
    // and a bubble.
    private const int Mark = 9;
    private const int Whole = 0;
    private const int Half = 1;
    private const int Empty = 2;
    private const int Bubble = 3;

    private static readonly string[] HeartShape =
    [
        ".##...##.",
        "#rr#.#rr#",
        "#rwr#rrr#",
        "#rrrrrrr#",
        ".#rrrrr#.",
        "..#rrr#..",
        "...#r#...",
        "....#....",
        ".........",
    ];

    private static readonly string[] BubbleShape =
    [
        "...ooo...",
        ".oo...oo.",
        ".o.ww..o.",
        "o..w....o",
        "o.......o",
        "o.......o",
        ".o.....o.",
        ".oo...oo.",
        "...ooo...",
    ];

    private readonly SlotView[] _slots = new SlotView[Inventory.Hotbar];
    private ImageId _marks;
    private Icons? _marksFor;
    private UiElement[] _hearts = [];
    private UiElement[] _bubbles = [];
    private int _drawn = -1;
    private (int Life, int Bubbles, bool Shown)? _status;
    private int _hurts;
    private float _said;
    private float _red;
    private float _flash;
    private int _flashShown = -1;

    partial void OnShown()
    {
        for (int slot = 0; slot < _slots.Length; slot++)
        {
            _slots[slot] = Hotbar.Add<SlotView>();
        }

        _hearts = [Heart1, Heart2, Heart3, Heart4, Heart5, Heart6, Heart7, Heart8, Heart9, Heart10];
        _bubbles = [Bubble1, Bubble2, Bubble3, Bubble4, Bubble5, Bubble6, Bubble7, Bubble8, Bubble9, Bubble10];

        (_drawn, _status, _hurts, _said, _red, _flash, _flashShown) = (-1, null, Health.Hurts, 0f, 0f, 0f, -1);
        Showing(Game.Streamer is not null);
    }

    /// <summary>Shows it, or hides all of it: hidden at the title, with no world to play.</summary>
    internal void Showing(bool on) => Hud.ToggleClass("hidden", !on);

    /// <summary>Says <paramref name="text"/> above the bars for a while.</summary>
    internal void Say(string text)
    {
        Notice.SetText(text);
        NoticeRow.ToggleClass("hidden", false);
        _said = SayFor;
    }

    /// <summary>Whitens the view, by <paramref name="strength"/> from 0 to 1, fading: a bomb going off where it is seen.</summary>
    internal void Dazzle(float strength) => _flash = MathF.Max(_flash, Math.Clamp(strength, 0f, 1f));

    /// <summary>
    /// A frame of the HUD: the hotbar drawn again where the inventory changed since it was last, life
    /// and breath where they changed, and what was said, the red and the white faded.
    /// </summary>
    internal void Step(Icons icons, float elapsed)
    {
        if (_slots[0] is null)
        {
            return;
        }

        // The marks made again with each game's icons: an image made while a game played in the editor
        // is let go of as it stops, and the HUD stays from one play to the next.
        if (!ReferenceEquals(_marksFor, icons))
        {
            _marks = World.CreateImage(Mark * 4, Mark, Marks());
            World.SetImageSampling(_marks, new ImageSampling { Filter = ImportFilter.Point, Wrap = ImportWrap.Clamp });
            (_marksFor, _status) = (icons, null);
        }

        if (_drawn != Inventory.Version)
        {
            ReadOnlySpan<Stack> slots = Inventory.Slots;
            for (int slot = 0; slot < _slots.Length; slot++)
            {
                _slots[slot].Show(slots[slot], slot == Inventory.Selected, icons);
            }

            _drawn = Inventory.Version;
        }

        DrawStatus();

        if (_hurts != Health.Hurts)
        {
            _hurts = Health.Hurts;
            _red = RedFor;
            Hurt.ToggleClass("hidden", false);
        }
        else if (_red > 0f && (_red -= elapsed) <= 0f)
        {
            Hurt.ToggleClass("hidden", true);
        }

        if (_said > 0f && (_said -= elapsed) <= 0f)
        {
            NoticeRow.ToggleClass("hidden", true);
        }

        _flash = MathF.Max(0f, _flash - (elapsed / FlashFades));
        int shown = _flash <= 0.02f ? -1 : (int)MathF.Min(4f, (1f - _flash) * 5f);
        if (shown != _flashShown)
        {
            _flashShown = shown;
            Flash.ToggleClass("hidden", shown < 0);
            for (int level = 1; level <= 4; level++)
            {
                Flash.ToggleClass($"f{level}", shown == level);
            }
        }
    }

    // Life as hearts, whole, half or empty, and breath as bubbles, one for each tenth left, the rest
    // gone; none of it in Creative, and the bubbles only while they are short.
    private void DrawStatus()
    {
        bool shown = !Modes.Creative;
        int bubbles = Health.Under || Health.Breath < Health.MostBreath
            ? (int)MathF.Ceiling(Health.Breath / Health.MostBreath * _bubbles.Length)
            : -1;
        if (_status == (Health.Life, bubbles, shown))
        {
            return;
        }

        if (_status?.Shown != shown)
        {
            Status.ToggleClass("hidden", !shown);
        }

        for (int heart = 0; heart < _hearts.Length; heart++)
        {
            int left = Health.Life - (heart * 2);
            _hearts[heart].SetImage(_marks, Region(left >= 2 ? Whole : left == 1 ? Half : Empty));
        }

        Bubbles.ToggleClass("hidden", bubbles < 0);
        for (int bubble = 0; bubble < _bubbles.Length; bubble++)
        {
            if (bubble < bubbles)
            {
                _bubbles[bubble].SetImage(_marks, Region(Bubble));
            }
            else
            {
                _bubbles[bubble].ClearImage();
            }
        }

        _status = (Health.Life, bubbles, shown);
    }

    private static ImageRegion Region(int mark) => ImageRegion.At(mark * Mark, 0, Mark, Mark);

    // The marks, drawn texel by texel: a heart dark-edged and red, lit at its upper left, its half the
    // left of it with the right empty, an empty one dark; a bubble pale blue round a clear middle.
    private static byte[] Marks()
    {
        int width = Mark * 4;
        byte[] rgba = new byte[width * Mark * 4];
        for (int y = 0; y < Mark; y++)
        {
            for (int x = 0; x < Mark; x++)
            {
                char heart = HeartShape[y][x];
                uint red = heart == 'w' ? 0xff9a9affu : 0xd8202affu;
                Put(Whole, x, y, heart switch { '#' => 0x1c0c0cffu, 'r' or 'w' => red, _ => 0u });
                Put(Half, x, y, heart switch { '#' => 0x1c0c0cffu, 'r' or 'w' => x < 4 ? red : 0x3a1414b0u, _ => 0u });
                Put(Empty, x, y, heart switch { '#' => 0x1c0c0cffu, 'r' or 'w' => 0x3a1414b0u, _ => 0u });
                uint bubble = BubbleShape[y][x] switch { 'o' => 0x9ad8ffffu, 'w' => 0xffffffffu, _ => 0x3a7fd040u };
                Put(Bubble, x, y, Inside(x, y) ? bubble : 0u);
            }
        }

        return rgba;

        void Put(int mark, int x, int y, uint color)
        {
            int at = ((y * width) + (mark * Mark) + x) * 4;
            (rgba[at], rgba[at + 1], rgba[at + 2], rgba[at + 3]) = ((byte)(color >> 24), (byte)(color >> 16), (byte)(color >> 8), (byte)color);
        }

        // Within the bubble's round edge.
        static bool Inside(int x, int y) => ((x - 4) * (x - 4)) + ((y - 4) * (y - 4)) <= 18;
    }
}
