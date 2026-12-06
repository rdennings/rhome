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
    /// likely it, moved in the game. Not stale: rhome won't offer to clear a placeholder whose Pokémon may still be there.
    /// </summary>
    Moved,

    /// <summary>Stale: nothing in its save has its personality value and trainer IDs any more.</summary>
    LeftSave,

    /// <summary>Stale: its save isn't in My saves any more.</summary>
    SaveGone,
}

/// <summary>A placeholder's state, and what to tell the user about it.</summary>
/// <param name="Now">For <see cref="PlaceholderState.Moved"/>: where in its save it is now.</param>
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
            if (At(save, away.Slot) is { } there && SameIds(there, written))
            {
                result[record.Id] = new PlaceholderStatus(PlaceholderState.Out, $"Still in {name}, {away.Slot}.");
                continue;
            }

            everything ??= [.. SaveContents.Party(save), .. SaveContents.Boxes(save)];
            // Anything else in the save with its IDs may be it, so the placeholder isn't called stale.
            if (everything.Find(s => SameIds(s.Pokemon, written)) is { } elsewhere)
                result[record.Id] = new PlaceholderStatus(PlaceholderState.Moved,
                    $"It's no longer in {away.Slot}, where it went, but {name}'s {elsewhere.Where} holds a Pokémon with its " +
                    "personality value and trainer IDs: most likely it, moved in the game. Bring it back from there to " +
                    "return it to its place in the bank.", elsewhere.Where);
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
    public static PlaceholderStatus? InMySaves(Bank bank, BankPokemon record, MySaves saves) =>
        InMySaves(bank, record, saves.Games, known: saves.ScannedAt is not null && saves.LoadProblem is null);

    /// <param name="games">The games in My saves.</param>
    /// <param name="known">False when the list can't be trusted to be complete: nothing is called gone then.</param>
    public static PlaceholderStatus? InMySaves(Bank bank, BankPokemon record, IReadOnlyList<FoundGame> games, bool known)
    {
        if (!known || record.CheckedOut is not { } away || SaveOf(bank, away) is not { } save)
            return null;
        // My saves knows each game by its game and trainer name: a save with both may well be this one, so it isn't gone.
        var listed = games.Any(g => (g.Loaded.Save ?? g.Copies.FirstOrDefault(c => c.Save is not null)?.Save) is { } s
                                    && s.Game == save.Game && s.Trainer == save.Trainer.Name);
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
    static string GameAndTrainer(BankSave save) => $"{EnglishNames.Game(save.Game)} — {save.Trainer.Name}";

    static BankSave? SaveOf(Bank bank, CheckOut away) => bank.Saves.Find(s => s.Id == away.SaveId);

    /// <summary>The same personality value and trainer IDs: the test the bank uses for a candidate (<see cref="Identity"/>).</summary>
    static bool SameIds(PKM pk, PKM written) =>
        pk.Species != 0 && pk.PID == written.PID && pk.TID16 == written.TID16 && pk.SID16 == written.SID16;

    /// <summary>The Pokémon in a slot, or null when it's empty or the save has no such slot.</summary>
    static PKM? At(SaveFile save, SaveSlot slot)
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
public sealed record ReturnQuestion(string Question, IReadOnlyList<ReturnChoice> Choices, string? InBank)
{
    public const string KeepAsNew = "Keep it as a new Pokémon";

    public static ReturnQuestion For(Bank bank, IReadOnlyList<BankPokemon> candidates)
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
        return new ReturnQuestion(question, choices, others);
    }

    static string Name(BankPokemon pokemon) =>
        $"{(pokemon.Summary.IsNicknamed ? pokemon.Summary.Nickname : EnglishNames.Species(pokemon.Summary.Species))} · Lv{pokemon.Summary.Level}";
}
