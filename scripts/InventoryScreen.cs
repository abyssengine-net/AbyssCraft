using System.Numerics;

namespace AbyssCraft;

/// <summary>
/// The inventory, <c>ui/inventory.ui</c>, opened over the world with E and holding the game while
/// it is open: the 27 slots of the inventory above the hotbar's nine. The mouse going down on a
/// slot — not a whole click — picks a stack up onto the pointer, puts it down, adds it to a stack of
/// its block or swaps it with another (<see cref="Inventory.Click"/>), as the genre has it; what the
/// pointer carries is drawn just off its tip. E or Escape closes it, what it carries put back.
/// </summary>
partial class InventoryScreen
{
    // Where what the pointer carries is drawn from its tip: down and to the right, so it never covers
    // the slot clicked.
    private static readonly Vector2 Off = new(10f, 10f);

    private readonly SlotView[] _slots = new SlotView[Inventory.Size];
    private int _drawn = -1;

    /// <summary>The screen shown now, from its OnShown to its OnHidden; null while none is.</summary>
    internal static InventoryScreen? Current { get; private set; }

    /// <summary>Whether Escape asked it to close since it was shown.</summary>
    internal bool CloseAsked { get; private set; }

    partial void OnShown()
    {
        Current = this;
        // The hotbar's slots in the row below, the inventory's above, each telling the inventory its click.
        for (int slot = 0; slot < Inventory.Size; slot++)
        {
            int clicked = slot;
            _slots[slot] = (slot < Inventory.Hotbar ? Belt : Store).Add<SlotView>();
            _slots[slot].Pressed += () => Inventory.Click(clicked, half: false);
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
        if (_slots[0] is null)
        {
            return;
        }

        if (_drawn != Inventory.Version)
        {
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
