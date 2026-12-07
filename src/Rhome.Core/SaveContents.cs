using System.Text.Json.Serialization;
using PKHeX.Core;

namespace Rhome.Core;

/// <summary>
/// Where a Pokémon sits in a save, counted from 1 the way the games show it.
/// </summary>
/// <param name="Box">The box number, or null for the party.</param>
/// <param name="Slot">The slot in the party (1–6) or in the box (1–30).</param>
public readonly record struct SaveSlot(int? Box, int Slot)
{
    [JsonIgnore]
    public bool IsParty => Box is null;

    public override string ToString() => Box is { } box ? $"box {box} slot {Slot}" : $"party slot {Slot}";
}

/// <summary>A Pokémon and the slot it was found in.</summary>
public sealed record SlotContents(SaveSlot Where, PKM Pokemon);

/// <summary>A Pokémon a save holds outside the party and boxes (<see cref="SaveContents.Elsewhere"/>).</summary>
/// <param name="Place">Where, as a phrase, e.g. "the Day Care".</param>
public sealed record OtherSlot(string Place, PKM Pokemon);

/// <summary>
/// Read-only view of what a save holds: the party, and every occupied box slot.
/// The slot numbers here are the addresses later commands (import, withdraw) use.
/// </summary>
public static class SaveContents
{
    /// <summary>The party, in order.</summary>
    public static IReadOnlyList<SlotContents> Party(SaveFile save) =>
        save.PartyData.Select((pk, i) => new SlotContents(new SaveSlot(null, i + 1), pk)).ToList();

    /// <summary>Every occupied box slot, box by box. Empty slots are left out.</summary>
    public static IReadOnlyList<SlotContents> Boxes(SaveFile save)
    {
        var perBox = save.BoxSlotCount;
        return save.BoxData
            .Select((pk, i) => new SlotContents(new SaveSlot(i / perBox + 1, i % perBox + 1), pk))
            .Where(s => s.Pokemon.Species != 0)
            .ToList();
    }

    /// <summary>
    /// The Pokémon a save holds outside the party and boxes, where rhome can't take them from: the Day Care, and the
    /// other places PKHeX knows (the Battle Box, the GTS, Game Sync, the Pokéwalker, a fused Kyurem). Empty places are
    /// left out. For telling whether a Pokémon is still in a save at all (issue #51): one left at the Day Care hasn't
    /// left the save.
    /// </summary>
    public static IReadOnlyList<OtherSlot> Elsewhere(SaveFile save)
    {
        var found = new List<OtherSlot>();
        // PKHeX's extra slots list the Day Care only for some games, so it's read directly for all of them.
        if (save is IDaycareStorage daycare)
            for (var i = 0; i < daycare.DaycareSlotCount; i++)
                Add("the Day Care", save.GetStoredSlot(daycare.GetDaycareSlot(i).Span));
        foreach (var slot in save.GetExtraSlots(all: true))
            if (slot.Type != StorageSlotType.Daycare)
                Add(Place(slot.Type), slot.Read(save));
        return found;

        void Add(string place, PKM pk)
        {
            if (pk.Species != 0)
                found.Add(new OtherSlot(place, pk));
        }
    }

    static string Place(StorageSlotType type) => type switch
    {
        StorageSlotType.BattleBox => "the Battle Box",
        StorageSlotType.GTS => "the GTS",
        StorageSlotType.PGL => "Game Sync",
        StorageSlotType.Pokéwalker => "the Pokéwalker",
        StorageSlotType.FusedKyurem => "the Kyurem fusion",
        _ => "a place outside the boxes",
    };

    /// <summary>The name the player gave a box (1-based), or the game's default name for it.</summary>
    public static string BoxName(SaveFile save, int box) =>
        save is IBoxDetailName named ? named.GetBoxName(box - 1) : BoxDetailNameExtensions.GetDefaultBoxName(box - 1);

    /// <summary>True when the Pokémon's original trainer is the save's own trainer (name and full ID).</summary>
    public static bool IsFromThisTrainer(SaveFile save, PKM pk) =>
        pk.OriginalTrainerName == save.OT && pk.ID32 == save.ID32;
}
