using Rhome.Core;

namespace Rhome.App;

/// <summary>How a found game reads in the app.</summary>
public static class SaveText
{
    /// <summary>What rhome reads now, and where to turn on the rest.</summary>
    public const string WorksWith =
        "rhome works with the Gen 3 games for now. Gen 4 and Gen 5 can be turned on in Settings, under Beta features.";

    /// <summary>The game and trainer, e.g. "Platinum (Eve)"; the file's name for a likely ROM hack, e.g. "Pokemon Unbound 2.1.0".</summary>
    public static string Title(FoundGame game) => game.LikelyHack is null ? Title(game.Save) : game.FileTitle;

    /// <summary>An unreadable file: the game and trainer it had when rhome could last read it, otherwise its name.</summary>
    public static string Title(ScannedFile file) =>
        file.Was is { } was && SaveNames.Conflict(file.Entry.RelativePath, was.Game) is null ? Title(was) : file.Title;

    static string Title(SaveSummary save) => $"{EnglishNames.Game(save.Game)} ({save.Trainer})";

    /// <summary>
    /// The second line: play time and where it is, then which copy the emulator loads when there's more than one
    /// (PLAN.md §2 "One game, two saves"), so nobody edits the copy the game ignores.
    /// </summary>
    public static string Detail(FoundGame game)
    {
        var where = game.Loaded.Where;
        var text = Place(game.Loaded);
        // A hack may keep its play time elsewhere, so what rhome reads there means nothing.
        if (game.LikelyHack is null)
            text = $"{game.Save.PlayTime} played · {text}";
        if (!game.Save.IsSupported)
            text += $" · Gen {game.Save.Generation}: not supported yet";
        if (!game.HasSeveralCopies)
            return text;

        var emulator = where.Emulator?.Name ?? "The emulator";
        var loads = game.Certainty == LoadCertainty.Known ? "loads" : "probably loads";
        text += $"\n{game.Copies.Count} copies: {emulator} {loads} the one {Place(where)}.";
        if (game.LoadedCopyIsNotASave)
            text += $" ⚠ That copy {(game.Loaded.Entry.Size == 0 ? "is empty" : "isn't a save rhome recognizes")}, so the game won't see the save {Place(game.Copies.First(c => c.Save is not null).Where)}.";
        return text;
    }

    /// <summary>The second line for an unreadable file: where it is.</summary>
    public static string Detail(ScannedFile file) => Place(file);

    static string Place(ScannedFile file) => $"{file.Where.Name} · {file.Entry.RelativePath}";

    /// <summary>The warning under a game rhome won't open: most likely a ROM hack (issue #162), or damaged. Null for the rest.</summary>
    public static string? Warning(FoundGame game) => game.LikelyHack is { } hack ? $"⚠ This save {hack}" : Damaged(game);

    /// <summary>The warning under an unreadable file (issue #158).</summary>
    public static string Warning(ScannedFile file) => $"⚠ Unreadable: this file {file.Unreadable} rhome won't open it or write to it.";

    /// <summary>
    /// The warning under a game whose loaded copy is damaged (issue #145), e.g. "⚠ This save fails its own checksums, …";
    /// null when it isn't.
    /// </summary>
    public static string? Damaged(FoundGame game) =>
        game.Damage is { } damage ? $"⚠ This save {damage} rhome won't open it to move Pokémon in or out." : null;

    /// <summary>Why a likely ROM hack or a damaged game doesn't open, when it's tapped.</summary>
    public static string Refused(FoundGame game) =>
        $"{Title(game)} {game.LikelyHack ?? game.Damage} rhome won't move Pokémon in or out of it.";

    /// <summary>Why an unreadable file doesn't open, when it's tapped.</summary>
    public static string Refused(ScannedFile file) => $"{Title(file)} {file.Unreadable} rhome won't open it or write to it.";

    /// <summary>What's wrong with a file, for the log: unreadable, most likely a ROM hack's, or damaged; null when nothing is.</summary>
    public static string? Trouble(ScannedFile file) =>
        file.Unreadable is { } unreadable ? $"unreadable: {file.Entry.RelativePath} in {file.Where.Name} {unreadable}"
        : file.LikelyHack is { } hack ? $"not opened: {file.Entry.RelativePath} in {file.Where.Name} {hack}"
        : file.Save is { IsDamaged: true } ? Damaged(file)
        : null;

    /// <summary>Saves that were found but aren't listed, because rhome doesn't read their generation now.</summary>
    public static string Hidden(int count) =>
        $"{(count == 1 ? "1 save from another generation isn't" : $"{count} saves from other generations aren't")} shown: {WorksWith}";

    /// <summary>A copy found damaged, for the log, e.g. "damaged: Platinum.sav in melonDS · … fails its own checksums, …".</summary>
    public static string Damaged(ScannedFile file) =>
        $"damaged: {file.Entry.RelativePath} in {file.Where.Name} {file.Save?.Damage}";

    /// <summary>
    /// One copy of a game, for the opened save: where it is, how big, when it changed, whether it's damaged, and whether
    /// it's the one the emulator loads.
    /// </summary>
    public static string Copy(FoundGame game, ScannedFile copy)
    {
        var what = copy.Save is null ? (copy.Entry.Size == 0 ? "not a save (empty)" : "not a save rhome recognizes")
            : copy.Save.IsDamaged ? $"{copy.Save.PlayTime} played · ⚠ damaged"
            : $"{copy.Save.PlayTime} played";
        var text = $"{copy.Where.Name} · {copy.Entry.RelativePath} · {Size(copy.Entry.Size)} · " +
                   $"changed {copy.Entry.LastModified.ToLocalTime():g} · {what}";
        if (!game.HasSeveralCopies)
            return text;
        return ReferenceEquals(copy, game.Loaded)
            ? text + (game.Certainty == LoadCertainty.Known ? " · the emulator loads this one" : " · the emulator probably loads this one")
            : text + " · the emulator ignores this one";
    }

    /// <summary>A save the launch check found gone.</summary>
    public static string Gone(ScannedFile file) =>
        $"{file.Entry.RelativePath} is gone from {file.Where.Name}. If it moved, tap Scan now.";

    /// <summary>Folders that couldn't be reached; what was known about their saves stays.</summary>
    public static string CantReach(IEnumerable<string> folders) =>
        $"Can't reach {string.Join(", ", folders)} right now, so its saves show as they were. " +
        "Is the SD card in? Tap Settings, then Set up again to pick it again.";

    static string Size(long bytes) => bytes switch
    {
        0 => "empty",
        < 1024 => $"{bytes} bytes",
        _ => $"{bytes / 1024} KB",
    };

    static string Place(ScanFolder folder) => folder.Folder is { } f ? (f.RomFolder ? f.Name : "in " + f.Name) : "in " + folder.Name;
}
