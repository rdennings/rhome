using PKHeX.Core;
using Rhome.Core;

namespace Rhome.App;

/// <summary>What rhome can tell about a checked-out Pokémon's placeholder (issue #51).</summary>
public enum PlaceholderState
{
    /// <summary>Out in its game, as far as rhome can tell.</summary>
    Out,

    /// <summary>
    /// Not in the slot it went into, but something else in its save has its personality value and trainer IDs: most
    /// likely it, moved in the game, or left somewhere outside the boxes such as the Day Care
    /// (<see cref="SaveContents.Elsewhere"/>). Not stale: rhome won't offer to clear a placeholder whose Pokémon may still be there.
    /// </summary>
    Moved,

    /// <summary>Stale: nothing in its save has its personality value and trainer IDs any more.</summary>
    LeftSave,

    /// <summary>Stale: its save isn't in My saves any more.</summary>
    SaveGone,
}

/// <summary>A placeholder's state, and what to tell the user about it.</summary>
/// <param name="Now">For <see cref="PlaceholderState.Moved"/>: where in its save it is now. When several Pokémon there
/// have its IDs, the one still exactly as rhome wrote it, or null when that doesn't single one out.</param>
public sealed record PlaceholderStatus(PlaceholderState State, string Text, SaveSlot? Now = null)
{
    /// <summary>Its placeholder can be cleared, once the user confirms (<see cref="Placeholders.ClearQuestion"/>).</summary>
    public bool IsStale => State is PlaceholderState.LeftSave or PlaceholderState.SaveGone;
}

/// <summary>
/// Checked-out placeholders (PLAN.md §2 "The bank", issue #51): where the Pokémon is ("currently in Emerald — Eve"),
/// and whether its placeholder has gone stale. Stale means one of two things only: its save is gone from My saves, or
/// the Pokémon is no longer in that save. Clearing one is a <see cref="ClearPlaceholderChange"/>, staged like any other
/// change, so the Save backs up the bank first.
/// </summary>
public static class Placeholders
{
    /// <summary>"Currently in Emerald — Eve", or null for a Pokémon in the bank.</summary>
    public static string? Where(Bank bank, BankPokemon record) => record.CheckedOut is null ? null : $"Currently in {InGame(bank, record)}";

    /// <summary>"Emerald — Eve": the game and trainer of the save a checked-out Pokémon is in.</summary>
    internal static string InGame(Bank bank, BankPokemon record) =>
        record.CheckedOut is { } away && SaveOf(bank, away) is { } save ? GameAndTrainer(save) : "a game";

    /// <summary>The game it's out in, e.g. "Emerald", for the line under a placeholder's sprite; null when it's in the bank.</summary>
    public static string? Game(Bank bank, BankPokemon record) => record.CheckedOut is not { } away ? null
        : SaveOf(bank, away) is { } save ? EnglishNames.Game(save.Game) : "Out";

    /// <summary>
    /// The placeholder against its save, open now as <paramref name="save"/>: is the Pokémon still in the slot it went
    /// into, somewhere else in the save, or gone from it? Null when it isn't out in this save, or rhome can't tell.
    /// </summary>
    public static PlaceholderStatus? InSave(Bank bank, BankPokemon record, Guid saveId, SaveFile save) =>
        InSave(bank, [record], saveId, save).GetValueOrDefault(record.Id);

    /// <summary>
    /// <see cref="InSave(Bank, BankPokemon, Guid, SaveFile)"/> for several placeholders, reading the save's slots at
    /// most once. Only placeholders of this save that rhome can tell about are in the result.
    /// </summary>
    public static IReadOnlyDictionary<Guid, PlaceholderStatus> InSave(Bank bank, IEnumerable<BankPokemon> records, Guid saveId, SaveFile save)
    {
        var result = new Dictionary<Guid, PlaceholderStatus>();
        List<SlotContents>? everything = null;
        foreach (var record in records)
        {
            if (record.CheckedOut is not { } away || away.SaveId != saveId)
                continue;
            // What rhome wrote into this save, as the bank keeps it.
            if (record.SnapshotIn(save.PKMType.Name)?.ToPkm() is not { } written)
                continue;

            var name = SaveOf(bank, away) is { } known ? GameAndTrainer(known) : "its game";
            everything ??= [.. SaveContents.Party(save), .. SaveContents.Boxes(save)];
            // Everything in the save with its IDs (issue #152: a clone or an older copy can sit there too).
            var copies = everything.Where(s => Identity.SameIds(s.Pokemon, written)).ToList();
            if (At(save, away.Slot) is { } there && Identity.SameIds(there, written))
            {
                var others = copies.Select(c => c.Where).Where(w => w != away.Slot).ToList();
                result[record.Id] = new PlaceholderStatus(PlaceholderState.Out, others.Count == 0
                    ? $"Still in {name}, {away.Slot}."
                    : $"Still in {name}, {away.Slot}, but {Slots(others)} there also " +
                      $"{(others.Count == 1 ? "holds a Pokémon" : "hold Pokémon")} with its personality value and trainer IDs, " +
                      "so bringing one back asks which one it is.");
                continue;
            }

            // Anything else in the save with its IDs may be it, so the placeholder isn't called stale.
            if (copies.Count == 1)
                result[record.Id] = new PlaceholderStatus(PlaceholderState.Moved,
                    $"It's no longer in {away.Slot}, where it went, but {name}'s {copies[0].Where} holds a Pokémon with its " +
                    "personality value and trainer IDs: most likely it, moved in the game. Bring it back from there to " +
                    "return it to its place in the bank.", copies[0].Where);
            else if (copies.Count > 1)
            {
                // Which one it is can't be told for sure. The one still exactly as rhome wrote it is the best lead to show.
                var untouched = copies.Where(c => Identity.AsWritten(record, c.Pokemon)).ToList();
                result[record.Id] = new PlaceholderStatus(PlaceholderState.Moved,
                    $"It's no longer in {away.Slot}, where it went, but {name}'s {Slots(copies.Select(c => c.Where).ToList())} " +
                    "hold Pokémon with its personality value and trainer IDs: most likely one of them is it, moved in the game. " +
                    "Bringing one back asks which one it is.", untouched.Count == 1 ? untouched[0].Where : null);
            }
            else if (SaveContents.Elsewhere(save).FirstOrDefault(o => Identity.SameIds(o.Pokemon, written)) is { } other)
                // Left at the Day Care, say: still in the save, just where rhome can't take it from.
                result[record.Id] = new PlaceholderStatus(PlaceholderState.Moved,
                    $"It's no longer in {away.Slot}, where it went, but {other.Place} in {name} holds a Pokémon with its " +
                    "personality value and trainer IDs: most likely it. rhome can't take Pokémon from there, so take it " +
                    "out in the game first, then bring it back to return it to its place in the bank.");
            else
                result[record.Id] = new PlaceholderStatus(PlaceholderState.LeftSave,
                    $"It's no longer in {name}: not in {away.Slot}, where it went, and nowhere else in that save either. " +
                    "Its placeholder can be cleared.");
        }
        return result;
    }

    /// <summary>
    /// The placeholder against My saves: is its save still there? Null when it isn't checked out, or when rhome can't
    /// tell, because My saves has never been scanned or couldn't be read.
    /// </summary>
    /// <remarks>
    /// A save My saves doesn't list because its generation is turned off (<see cref="MySaves.AllGames"/>), or one that's
    /// there but can't be read now (issue #158), isn't gone: clearing the placeholder would lose the Pokémon's record.
    /// </remarks>
    public static PlaceholderStatus? InMySaves(Bank bank, BankPokemon record, MySaves saves)
    {
        var status = InMySaves(bank, record, saves.AllGames, known: saves.ScannedAt is not null && saves.LoadProblem is null);
        if (status is null || record.CheckedOut is not { } away || SaveOf(bank, away) is not { } save)
            return status;
        if (status.State == PlaceholderState.SaveGone)
            return saves.AllUnreadable.Any(f => f.Was is { } was && Is(was, save))
                ? new PlaceholderStatus(PlaceholderState.Out, $"{GameAndTrainer(save)} can't be read now, so rhome can't look for it there.")
                : status;
        return saves.Games.Any(g => Is(g.Save, save))
            ? status
            : new PlaceholderStatus(PlaceholderState.Out, $"{GameAndTrainer(save)} isn't shown in My saves. {SaveText.WorksWith}");
    }

    /// <summary>My saves knows each game by its game and trainer name: a save with both may well be this one.</summary>
    static bool Is(SaveSummary found, BankSave save) => found.Game == save.Game && found.Trainer == save.Trainer.Name;

    /// <param name="games">The games in My saves.</param>
    /// <param name="known">False when the list can't be trusted to be complete: nothing is called gone then.</param>
    public static PlaceholderStatus? InMySaves(Bank bank, BankPokemon record, IReadOnlyList<FoundGame> games, bool known)
    {
        if (!known || record.CheckedOut is not { } away || SaveOf(bank, away) is not { } save)
            return null;
        var listed = games.Any(g => Is(g.Save, save));
        return listed
            ? new PlaceholderStatus(PlaceholderState.Out, $"Open {GameAndTrainer(save)} from My saves to check on it.")
            : new PlaceholderStatus(PlaceholderState.SaveGone,
                $"{GameAndTrainer(save)} isn't in My saves any more, so rhome can't look for it there. If the save only " +
                "moved, Scan now on My saves finds it again. Otherwise its placeholder can be cleared.");
    }

    /// <summary>What clearing the placeholder does, for the user to confirm before it's staged.</summary>
    public static string ClearQuestion(Bank bank, BankPokemon record)
    {
        var name = record.Summary.IsNicknamed ? record.Summary.Nickname : EnglishNames.Species(record.Summary.Species);
        var gens = record.Snapshots
            .Where(s => Snapshot.KnownFormats.Contains(s.Format))
            .Select(s => s.Format[^1] - '0')
            .Distinct()
            .Order()
            .Select(g => $"Gen {g}")
            .ToList();
        var data = gens.Count switch
        {
            0 => "everything the bank holds for it",
            1 => $"everything the bank holds for it (its {gens[0]} data)",
            _ => $"everything the bank holds for it (its {string.Join(", ", gens[..^1])} and {gens[^1]} data)",
        };
        return $"Clear {name}'s placeholder? The bank forgets it: {bank.Boxes.Describe(record.Slot)} is free again, and " +
               $"{data} goes with it. If it turns up again, it comes into the bank as a new Pokémon. " +
               "Nothing changes until you save, and the Save backs up the bank first, so it can still be recovered from " +
               "that backup (backups/bank).";
    }

    /// <summary>"Emerald — Eve".</summary>
    internal static string GameAndTrainer(BankSave save) => $"{EnglishNames.Game(save.Game)} — {save.Trainer.Name}";

    static BankSave? SaveOf(Bank bank, CheckOut away) => bank.Saves.Find(s => s.Id == away.SaveId);

    /// <summary>"box 1 slot 1", "party slot 2 and box 3 slot 7", "box 1 slot 1, box 1 slot 4 and box 2 slot 9".</summary>
    internal static string Slots(IReadOnlyList<SaveSlot> slots) => slots.Count switch
    {
        0 => "",
        1 => slots[0].ToString(),
        _ => $"{string.Join(", ", slots.Take(slots.Count - 1))} and {slots[^1]}",
    };

    /// <summary>The Pokémon in a slot, or null when it's empty or the save has no such slot.</summary>
    internal static PKM? At(SaveFile save, SaveSlot slot)
    {
        if (slot.IsParty)
            return slot.Slot >= 1 && slot.Slot <= save.PartyCount ? save.GetPartySlotAtIndex(slot.Slot - 1) : null;
        if (slot.Box is not { } box || box < 1 || box > save.BoxCount || slot.Slot < 1 || slot.Slot > save.BoxSlotCount)
            return null;
        var pk = save.GetBoxSlotAtIndex((box - 1) * save.BoxSlotCount + slot.Slot - 1);
        return pk.Species == 0 ? null : pk;
    }
}

/// <summary>One answer to "which Pokémon is coming back?": a checked-out record it may be.</summary>
public sealed record ReturnChoice(Guid Id, string Label);

/// <summary>
/// The question for an uncertain return (issue #51, PLAN.md §2): an import the core couldn't match for certain, with
/// the records it might be. Only checked-out records can be answered (one in the bank can't be coming back); the others
/// are mentioned, and keeping it as a new Pokémon is always offered. rhome never picks one itself.
/// </summary>
/// <param name="Choices">The placeholders it may be coming back to, with where each one is.</param>
/// <param name="InBank">The records in the bank that share its IDs, said in one line; null when there are none.</param>
/// <param name="Copies">When the save holds more than one Pokémon with these IDs and one of them was sent there from the
/// bank (issue #152): which slots, what rhome knows about which one it sent, and that the other can still come in as a
/// new Pokémon. Null otherwise.</param>
public sealed record ReturnQuestion(string Question, IReadOnlyList<ReturnChoice> Choices, string? InBank, string? Copies = null)
{
    public const string KeepAsNew = "Keep it as a new Pokémon";

    /// <param name="import">The import being asked about.</param>
    /// <param name="save">Its save, as the changes before it leave it.</param>
    /// <param name="copies">The save's other slots holding a Pokémon with the same IDs (<see cref="StageResult.Copies"/>).</param>
    public static ReturnQuestion For(Bank bank, IReadOnlyList<BankPokemon> candidates, ImportChange? import = null,
        SaveFile? save = null, IReadOnlyList<SaveSlot>? copies = null)
    {
        var choices = candidates
            .Where(c => !c.IsInBank)
            .Select(c => new ReturnChoice(c.Id,
                $"{Name(c)}, currently in {Placeholders.InGame(bank, c)} ({c.CheckedOut!.Slot}). Its place: {bank.Boxes.Describe(c.Slot)}"))
            .ToList();
        var inBank = candidates.Where(c => c.IsInBank).ToList();

        string? others = inBank.Count switch
        {
            0 => null,
            1 => $"{Name(inBank[0])} in {bank.Boxes.Describe(inBank[0].Slot)} has the same personality value and trainer IDs, " +
                 "but it's in the bank, so this one can't be it coming back.",
            _ => $"{string.Join(", ", inBank.Select(c => $"{Name(c)} in {bank.Boxes.Describe(c.Slot)}"))} have the same " +
                 "personality value and trainer IDs, but they're in the bank, so this one can't be one of them coming back.",
        };

        var question = choices.Count == 0
            ? "This one has the same personality value and trainer IDs as a Pokémon already in the bank. Bring it in as a new Pokémon?"
            : "This might be a Pokémon coming back to the bank. Is it one of these? If it is, it goes back to its place " +
              "and keeps what the bank holds for it. If you aren't sure, keep it as a new Pokémon.";
        var copiesLine = import is not null && save is not null && copies is { Count: > 0 }
            ? CopiesLine(bank, candidates, import, save, copies)
            : null;
        return new ReturnQuestion(question, choices, others, copiesLine);
    }

    /// <summary>
    /// Issue #152: the save holds this one and other Pokémon with its IDs, and the bank sent one of them there. Says
    /// where they all are, where rhome put it, and which one (if any) is still exactly as rhome wrote it: facts for the
    /// user to decide with. rhome doesn't decide on them, because a clone is just as untouched, and the copy with the
    /// progress is the one that changed.
    /// </summary>
    static string? CopiesLine(Bank bank, IReadOnlyList<BankPokemon> candidates, ImportChange import, SaveFile save,
        IReadOnlyList<SaveSlot> copies)
    {
        var sent = candidates.Where(c => c.CheckedOut?.SaveId == import.SaveId).ToList();
        if (sent.Count == 0)
            return null;
        var saveName = bank.Saves.Find(s => s.Id == import.SaveId) is { } known ? Placeholders.GameAndTrainer(known) : "This save";
        var line = $"{saveName} holds {copies.Count + 1} Pokémon with these IDs: this one, in {import.From}, and " +
                   $"{(copies.Count == 1 ? "the one" : "the ones")} in {Placeholders.Slots(copies)}. Only one of them can be " +
                   "the Pokémon the bank sent there, and rhome can't tell which on its own.";
        if (sent.Count == 1)
        {
            var record = sent[0];
            line += $" rhome put {Name(record)} into {record.CheckedOut!.Slot}.";
            var untouched = new[] { import.From }.Concat(copies)
                .Where(s => Placeholders.At(save, s) is { } pk && Identity.AsWritten(record, pk))
                .ToList();
            if (untouched.Count == copies.Count + 1)
                // A clone, or a copy made the same way: the same data, so the bank ends up the same either way.
                line += $" {(untouched.Count == 2 ? "Both" : "All of them")} are still exactly as rhome wrote it, so the " +
                        "bank gets the same data whichever one comes back.";
            else if (untouched.Count == 1)
                line += untouched[0] == import.From
                    ? " This one is still exactly as rhome wrote it."
                    : $" The one in {untouched[0]} is still exactly as rhome wrote it.";
            else if (untouched.Count > 1)
                line += $" The ones in {Placeholders.Slots(untouched)} are still exactly as rhome wrote it.";
        }
        return line + " Whichever one comes back, the other can still come into the bank as a new Pokémon.";
    }

    static string Name(BankPokemon pokemon) =>
        $"{(pokemon.Summary.IsNicknamed ? pokemon.Summary.Nickname : EnglishNames.Species(pokemon.Summary.Species))} · Lv{pokemon.Summary.Level}";
}
