using System.Globalization;
using Rhome.Core;

namespace Rhome.App;

/// <summary>One copy of a species in the living dex's list: who it is and where it is.</summary>
/// <param name="Id">The bank's ID for it, to show it in the bank.</param>
/// <param name="Name">Its nickname, or its species when it has none, with its level, e.g. "Sparky · Lv32 ♂".</param>
/// <param name="Where">"Starters slot 3" for one in the bank; "Out in Emerald (Thor), box 3 slot 7" for one in a game.</param>
/// <param name="IsAway">Out in a game: the bank can't show it, only say where it is.</param>
public sealed record DexCopy(Guid Id, string Name, string Where, bool IsAway);

/// <summary>What the living dex screen (issue #52) says: the counts, each species, and every copy of one.</summary>
public static class DexText
{
    /// <summary>"#025".</summary>
    public static string Number(int species) => "#" + species.ToString("D3", CultureInfo.InvariantCulture);

    /// <summary>"412 / 649": species owned, of every species a Tier 1 game can hold.</summary>
    public static string Count(LivingDex dex) => $"{dex.Owned} / {dex.Total}";

    /// <summary>"Gen 1".</summary>
    public static string Generation(DexRange generation) => $"Gen {generation.Generation}";

    /// <summary>"12 / 151": how many of a generation's species are owned.</summary>
    public static string Count(LivingDex dex, DexRange generation) => $"{dex.OwnedIn(generation)} / {generation.Count}";

    /// <summary>"#025 Pikachu".</summary>
    public static string Title(DexEntry entry) => $"{Number(entry.Species)} {EnglishNames.Species(entry.Species)}";

    /// <summary>How many copies the bank owns, and how many of them are out in a game.</summary>
    public static string Summary(DexEntry entry)
    {
        var away = entry.Copies.Count(c => !c.IsInBank);
        return (entry.Copies.Count, away) switch
        {
            (0, _) => "None in your bank yet.",
            (1, 0) => "1 copy, in the bank.",
            (1, 1) => "1 copy, out in a game. It still counts.",
            (var n, 0) => $"{n} copies, all in the bank.",
            (var n, var a) when a == n => $"{n} copies, all out in games. They still count.",
            (var n, var a) => $"{n} copies, {a} of them out in {(a == 1 ? "a game" : "games")}.",
        };
    }

    /// <summary>Every copy of a species, in the dex's order: those in the bank first.</summary>
    /// <param name="saveName">What to call a save the bank knows, by ID.</param>
    public static IReadOnlyList<DexCopy> Copies(Bank bank, DexEntry entry, Func<Guid, string> saveName) =>
        [.. entry.Copies.Select(p => new DexCopy(
            p.Id,
            Name(p),
            p.CheckedOut is { } away ? $"Out in {saveName(away.SaveId)}, {away.Slot}" : bank.Boxes.Describe(p.Slot),
            p.CheckedOut is not null))];

    static string Name(BankPokemon pokemon)
    {
        var summary = pokemon.Summary;
        var name = summary.IsNicknamed ? summary.Nickname : EnglishNames.Species(summary.Species);
        var gender = summary.Gender switch { 0 => " ♂", 1 => " ♀", _ => "" };
        return $"{name} · Lv{summary.Level}{gender}";
    }
}
