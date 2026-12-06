namespace Rhome.Core;

/// <summary>
/// Export and import of the whole bank (issue #53, PLAN.md §2 "Safety"): one plain JSON file in the same format as the
/// bank's own storage (<see cref="BankJson"/>), so it's the user's to keep, and the stopgap "sync" between devices.
/// </summary>
/// <remarks>
/// Picking where the file goes, or which file to import, is the platform's job; this works on bytes and on the stored
/// bank file the platform hands over.
/// </remarks>
public static class BankExchange
{
    /// <summary>
    /// The bank as an export file. The bytes are checked with <see cref="BankValidation"/> before they're handed out,
    /// so every export can be imported again.
    /// </summary>
    /// <exception cref="InvalidOperationException">The bank breaks its own rules, or doesn't read back.</exception>
    public static byte[] Export(Bank bank)
    {
        var bytes = BankJson.ToBytes(bank);
        if (BankValidation.Validate(bytes).Problem is { } problem)
            throw new InvalidOperationException($"rhome built an export it can't read back ({problem}).");
        return bytes;
    }

    /// <summary>
    /// Replaces the stored bank with <paramref name="imported"/> (checked with <see cref="BankValidation"/>, and
    /// confirmed by the user). The stored file is kept as a bank snapshot first, byte for byte, even when it can't be
    /// read, so nothing that was there is lost. The new bank is built in full before anything is touched, and the file
    /// is replaced in one step (<see cref="IStoredFile.Replace"/>).
    /// </summary>
    /// <exception cref="InvalidOperationException">The bank breaks its own rules; nothing was changed.</exception>
    public static void Replace(IStoredFile bankFile, IBackups backups, Bank imported, DateTimeOffset now)
    {
        var contents = BankJson.ToBytes(imported); // throws for a broken bank, before anything is touched

        if (bankFile.Exists)
        {
            byte[] before;
            using (var stream = bankFile.OpenRead())
            using (var copy = new MemoryStream())
            {
                stream.CopyTo(copy);
                before = copy.ToArray();
            }
            backups.KeepBank(before, now);
        }

        bankFile.Replace(contents);
    }
}
