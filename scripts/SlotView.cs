using Abyss.Core;

namespace AbyssCraft;

/// <summary>
/// A slot of the hotbar or the inventory, an instance of <c>ui/slot.ui</c>: the icon of the block
/// it holds, how many where more than one, and lit where it is the one held.
/// </summary>
partial class SlotView
{
    /// <summary>Heard as the mouse presses the slot down, before it is let go of: what picks a stack up and puts it down, as the genre has it.</summary>
    public event Action? Pressed;

    /// <summary>Shows <paramref name="stack"/>, its icon from <paramref name="icons"/>, lit where <paramref name="held"/>.</summary>
    internal void Show(Stack stack, bool held, Icons icons)
    {
        if (stack.IsEmpty || icons.At(stack.Block) is not (int x, int y))
        {
            Icon.ClearImage();
            Count.SetText(ReadOnlySpan<char>.Empty);
        }
        else
        {
            Icon.SetImage(icons.Image, ImageRegion.At(x, y, Icons.Size, Icons.Size));
            if (stack.Count > 1)
            {
                Count.SetText($"{stack.Count}");
            }
            else
            {
                Count.SetText(ReadOnlySpan<char>.Empty);
            }
        }

        Slot.ToggleClass("held", held);
    }

    partial void OnSlotPressed() => Pressed?.Invoke();
}
