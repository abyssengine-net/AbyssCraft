namespace AbyssCraft;

/// <summary>Some of one block in a slot: none where the count is nothing.</summary>
/// <param name="Block">The block.</param>
/// <param name="Count">How many, at most <see cref="Inventory.Most"/>.</param>
public readonly record struct Stack(Block Block, int Count)
{
    /// <summary>Whether the slot holds nothing.</summary>
    public bool IsEmpty => Count <= 0 || Block == Block.Air;
}

/// <summary>
/// What the player carries: nine slots of the hotbar, picked with 1 to 9 and the wheel, and 27 more
/// the inventory screen shows, each a stack of one block, at most 64. What is broken goes in, the
/// hotbar first, onto stacks of it before empty slots; what is placed comes out of the slot held.
/// On the inventory screen a stack is picked up onto the cursor, put down, split and swapped.
/// </summary>
public static class Inventory
{
    /// <summary>How many slots the hotbar is: the first of <see cref="Slots"/>.</summary>
    public const int Hotbar = 9;

    /// <summary>How many slots there are, the hotbar's and the inventory's.</summary>
    public const int Size = 36;

    /// <summary>The most of a block a slot holds.</summary>
    public const int Most = 64;

    private static readonly Stack[] s_slots = new Stack[Size];

    /// <summary>Every slot, the hotbar's first.</summary>
    public static ReadOnlySpan<Stack> Slots => s_slots;

    /// <summary>Which slot of the hotbar is held.</summary>
    public static int Selected { get; private set; }

    /// <summary>What is held: the selected hotbar slot's stack.</summary>
    public static Stack Held => s_slots[Selected];

    /// <summary>What the cursor carries on the inventory screen, picked up from a slot.</summary>
    public static Stack Cursor { get; private set; }

    /// <summary>A number that changes whenever a slot, the cursor or the selection does: what the screens redraw by.</summary>
    public static int Version { get; private set; }

    /// <summary>Empties every slot and the cursor and holds the first slot: a new world's inventory.</summary>
    public static void Clear()
    {
        Array.Clear(s_slots);
        (Cursor, Selected) = (default, 0);
        Version++;
    }

    /// <summary>Every slot as it is now, a copy: what a save keeps.</summary>
    public static Stack[] Snapshot() => [.. s_slots];

    /// <summary>Takes the slots a save kept, the cursor empty and <paramref name="selected"/> held.</summary>
    public static void Restore(ReadOnlySpan<Stack> slots, int selected)
    {
        Array.Clear(s_slots);
        slots[..Math.Min(slots.Length, Size)].CopyTo(s_slots);
        Cursor = default;
        Selected = Math.Clamp(selected, 0, Hotbar - 1);
        Version++;
    }

    /// <summary>Holds a hotbar slot, 0 to 8.</summary>
    public static void Select(int slot)
    {
        slot = ((slot % Hotbar) + Hotbar) % Hotbar;
        if (slot != Selected)
        {
            Selected = slot;
            Version++;
        }
    }

    /// <summary>How many of a block would go in: the room left on stacks of it, and in every empty slot.</summary>
    public static int RoomFor(Block block)
    {
        int room = 0;
        foreach (Stack stack in s_slots)
        {
            room += stack.IsEmpty ? Most : stack.Block == block ? Most - stack.Count : 0;
        }

        return room;
    }

    /// <summary>Puts <paramref name="count"/> of a block in: onto stacks of it, the hotbar first, then into empty slots.</summary>
    /// <returns>How many did not fit.</returns>
    public static int Add(Block block, int count = 1)
    {
        if (block == Block.Air || count <= 0)
        {
            return 0;
        }

        int left = count;
        for (int slot = 0; slot < Size && left > 0; slot++)
        {
            if (s_slots[slot].Block == block && !s_slots[slot].IsEmpty && s_slots[slot].Count < Most)
            {
                int moved = Math.Min(left, Most - s_slots[slot].Count);
                s_slots[slot] = s_slots[slot] with { Count = s_slots[slot].Count + moved };
                left -= moved;
            }
        }

        for (int slot = 0; slot < Size && left > 0; slot++)
        {
            if (s_slots[slot].IsEmpty)
            {
                int moved = Math.Min(left, Most);
                s_slots[slot] = new Stack(block, moved);
                left -= moved;
            }
        }

        if (left != count)
        {
            Version++;
        }

        return left;
    }

    /// <summary>Takes one of what is held, for a block placed.</summary>
    /// <returns>False where nothing is held.</returns>
    public static bool TakeHeld()
    {
        Stack held = s_slots[Selected];
        if (held.IsEmpty)
        {
            return false;
        }

        s_slots[Selected] = held.Count > 1 ? held with { Count = held.Count - 1 } : default;
        Version++;
        return true;
    }

    /// <summary>
    /// A slot clicked on the inventory screen, as the genre has it. The whole of it: with nothing on
    /// the cursor, the slot's stack picked up; with a stack, put down where the slot is empty, added
    /// to the same block's as far as it holds, or swapped with another. Half of it: with nothing on
    /// the cursor, the larger half picked up; with a stack, one put down where the slot is empty or
    /// holds the same block.
    /// </summary>
    public static void Click(int slot, bool half)
    {
        if ((uint)slot >= Size)
        {
            return;
        }

        Stack there = s_slots[slot];
        Stack cursor = Cursor;
        if (cursor.IsEmpty)
        {
            if (there.IsEmpty)
            {
                return;
            }

            int taken = half ? (there.Count + 1) / 2 : there.Count;
            Cursor = there with { Count = taken };
            s_slots[slot] = there.Count > taken ? there with { Count = there.Count - taken } : default;
        }
        else if (there.IsEmpty || there.Block == cursor.Block)
        {
            int room = Most - (there.IsEmpty ? 0 : there.Count);
            int moved = Math.Min(half ? 1 : cursor.Count, room);
            if (moved <= 0)
            {
                return;
            }

            s_slots[slot] = new Stack(cursor.Block, (there.IsEmpty ? 0 : there.Count) + moved);
            Cursor = cursor.Count > moved ? cursor with { Count = cursor.Count - moved } : default;
        }
        else if (!half)
        {
            (s_slots[slot], Cursor) = (cursor, there);
        }
        else
        {
            return;
        }

        Version++;
    }

    /// <summary>What the cursor carries put back into the slots, as the inventory screen closes; what does not fit is lost.</summary>
    public static void PutBack()
    {
        if (!Cursor.IsEmpty)
        {
            Add(Cursor.Block, Cursor.Count);
            Cursor = default;
            Version++;
        }
    }

    /// <summary>
    /// A block on Creative's screen clicked, as the genre has it: with nothing on the cursor, a whole
    /// stack of it picked up; with something, what the cursor carries thrown away.
    /// </summary>
    public static void Take(Block block)
    {
        Cursor = Cursor.IsEmpty ? new Stack(block, Most) : default;
        Version++;
    }

    /// <summary>Holds the hotbar slot with <paramref name="block"/> in it, the first; false where none has.</summary>
    public static bool SelectHolding(Block block)
    {
        for (int slot = 0; slot < Hotbar; slot++)
        {
            if (!s_slots[slot].IsEmpty && s_slots[slot].Block == block)
            {
                Select(slot);
                return true;
            }
        }

        return false;
    }

    /// <summary>A whole stack of <paramref name="block"/> into the hotbar, as Creative's pick gives one: the first empty slot, else the one held, and held.</summary>
    public static void Give(Block block)
    {
        int slot = Selected;
        for (int each = 0; each < Hotbar; each++)
        {
            if (s_slots[each].IsEmpty)
            {
                slot = each;
                break;
            }
        }

        s_slots[slot] = new Stack(block, Most);
        Selected = slot;
        Version++;
    }

    /// <summary>Takes every slot's stack and the cursor's away, as the player dies: what they carried, to drop where they fell.</summary>
    public static Stack[] Empty()
    {
        List<Stack> carried = [.. s_slots.Where(stack => !stack.IsEmpty)];
        if (!Cursor.IsEmpty)
        {
            carried.Add(Cursor);
        }

        Array.Clear(s_slots);
        Cursor = default;
        Version++;
        return [.. carried];
    }
}
