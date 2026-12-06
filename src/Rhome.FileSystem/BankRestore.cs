using System.Globalization;
using Rhome.Core;

namespace Rhome.FileSystem;

/// <summary>A bank backup that reads as a bank (<see cref="BankRestore.NewestReadable"/>).</summary>
/// <param name="Path">The backup file.</param>
/// <param name="Taken">When it was taken: just before the Save made then, so it doesn't hold what that Save changed.</param>
/// <param name="Skipped">How many newer backups couldn't be read either.</param>
public sealed record BankBackup(string Path, DateTimeOffset Taken, int Skipped);

/// <summary>
/// Restoring the bank from its newest backup when <c>bank.json</c> can't be read (PLAN.md §2 "Safety", issue #55). The
/// damaged file is never deleted: it's kept in <c>backups/damaged/</c> first, which rhome never clears, so whatever it
/// still holds can be rescued by hand.
/// </summary>
public static class BankRestore
{
    /// <summary>The folder damaged bank files are kept in when a backup is restored over them.</summary>
    public static string DamagedFolder(AppStorage storage) => Path.Combine(storage.Backups.Root, "damaged");

    /// <summary>The newest bank backup that reads as a bank, skipping any that don't, or null when none does.</summary>
    public static BankBackup? NewestReadable(BackupFolder backups)
    {
        var all = backups.BankBackups();
        for (var i = all.Count - 1; i >= 0; i--)
            if (TryRead(all[i]) is not null)
                return new BankBackup(all[i], TakenAt(all[i]), all.Count - 1 - i);
        return null;
    }

    /// <summary>
    /// Puts <paramref name="backup"/> in place of the bank file, after keeping the bank file as it is in
    /// <see cref="DamagedFolder"/>. Returns the restored bank.
    /// </summary>
    /// <exception cref="BankFormatException">The backup doesn't read as a bank (any more); nothing was changed.</exception>
    /// <exception cref="IOException">A file couldn't be read or written. The bank file is either as it was or restored.</exception>
    public static Bank Restore(AppStorage storage, BankBackup backup, DateTimeOffset now)
    {
        var bytes = File.ReadAllBytes(backup.Path);
        var bank = BankJson.Read(new MemoryStream(bytes, writable: false));

        var file = storage.BankFile;
        if (file.Exists)
        {
            var stamp = now.UtcDateTime.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
            var kept = Path.Combine(DamagedFolder(storage), $"bank-{stamp}-{Guid.NewGuid():N}.json");
            new FileOnDisk(kept).Replace(File.ReadAllBytes(file.Path));
        }
        file.Replace(bytes);
        return bank;
    }

    static Bank? TryRead(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return BankJson.Read(stream);
        }
        catch (Exception ex) when (ex is BankFormatException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>When a backup was taken, from its name (<see cref="BackupFolder"/> names them by UTC time), or else its file time.</summary>
    static DateTimeOffset TakenAt(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        return name.Length >= 19 && DateTime.TryParseExact(name[..19], "yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var time)
            ? new DateTimeOffset(time, TimeSpan.Zero)
            : new DateTimeOffset(File.GetLastWriteTimeUtc(path), TimeSpan.Zero);
    }
}
