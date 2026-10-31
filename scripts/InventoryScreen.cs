using System.Numerics;

namespace AbyssCraft;

/// <summary>
/// The inventory, <c>ui/inventory.ui</c>, opened over the world with E and holding the game while
/// it is open: the 27 slots of the inventory above the hotbar's nine, or in Creative every block
/// there is (<see cref="Modes.Items"/>). The mouse going down on a slot — not a whole click — picks a
/// stack up onto the pointer, puts it down, adds it to a stack of its block or swaps it with another
/// (<see cref="Inventory.Click"/>), as the genre has it; one of Creative's blocks gives a whole stack
/// of it, or throws away what the pointer carries (<see cref="Inventory.Take"/>). What the pointer
/// carries is drawn just off its tip. E or Escape closes it, what it carries put back.
/// </summary>
partial class InventoryScreen
{
    // Where what the pointer carries is drawn from its tip: down and to the right, so it never covers
    // the slot clicked.
    private static readonly Vector2 Off = new(10f, 10f);

    private SlotView[] _slots = [];
    private SlotView[] _blocks = [];
    private int _drawn = -1;

    /// <summary>The screen shown now, from its OnShown to its OnHidden; null while none is.</summary>
    internal static InventoryScreen? Current { get; private set; }

    /// <summary>Whether Escape asked it to close since it was shown.</summary>
    internal bool CloseAsked { get; private set; }

    partial void OnShown()
    {
        Current = this;
        bool creative = Modes.Creative;
        Title.SetText(creative ? "Blocks" : "Inventory");

        // The hotbar's slots in the row below, and above them the inventory's or Creative's blocks,
        // each telling the inventory its click.
        _slots = new SlotView[creative ? Inventory.Hotbar : Inventory.Size];
        for (int slot = 0; slot < _slots.Length; slot++)
        {
            int clicked = slot;
            _slots[slot] = (slot < Inventory.Hotbar ? Belt : Store).Add<SlotView>();
            _slots[slot].Pressed += () => Inventory.Click(clicked, half: false);
        }

        _blocks = creative ? new SlotView[Modes.Items.Count] : [];
        for (int i = 0; i < _blocks.Length; i++)
        {
            Block block = Modes.Items[i];
            _blocks[i] = Store.Add<SlotView>();
            _blocks[i].Pressed += () => Inventory.Take(block);
        }

        _drawn = -1;
    }

    partial void OnCancel() => CloseAsked = true;

    partial void OnHidden()
    {
        if (Current == this)
        {
            Current = null;
        }
    }

    /// <summary>A frame of the screen: the slots drawn again where the inventory changed, and what the pointer carries kept under it.</summary>
    internal void Step(Icons icons)
    {
        if (_slots.Length == 0 || _slots[0] is null)
        {
            return;
        }

        if (_drawn != Inventory.Version)
        {
            if (_drawn == -1)
            {
                for (int i = 0; i < _blocks.Length; i++)
                {
                    _blocks[i].Show(new Stack(Modes.Items[i], 1), held: false, icons);
                }
            }

            ReadOnlySpan<Stack> slots = Inventory.Slots;
            for (int slot = 0; slot < _slots.Length; slot++)
            {
                _slots[slot].Show(slots[slot], held: false, icons);
            }

            Stack carried = Inventory.Cursor;
            if (carried.IsEmpty || icons.At(carried.Block) is not (int x, int y))
            {
                CarriedIcon.ClearImage();
                CarriedCount.SetText(ReadOnlySpan<char>.Empty);
            }
            else
            {
                CarriedIcon.SetImage(icons.Image, Abyss.Core.ImageRegion.At(x, y, Icons.Size, Icons.Size));
                if (carried.Count > 1)
                {
                    CarriedCount.SetText($"{carried.Count}");
                }
                else
                {
                    CarriedCount.SetText(ReadOnlySpan<char>.Empty);
                }
            }

            _drawn = Inventory.Version;
        }

        if (World.Ui.Pointer is Vector2 pointer)
        {
            Carried.MoveTo(pointer + Off);
        }
    }
}
