using PKHeX.Core;

namespace Rhome.Core;

/// <summary>
/// Who a Pokémon read from a save is, as far as the bank can tell (PLAN.md §2 "The bank", §5).
/// </summary>
/// <param name="Match">The checked-out record it unmistakably is, or null.</param>
/// <param name="Candidates">Records it might be, for the UI to ask about. Empty when there's a match or no lead at all.</param>
/// <param name="Copies">When there are <paramref name="Candidates"/>: the other slots in the same save that hold a Pokémon
/// with its personality value and trainer IDs (a clone, or an older copy left behind). With any, rhome can't tell on its
/// own which of them is the one it sent there (issue #152).</param>
public sealed record IdentityMatch(BankPokemon? Match, IReadOnlyList<BankPokemon> Candidates, IReadOnlyList<SaveSlot> Copies)
{
    public static IdentityMatch None { get; } = new(null, [], []);
}

/// <summary>
/// Recognizing a Pokémon that comes back to the bank (issue #20). Gen 3–5 Pokémon have no encryption constant,
/// so the identity is the PID plus the original trainer's IDs and the origin game.
/// </summary>
public static class Identity
{
    /// <summary>
    /// Finds the bank record <paramref name="pk"/>, read from slot <paramref name="from"/> of <paramref name="save"/>
    /// (the bank's save <paramref name="saveId"/>), belongs to.
    /// </summary>
    /// <remarks>
    /// It's an unmistakable match only when exactly one record is checked out to this very save, the snapshot rhome
    /// wrote there (in this format) has the same PID, trainer ID, secret ID, OT name and origin game, and nothing else
    /// in the save has its PID and trainer IDs. Comparing with that snapshot rather than the fingerprint is what
    /// recognizes a Gen 5 Pokémon that got a new PID in Gen 4 or 3. Anything weaker is only a candidate, and the user
    /// decides: the same PID and IDs on a record that's checked out elsewhere or sitting in the bank, or a save holding
    /// two Pokémon with this identity (a clone, or an older copy left behind). Only one of those can be the Pokémon
    /// rhome sent, and merging the other would put the wrong data in the record (issue #152).
    /// </remarks>
    public static IdentityMatch Find(Bank bank, PKM pk, SaveFile save, Guid saveId, SaveSlot from)
    {
        var format = pk.GetType().Name;
        var strong = new List<BankPokemon>();
        var weak = new List<BankPokemon>();

        foreach (var record in bank.Pokemon)
        {
            var written = record.SnapshotIn(format)?.ToPkm();
            if (record.CheckedOut?.SaveId == saveId && written is not null && SameIdentity(written, pk))
                strong.Add(record);
            else if (SharesIds(record, pk))
                weak.Add(record);
        }

        if (strong.Count + weak.Count == 0)
            return IdentityMatch.None;
        var copies = CopiesOf(save, pk, from);
        if (strong.Count == 1 && copies.Count == 0)
            return new IdentityMatch(strong[0], [], []);
        return new IdentityMatch(null, [.. strong, .. weak], copies);
    }

    /// <summary>
    /// The slots of <paramref name="save"/>, other than <paramref name="from"/>, that hold a Pokémon with the same
    /// personality value and trainer IDs as <paramref name="pk"/>: the party first, then box by box.
    /// </summary>
    public static IReadOnlyList<SaveSlot> CopiesOf(SaveFile save, PKM pk, SaveSlot? from = null) =>
        [.. SaveContents.Party(save).Concat(SaveContents.Boxes(save))
            .Where(s => s.Where != from && SameIds(s.Pokemon, pk))
            .Select(s => s.Where)];

    /// <summary>
    /// The same personality value and trainer IDs: what makes a bank record a candidate, and two Pokémon in one save
    /// copies of each other. An empty slot is never the same.
    /// </summary>
    public static bool SameIds(PKM a, PKM b) =>
        a.Species != 0 && b.Species != 0 && a.PID == b.PID && a.TID16 == b.TID16 && a.SID16 == b.SID16;

    /// <summary>
    /// True when <paramref name="pk"/>'s data is exactly what the bank holds for <paramref name="record"/> in its format:
    /// for a record checked out to the save <paramref name="pk"/> was read from, the Pokémon as rhome wrote it there,
    /// untouched since. A fact to show the user when copies make a return uncertain, never a reason to merge on its own:
    /// a clone is just as untouched, and the copy that moved on in the game is the one with the progress.
    /// </summary>
    public static bool AsWritten(BankPokemon record, PKM pk)
    {
        if (record.SnapshotIn(pk.GetType().Name) is not { } written)
            return false;
        var data = new byte[pk.SIZE_STORED];
        pk.WriteDecryptedDataStored(data);
        return data.AsSpan().SequenceEqual(written.Data);
    }

    static bool SameIdentity(PKM a, PKM b) =>
        a.PID == b.PID
        && a.TID16 == b.TID16
        && a.SID16 == b.SID16
        && a.OriginalTrainerName == b.OriginalTrainerName
        && a.Version == b.Version;

    /// <summary>The same PID and trainer IDs as any of the record's snapshots, or as its fingerprint.</summary>
    static bool SharesIds(BankPokemon record, PKM pk)
    {
        var f = record.Fingerprint;
        if (f.PID == pk.PID && f.TID16 == pk.TID16 && f.SID16 == pk.SID16)
            return true;
        return record.Snapshots.Any(s =>
        {
            var old = s.ToPkm();
            return old.PID == pk.PID && old.TID16 == pk.TID16 && old.SID16 == pk.SID16;
        });
    }
}
