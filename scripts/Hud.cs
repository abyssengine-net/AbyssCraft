namespace AbyssCraft;

/// <summary>
/// What the player sees over the world, <c>ui/hud.ui</c>: the crosshair, and the hotbar's nine
/// slots along the bottom, the one held lit, drawn again as the inventory changes.
/// </summary>
partial class Hud
{
    private readonly SlotView[] _slots = new SlotView[Inventory.Hotbar];
    private int _drawn = -1;

    partial void OnShown()
    {
        for (int slot = 0; slot < _slots.Length; slot++)
        {
            _slots[slot] = Hotbar.Add<SlotView>();
        }

        _drawn = -1;
        Showing(Game.Streamer is not null);
    }

    /// <summary>Shows it, or hides all of it: hidden at the title, with no world to play.</summary>
    internal void Showing(bool on) => Hud2.ToggleClass("hidden", !on);

    /// <summary>A frame of the HUD: the hotbar drawn again where the inventory changed since it was last.</summary>
    internal void Step(Icons icons)
    {
        if (_drawn == Inventory.Version || _slots[0] is null)
        {
            return;
        }

        ReadOnlySpan<Stack> slots = Inventory.Slots;
        for (int slot = 0; slot < _slots.Length; slot++)
        {
            _slots[slot].Show(slots[slot], slot == Inventory.Selected, icons);
        }

        _drawn = Inventory.Version;
    }
}
