using PKHeX.Core;

namespace Rhome.Core;

/// <summary>
/// The living dex (issue #52, PLAN.md §2 "The bank"): for every species a Tier 1 game can hold, the copies the bank
/// owns. A checked-out Pokémon still counts: its place in the bank is kept, and it's marked as away. Eggs don't count
/// until they hatch. Read-only: building it changes nothing in the bank.
/// </summary>
/// <remarks>
/// The simple view only: one entry per species. Forms, shinies and regional dexes are layers for later (v1.2, #80).
/// </remarks>
public sealed class LivingDex
{
    /// <summary>
    /// The highest National Dex number a Tier 1 game (Gen 3–5) can hold: Black 2 and White 2's, from PKHeX's species
    /// tables (649).
    /// </summary>
    public static int MaxSpecies { get; } = PersonalTable.B2W2.MaxSpeciesID;

    /// <summary>
    /// The species each generation added, from PKHeX's species tables for the last games of each generation (Gen 1 is
    /// #1–151, Gen 2 #152–251, and so on to Gen 5).
    /// </summary>
    public static IReadOnlyList<DexRange> Generations { get; } = Ranges(
        PersonalTable.Y.MaxSpeciesID, PersonalTable.C.MaxSpeciesID, PersonalTable.E.MaxSpeciesID,
        PersonalTable.Pt.MaxSpeciesID, PersonalTable.B2W2.MaxSpeciesID);

    readonly DexEntry[] entries;

    LivingDex(DexEntry[] entries)
    {
        this.entries = entries;
        Owned = entries.Count(e => e.IsOwned);
    }

    /// <summary>One entry per species, #1 first, up to <see cref="MaxSpecies"/>.</summary>
    public IReadOnlyList<DexEntry> Entries => entries;

    /// <summary>The entry for a species, by National Dex number.</summary>
    public DexEntry this[int species] => entries[species - 1];

    /// <summary>How many species the bank has at least one of, away or not.</summary>
    public int Owned { get; }

    /// <summary>How many species there are to own.</summary>
    public int Total => entries.Length;

    /// <summary>How many of a generation's species the bank has at least one of.</summary>
    public int OwnedIn(DexRange range) => entries.Skip(range.First - 1).Take(range.Count).Count(e => e.IsOwned);

    /// <summary>
    /// The living dex of a bank. Each species lists its copies in the bank first, then those out in a game, each by
    /// box (in the order the user sees the boxes) and then by slot.
    /// </summary>
    public static LivingDex Of(Bank bank)
    {
        var copies = new List<BankPokemon>[MaxSpecies];
        var ordered = bank.Pokemon
            .OrderBy(p => p.IsInBank ? 0 : 1)
            .ThenBy(p => bank.Boxes.Position(p.Slot.Box))
            .ThenBy(p => p.Slot.Slot);
        foreach (var pokemon in ordered)
        {
            var species = pokemon.Summary.Species;
            if (species < 1 || species > MaxSpecies || IsEgg(pokemon))
                continue;
            (copies[species - 1] ??= []).Add(pokemon);
        }
        return new LivingDex([.. copies.Select((list, i) => new DexEntry((ushort)(i + 1), list ?? []))]);
    }

    static DexRange[] Ranges(params int[] lasts) =>
        [.. lasts.Select((last, i) => new DexRange(i + 1, i == 0 ? 1 : lasts[i - 1] + 1, last))];

    /// <summary>An egg isn't the species yet. The summary doesn't say, so its newest data does.</summary>
    static bool IsEgg(BankPokemon pokemon) => pokemon.Snapshots.Count > 0 && pokemon.Newest.ToPkm().IsEgg;
}

/// <summary>Whether the bank owns a species, and where.</summary>
public enum DexStatus
{
    /// <summary>The bank has none.</summary>
    NotOwned,

    /// <summary>At least one copy is in the bank.</summary>
    InBank,

    /// <summary>The bank owns it, but every copy is out in a game.</summary>
    Away,
}

/// <summary>One species in the living dex, and every copy the bank owns.</summary>
public sealed class DexEntry(ushort species, IReadOnlyList<BankPokemon> copies)
{
    /// <summary>The National Dex number.</summary>
    public ushort Species { get; } = species;

    /// <summary>Every copy the bank owns, those in the bank first (see <see cref="LivingDex.Of"/>).</summary>
    public IReadOnlyList<BankPokemon> Copies { get; } = copies;

    public bool IsOwned => Copies.Count > 0;

    public DexStatus Status => Copies.Count == 0 ? DexStatus.NotOwned
        : Copies.Any(c => c.IsInBank) ? DexStatus.InBank
        : DexStatus.Away;
}

/// <summary>A run of National Dex numbers, e.g. the species one generation added.</summary>
public readonly record struct DexRange(int Generation, int First, int Last)
{
    public int Count => Last - First + 1;

    public bool Contains(int species) => species >= First && species <= Last;
}
