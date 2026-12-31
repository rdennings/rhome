using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using PKHeX.Core;

namespace Rhome.Core;

/// <summary>What a save's file name says about its game.</summary>
/// <param name="Game">The official game it's named after; null when it's a Pokémon title but not an official Tier 1
/// game's ("Pokemon Unbound"), which is most likely a ROM hack.</param>
/// <param name="Generation">The generation of <paramref name="Game"/>; 0 without one.</param>
public sealed record SaveNameHint(GameVersion? Game, byte Generation);

/// <summary>
/// A second opinion on a save's game from its file name (issue #162): most emulators name a save after its ROM. The
/// save is still identified from its bytes (PLAN.md §2, save-first). The name never picks the game and never makes a
/// save writable; it only makes rhome more careful.
/// </summary>
public static partial class SaveNames
{
    /// <summary>The game titles, without spaces, accents and words like "Version", in the languages the games came out in.</summary>
    static readonly Dictionary<string, SaveNameHint> Titles = Build(
        (GameVersion.R, 3, "ruby rubin rubis rubino rubi"),
        (GameVersion.S, 3, "sapphire saphir zaffiro zafiro"),
        (GameVersion.E, 3, "emerald smaragd emeraude smeraldo esmeralda"),
        (GameVersion.FR, 3, "firered feuerrote rougefeu rossofuoco rojofuego"),
        (GameVersion.LG, 3, "leafgreen blattgrune vertfeuille verdefoglia verdehoja"),
        (GameVersion.D, 4, "diamond diamant diamante"),
        (GameVersion.P, 4, "pearl perl perle perla"),
        (GameVersion.Pt, 4, "platinum platin platine platino"),
        (GameVersion.HG, 4, "heartgold goldeneheartgold orheartgold oroheartgold"),
        (GameVersion.SS, 4, "soulsilver silbernesoulsilver argentsoulsilver argentosoulsilver platasoulsilver"),
        (GameVersion.B, 5, "black schwarze noire nera negra"),
        (GameVersion.W, 5, "white weisse blanche bianca blanca"),
        (GameVersion.B2, 5, "black2"),
        (GameVersion.W2, 5, "white2"));

    /// <summary>Words that say nothing about which game it is: "Version" in each language, ROM extensions, a copy's marks.</summary>
    static readonly HashSet<string> Filler =
        ["version", "versione", "edition", "edicion", "the", "rev", "v", "gba", "nds", "copy", "backup", "save"];

    /// <summary>The file name without its folders and extension: for most emulators, the ROM's name.</summary>
    public static string Title(string path)
    {
        var name = path[(path.LastIndexOf('/') + 1)..];
        return name.LastIndexOf('.') is > 0 and var dot ? name[..dot] : name;
    }

    /// <summary>What the file name says about the game, or null when it says nothing rhome can place.</summary>
    /// <param name="path">The file's name, or its path separated by <c>/</c>.</param>
    public static SaveNameHint? Hint(string path)
    {
        var title = Title(path);
        // Dump names keep regions, revisions and the like in brackets; only "(Hack)" there says anything about the game.
        var hack = Brackets().Matches(title).Any(m => Words(m.Value).Any(w => w is "hack" or "romhack"));
        var words = Words(Brackets().Replace(title, " "));

        // "1986 - Pokemon Emerald": release numbers come first. Any other word before "Pokemon" and it isn't a ROM's name.
        words = words.SkipWhile(IsNumber).ToList();
        var pokemon = 0;
        if (words is ["pokemon", ..])
            pokemon = 1;
        else if (words is ["pocket", "monsters", ..])
            pokemon = 2;
        words = words.Skip(pokemon).Where(w => !Filler.Contains(w)).ToList();

        var key = string.Concat(words.Where(w => !IsNumber(w)));
        if (key.Length == 0)
            return null;
        if (!hack && Titles.TryGetValue(key, out var official))
        {
            // "Black Version 2" is its own game, not a second copy of Black. Other numbers are versions or dates.
            var second = words.SkipWhile(IsNumber).SkipWhile(w => !IsNumber(w)).FirstOrDefault() == "2";
            return (official.Game, second) switch
            {
                (GameVersion.B, true) => Titles["black2"],
                (GameVersion.W, true) => Titles["white2"],
                _ => official,
            };
        }
        // Without "Pokemon" in front, an unknown name can be anything: a renamed save, another game.
        return pokemon > 0 ? new SaveNameHint(null, 0) : null;
    }

    /// <summary>
    /// Why the file name says a save isn't really the official game its bytes look like, as the end of a sentence that
    /// starts with the save's name; null when the name agrees or says nothing.
    /// </summary>
    /// <param name="detected">The game the save's bytes say.</param>
    public static string? Conflict(string path, GameVersion detected)
    {
        if (Hint(path) is not { } hint)
            return null;
        if (hint.Game is not { } named)
            return "looks like a ROM hack; rhome doesn't work with hacks yet.";
        return Agrees(named, detected)
            ? null
            : $"is named after {EnglishNames.Game(named)}, but holds a save of {EnglishNames.Game(detected)}, so it may be from a " +
              "ROM hack; rhome doesn't work with hacks yet.";
    }

    /// <summary>Whether a save detected as <paramref name="detected"/>, which may only say the pair, can be of <paramref name="named"/>.</summary>
    static bool Agrees(GameVersion named, GameVersion detected) => named == detected || detected == named switch
    {
        GameVersion.R or GameVersion.S => GameVersion.RS,
        GameVersion.FR or GameVersion.LG => GameVersion.FRLG,
        GameVersion.D or GameVersion.P => GameVersion.DP,
        GameVersion.HG or GameVersion.SS => GameVersion.HGSS,
        GameVersion.B or GameVersion.W => GameVersion.BW,
        GameVersion.B2 or GameVersion.W2 => GameVersion.B2W2,
        _ => named,
    };

    /// <summary>The words of a name: lower case, without accents or punctuation.</summary>
    static List<string> Words(string text)
    {
        var plain = new StringBuilder();
        foreach (var c in text.Replace("ß", "ss", StringComparison.Ordinal).Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                plain.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
        return [.. plain.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)];
    }

    /// <summary>A number, or a version such as "v1".</summary>
    static bool IsNumber(string word) => word.TrimStart('v') is { Length: > 0 } digits && digits.All(char.IsAsciiDigit);

    static Dictionary<string, SaveNameHint> Build(params (GameVersion Game, byte Generation, string Names)[] games) =>
        games.SelectMany(g => g.Names.Split(' ').Select(n => (n, new SaveNameHint(g.Game, g.Generation))))
            .ToDictionary(x => x.n, x => x.Item2, StringComparer.Ordinal);

    [GeneratedRegex(@"\([^)]*\)|\[[^\]]*\]")]
    private static partial Regex Brackets();
}
