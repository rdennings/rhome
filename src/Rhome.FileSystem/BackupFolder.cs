using System.Globalization;
using Rhome.Core;

namespace Rhome.FileSystem;

/// <summary>
/// Backups in a folder (PLAN.md §2 "Safety"): <c>saves/&lt;save ID&gt;/</c> holds the last <see cref="Keep"/>
/// copies of each save from before rhome wrote it, and <c>bank/</c> the last <see cref="KeepForBank"/> copies of the
/// bank from before each change. Files are named by time, oldest first when sorted, so the newest is easy to find by
/// hand. Older copies are deleted only when a new one is written to the same folder, so lowering a count deletes
/// nothing until then.
/// </summary>
/// <param name="keepBank">How many bank snapshots to keep; the same as <paramref name="keep"/> when not given.</param>
public sealed class BackupFolder(string root, int keep = 10, int? keepBank = null) : IBackups
{
    public string Root { get; } = Path.GetFullPath(root);

    /// <summary>How many backups to keep per save. Older ones are deleted.</summary>
    public int Keep { get; } = AtLeastOne(keep, nameof(keep));

    /// <summary>How many snapshots of the bank to keep (issue #54). Older ones are deleted.</summary>
    public int KeepForBank { get; } = AtLeastOne(keepBank ?? keep, nameof(keepBank));

    public void KeepSave(Guid saveId, ReadOnlySpan<byte> contents, DateTimeOffset when) =>
        Write(Path.Combine(Root, "saves", saveId.ToString()), ".sav", contents, when, Keep);

    public void KeepBank(ReadOnlySpan<byte> contents, DateTimeOffset when) =>
        Write(Path.Combine(Root, "bank"), ".json", contents, when, KeepForBank);

    /// <summary>The backups of a save, oldest first.</summary>
    public IReadOnlyList<string> SaveBackups(Guid saveId) => List(Path.Combine(Root, "saves", saveId.ToString()));

    /// <summary>The bank backups, oldest first.</summary>
    public IReadOnlyList<string> BankBackups() => List(Path.Combine(Root, "bank"));

    void Write(string folder, string extension, ReadOnlySpan<byte> contents, DateTimeOffset when, int keep)
    {
        Directory.CreateDirectory(folder);
        var stamp = Stamp(when.UtcDateTime);
        // Names must sort in the order the backups were taken: the oldest by name are deleted, and the newest is the one
        // restored. With the clock set back, this backup's time would sort before the ones already there, and it would
        // be the first deleted, just before rhome writes over what it backs up. So it's never named earlier than the
        // newest one there: a millisecond after it instead.
        if (List(folder) is [.., var newest] && Taken(newest) is { } last && string.CompareOrdinal(stamp, Stamp(last)) <= 0)
            stamp = Stamp(last.AddMilliseconds(1));
        // A counter keeps two backups from the same millisecond apart, and still sorts in order.
        string path;
        var n = 1;
        do
            path = Path.Combine(folder, $"{stamp}-{n++:00}{extension}");
        while (File.Exists(path));

        new FileOnDisk(path).Replace(contents);

        var all = List(folder);
        foreach (var old in all.Take(Math.Max(0, all.Count - keep)).Where(old => old != path))
            File.Delete(old);
    }

    const string StampFormat = "yyyyMMdd-HHmmss-fff";

    static string Stamp(DateTime utc) => utc.ToString(StampFormat, CultureInfo.InvariantCulture);

    /// <summary>The UTC time a backup's name gives, or null for a file not named by <see cref="Write"/>.</summary>
    internal static DateTime? Taken(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        return name.Length >= StampFormat.Length && DateTime.TryParseExact(name[..StampFormat.Length], StampFormat,
            CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var time)
            ? time
            : null;
    }

    static int AtLeastOne(int keep, string name) =>
        keep >= 1 ? keep : throw new ArgumentOutOfRangeException(name, "Keep at least one backup.");

    static IReadOnlyList<string> List(string folder) =>
        Directory.Exists(folder)
            ? Directory.GetFiles(folder).Where(f => !Path.GetFileName(f).StartsWith('.')).Order(StringComparer.Ordinal).ToList()
            : [];
}
