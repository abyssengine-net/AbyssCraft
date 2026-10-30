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

    // What it was last asked to show, drawn as soon as it is shown: a slot made from its document
    // is there at once in the editor, which reads the document from its file, but a frame or more
    // later in a built game, which loads it from its pack.
    private (Stack Stack, bool Held, Icons Icons)? _wanted;
    private bool _shown;

    /// <summary>Shows <paramref name="stack"/>, its icon from <paramref name="icons"/>, lit where <paramref name="held"/>; once it is there to show it in.</summary>
    internal void Show(Stack stack, bool held, Icons icons)
    {
        _wanted = (stack, held, icons);
        if (_shown)
        {
            Draw(stack, held, icons);
        }
    }

    partial void OnShown()
    {
        _shown = true;
        if (_wanted is (Stack stack, bool held, Icons icons))
        {
            Draw(stack, held, icons);
        }
    }

    private void Draw(Stack stack, bool held, Icons icons)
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
