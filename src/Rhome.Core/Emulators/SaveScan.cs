using System.Diagnostics;
using System.Text.Json.Serialization;
using PKHeX.Core;

namespace Rhome.Core;

/// <summary>A folder to scan, and what it is.</summary>
/// <param name="Emulator">The emulator whose folder it is, or null for a save the user picked by hand (PLAN.md §2
/// "Fallback"), which is taken as it is.</param>
/// <param name="Folder">Which of the emulator's folders it is; null when <paramref name="Emulator"/> is.</param>
/// <param name="Access">The folder as the platform reaches it.</param>
public sealed record ScanFolder(KnownEmulator? Emulator, EmulatorFolder? Folder, ISaveFolder Access)
{
    /// <summary>What to call the folder in the app, e.g. "melonDS · next to the ROMs".</summary>
    public string Name => Emulator is null || Folder is null ? Access.DisplayName : $"{Emulator.Name} · {Folder.Name}";
}

/// <summary>What a save says about itself, for the saves list (PLAN.md §2: game, trainer, play time).</summary>
/// <param name="Damage">Why rhome won't write to the save (<see cref="SaveIntegrity.Damage"/>: cut short, failing its
/// checksums…), as the end of a sentence that starts with its name; null when it's sound, of a game rhome doesn't work
/// with yet, or not checked.</param>
/// <param name="Checked">Whether it was checked for damage when it was read. False for a save known from a list
/// stored before rhome did that (issue #145): the launch check then reads it once more to check it.</param>
public sealed record SaveSummary(
    GameVersion Game,
    byte Generation,
    string Trainer,
    bool IsSupported,
    int Hours,
    int Minutes,
    string? Damage = null,
    bool Checked = false)
{
    /// <summary>
    /// What <paramref name="save"/>, detected from <paramref name="bytes"/>, says about itself, and whether it's
    /// damaged. Checking costs a no-op write of the save on top of detecting it.
    /// </summary>
    public static SaveSummary Of(DetectedSave save, ReadOnlySpan<byte> bytes)
    {
        var summary = new SaveSummary(save.Game, save.Generation, save.Trainer, save.IsSupported, save.Save.PlayedHours, save.Save.PlayedMinutes);
        // A save of a game rhome doesn't work with yet says so already (SaveText); it isn't damaged for that.
        return summary with { Damage = save.IsSupported ? SaveIntegrity.Damage(save, bytes) : null, Checked = true };
    }

    [JsonIgnore]
    public bool IsDamaged => Damage is not null;

    /// <summary>Play time as the games show it, e.g. "15:22".</summary>
    [JsonIgnore]
    public string PlayTime => $"{Hours}:{Minutes:00}";
}

/// <summary>A save file a scan found.</summary>
/// <param name="Save">What it is, or null when it isn't a Pokémon save rhome recognizes (an empty file, another
/// game's save).</param>
/// <param name="Unreadable">For a file that should be a Pokémon save but isn't one rhome recognizes (issue #158): why,
/// as the end of a sentence that starts with its name. Null for a save, and for a file that may well be something else.</param>
/// <param name="Was">What an unreadable file was when rhome could last read it, if it ever could.</param>
public sealed record ScannedFile(ScanFolder Where, FolderEntry Entry, SaveSummary? Save, string? Unreadable = null, SaveSummary? Was = null)
{
    /// <summary>The file's name without its extension: for most emulators, the ROM's name.</summary>
    public string Title => SaveNames.Title(Entry.RelativePath);

    /// <summary>
    /// Why the file's name says it isn't really the game it was detected as, most likely a ROM hack (issue #162,
    /// <see cref="SaveNames.Conflict"/>); null when it doesn't. rhome doesn't open such a save, sound or not: a hack may
    /// keep its own data where the official game keeps something else.
    /// </summary>
    public string? LikelyHack => Save is { IsSupported: true } save ? SaveNames.Conflict(Entry.RelativePath, save.Game) : null;

    /// <summary>
    /// The generation of the game it holds, last held or (unreadable from the start) is named after; null when nothing
    /// tells.
    /// </summary>
    public byte? Generation => (Save ?? Was)?.Generation ?? (SaveNames.Hint(Entry.RelativePath) is { Game: not null } hint ? hint.Generation : null);
}

/// <summary>
/// One game's save, with every copy of it (PLAN.md §2 "One game, two saves"). Only games where at least one copy is a
/// Pokémon save are reported, but empty copies stay in the list: melonDS loads an empty file next to the ROM over a
/// real save in its own folder.
/// </summary>
/// <param name="Copies">Every copy, the one the emulator loads first.</param>
/// <param name="Loaded">The copy the emulator loads; changes to the others won't show in the game.</param>
public sealed record FoundGame(IReadOnlyList<ScannedFile> Copies, ScannedFile Loaded, LoadCertainty Certainty)
{
    /// <summary>What the game is: the loaded copy if that's a Pokémon save, otherwise the first copy that is.</summary>
    public SaveSummary Save => Named.Save!;

    /// <summary>The copy <see cref="Save"/> comes from.</summary>
    ScannedFile Named => Loaded.Save is not null ? Loaded : Copies.First(c => c.Save is not null);

    /// <summary>What to call it when it isn't really the game it was detected as (<see cref="LikelyHack"/>): its file's name.</summary>
    public string FileTitle => Named.Title;

    /// <summary>Why it's most likely a ROM hack's save (<see cref="ScannedFile.LikelyHack"/>), or null.</summary>
    public string? LikelyHack => Named.LikelyHack;

    public bool HasSeveralCopies => Copies.Count > 1;

    /// <summary>The copy the emulator loads isn't a Pokémon save (it's empty, say), but another copy is.</summary>
    public bool LoadedCopyIsNotASave => Loaded.Save is null;

    /// <summary>
    /// Why the copy the emulator loads is damaged (<see cref="SaveSummary.Damage"/>), or null when it isn't: rhome
    /// doesn't open such a save for transfers (issue #145).
    /// </summary>
    public string? Damage => Loaded.Save?.Damage;
}

/// <summary>How scanning one folder went.</summary>
public enum FolderScanState
{
    Scanned,

    /// <summary>The folder can't be reached: the SD card is out, or access was taken away.</summary>
    Unreachable,

    /// <summary>The folder was there, but listing it failed.</summary>
    Failed,
}

/// <param name="Files">Files listed in the folder (all of them, saves or not).</param>
/// <param name="Saves">Pokémon saves found in it.</param>
/// <param name="Error">Why it failed, for <see cref="FolderScanState.Failed"/>.</param>
public sealed record FolderReport(ScanFolder Folder, FolderScanState State, int Files, int Saves, TimeSpan Took, string? Error = null);

/// <param name="Unreadable">Files that should be Pokémon saves but aren't ones rhome recognizes (issue #158).</param>
/// <param name="Problems">Files that couldn't be read, one line each.</param>
public sealed record ScanResult(
    IReadOnlyList<FolderReport> Folders,
    IReadOnlyList<FoundGame> Games,
    IReadOnlyList<ScannedFile> Unreadable,
    IReadOnlyList<string> Problems);

/// <summary>
/// The full scan of the folders rhome has access to (PLAN.md §2 "First scan" and "Scan now"): lists each folder, reads
/// the files that can be saves, identifies each game from the save itself (save-first), checks each save for damage
/// (<see cref="SaveIntegrity.Damage"/>), and groups copies of one game. Listing and reading go through
/// <see cref="ISaveFolder"/>, so this runs the same on every platform.
/// </summary>
public static class SaveScan
{
    /// <summary>Scans <paramref name="folders"/>. Never throws for a folder or file it can't reach: it reports it.</summary>
    /// <param name="known">The files known from before, so a save that can't be recognized any more is reported as
    /// unreadable whatever its name (issue #158).</param>
    public static ScanResult Run(IEnumerable<ScanFolder> folders, IReadOnlyCollection<ScannedFile>? known = null)
    {
        var reports = new List<FolderReport>();
        var files = new List<ScannedFile>();
        var problems = new List<string>();

        foreach (var folder in folders)
        {
            var clock = Stopwatch.StartNew();
            if (!Reachable(folder.Access))
            {
                reports.Add(new FolderReport(folder, FolderScanState.Unreachable, 0, 0, clock.Elapsed));
                continue;
            }

            IReadOnlyList<FolderEntry> entries;
            try
            {
                entries = folder.Access.List(folder.Folder?.Depth ?? 0);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                reports.Add(new FolderReport(folder, FolderScanState.Failed, 0, 0, clock.Elapsed, ex.Message));
                continue;
            }

            int saves = 0;
            foreach (var entry in entries.Where(e => IsCandidate(folder, e)))
            {
                var before = known?.FirstOrDefault(k => ReferenceEquals(k.Where, folder) && k.Entry.Id == entry.Id);
                var (file, problem) = TryRead(folder, entry, before?.Save ?? before?.Was);
                if (problem is not null)
                    problems.Add(problem);
                files.Add(file);
                if (file.Save is not null)
                    saves++;
            }
            reports.Add(new FolderReport(folder, FolderScanState.Scanned, entries.Count, saves, clock.Elapsed));
        }

        var games = Group(files);
        return new ScanResult(reports, games, Unreadable(files, games), problems);
    }

    internal static bool Reachable(ISaveFolder folder)
    {
        try
        {
            return folder.IsAvailable();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>A file that can be a save: the emulator's save name, or anything the user picked by hand.</summary>
    static bool IsCandidate(ScanFolder folder, FolderEntry entry) =>
        folder.Emulator is not { } emulator || folder.Folder is not { } f || emulator.IsSaveFile(f, entry.RelativePath);

    /// <summary>
    /// What the file is, checked for damage, or why it couldn't be read. A file that isn't a Pokémon save is no problem.
    /// Never writes to the file.
    /// </summary>
    /// <param name="was">What it was when rhome could last read it, if it ever could.</param>
    internal static (ScannedFile File, string? Problem) TryRead(ScanFolder folder, FolderEntry entry, SaveSummary? was)
    {
        // Only files the size of a save are read, so a stray big file in a ROM folder isn't loaded.
        if (entry.Size is > 0 and <= int.MaxValue && SaveUtil.IsSizeValid((int)entry.Size))
        {
            try
            {
                var bytes = folder.Access.Open(entry.Id).Read();
                if (SaveDetector.Detect(bytes) is { } detected)
                    return (new ScannedFile(folder, entry, SaveSummary.Of(detected, bytes)), null);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return (new ScannedFile(folder, entry, null), $"couldn't read {entry.RelativePath} in {folder.Name}: {ex.Message}");
            }
        }

        var unreadable = ShouldBeASave(folder, entry, was) ? SaveIntegrity.Unrecognized(entry.Size) : null;
        return (new ScannedFile(folder, entry, null, unreadable, unreadable is null ? null : was), null);
    }

    /// <summary>
    /// Whether a file rhome doesn't recognize should have been a Pokémon save (issue #158). An emulator's save folder is
    /// full of other games' saves, so only one that was a Pokémon save before, was picked by hand, or is named after an
    /// official game counts. An empty file is normal for a game that hasn't saved yet, so its name isn't enough.
    /// </summary>
    static bool ShouldBeASave(ScanFolder folder, FolderEntry entry, SaveSummary? was) =>
        was is not null || (entry.Size > 0 && (folder.Emulator is null || SaveNames.Hint(entry.RelativePath) is { Game: not null }));

    /// <summary>
    /// The files among <paramref name="files"/> that should be Pokémon saves but can't be recognized. A copy of a game
    /// in <paramref name="games"/> isn't one of them: the game says so itself (<see cref="FoundGame.LoadedCopyIsNotASave"/>).
    /// </summary>
    public static List<ScannedFile> Unreadable(IEnumerable<ScannedFile> files, IEnumerable<FoundGame> games)
    {
        var copies = games.SelectMany(g => g.Copies).ToHashSet<ScannedFile>(ReferenceEqualityComparer.Instance);
        return files
            .Where(f => f.Unreadable is not null && !copies.Contains(f))
            .OrderBy(f => f.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Groups files into games with <see cref="SaveCopies"/>, and says which copy each emulator loads; a hand-picked
    /// file is a game of its own. Games with no Pokémon save among their copies are left out.
    /// </summary>
    public static List<FoundGame> Group(IEnumerable<ScannedFile> files)
    {
        var byFile = new Dictionary<EmulatorSaveFile, ScannedFile>(ReferenceEqualityComparer.Instance);
        var games = new List<FoundGame>();

        foreach (var file in files)
        {
            if (file.Where is { Emulator: { } emulator, Folder: { } folder })
                byFile[new EmulatorSaveFile(emulator, folder, file.Entry.RelativePath, file.Entry.Size, file.Entry.LastModified)] = file;
            else if (file.Save is not null)
                games.Add(new FoundGame([file], file, LoadCertainty.OnlyCopy));
        }

        foreach (var game in SaveCopies.Resolve(byFile.Keys))
        {
            var copies = game.Copies.Select(c => byFile[c]).ToList();
            if (copies.Any(c => c.Save is not null))
                games.Add(new FoundGame(copies, byFile[game.Loaded], game.Certainty));
        }

        return games
            .OrderBy(g => g.Save.Generation)
            .ThenBy(g => g.Save.Game)
            .ThenBy(g => g.Save.Trainer, StringComparer.Ordinal)
            .ToList();
    }
}
