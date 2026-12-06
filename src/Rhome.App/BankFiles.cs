using System.Globalization;
using Rhome.Core;

namespace Rhome.App;

/// <summary>A bank export the user picked and rhome checked, waiting for the user to confirm the import.</summary>
/// <param name="FileName">The file's name, as the user knows it.</param>
/// <param name="Bank">The bank in the file.</param>
/// <param name="Question">What the import will do, for asking the user.</param>
public sealed record ImportCheck(string FileName, Bank Bank, string Question);

/// <summary>What an export or import step came to, for showing to the user.</summary>
/// <param name="Message">What happened, or why nothing did; null when the user cancelled the picker.</param>
/// <param name="Import">After a pick: the checked file, waiting to be confirmed; null when it was refused.</param>
public sealed record BankFileResult(string? Message, ImportCheck? Import = null)
{
    public static BankFileResult Cancelled { get; } = new(Message: null);
}

/// <summary>
/// Export and import of the whole bank (issue #53, PLAN.md §2 "Safety"). Export writes the saved bank, as one plain
/// JSON file in the bank's own format, wherever the user picks. Import reads a file the user picks, refuses one that
/// isn't a bank rhome can read, and replaces the bank only once the user confirms, keeping the old one as a bank
/// snapshot first.
/// </summary>
public sealed class BankFiles(IAppPlatform platform, PendingChanges pending)
{
    /// <summary>The largest file import reads. A personal bank is a few MB (PLAN.md §4); this stops a wrong pick early.</summary>
    public const long MaxImportBytes = 64L * 1024 * 1024;

    public const string MimeType = "application/json";

    /// <summary>The name the save picker suggests, e.g. <c>rhome-bank-2026-12-06.json</c>.</summary>
    public static string ExportName(DateTimeOffset now) =>
        $"rhome-bank-{now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.json";

    /// <summary>
    /// Writes the saved bank where the user picks. Pending changes aren't in it: they aren't part of the bank until
    /// they're saved.
    /// </summary>
    public async Task<BankFileResult> ExportAsync(DateTimeOffset now)
    {
        Bank bank;
        byte[] bytes;
        try
        {
            bank = platform.Storage.Bank.Load();
            bytes = BankExchange.Export(bank);
        }
        catch (Exception ex) when (ex is BankFormatException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return new($"The bank can't be exported: {ex.Message}");
        }

        try
        {
            var name = await platform.SaveFileAsync(ExportName(now), MimeType, bytes);
            return name is null ? BankFileResult.Cancelled : new($"Exported the bank ({Describe(bank)}) to {name}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return new($"The export couldn't be written (a file left there is incomplete): {ex.Message}");
        }
    }

    /// <summary>
    /// Asks the user for a bank export and checks it (<see cref="BankValidation"/>). Nothing changes yet: a file that
    /// passes comes back as <see cref="BankFileResult.Import"/>, to confirm with <see cref="Import"/>.
    /// </summary>
    public async Task<BankFileResult> PickImportAsync()
    {
        if (!pending.IsEmpty)
            return new(PendingRefusal);

        ReadFile? file;
        try
        {
            file = await platform.ReadFileAsync(MaxImportBytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return new($"The file couldn't be read, so nothing was imported: {ex.Message}");
        }
        if (file is null)
            return BankFileResult.Cancelled;

        var checkedFile = BankValidation.Validate(file.Contents);
        if (checkedFile.Bank is not { } bank)
            return new($"{file.Name} can't be imported, so nothing was changed. {checkedFile.Problem}");

        var current = pending.LoadProblem is null
            ? $"Your bank now holds {Describe(pending.Bank)}"
            : "Your bank now can't be read";
        var question = $"Replace your bank with {file.Name}? It holds {Describe(bank)}. " +
                       $"{current}; it's kept as a bank snapshot first.";
        return new(question, new ImportCheck(file.Name, bank, question));
    }

    /// <summary>Replaces the bank with a checked file the user confirmed, keeping the old bank as a snapshot first.</summary>
    public BankFileResult Import(ImportCheck file, DateTimeOffset now)
    {
        if (!pending.IsEmpty)
            return new(PendingRefusal);
        try
        {
            BankExchange.Replace(platform.Storage.BankFile, platform.Storage.Backups, file.Bank, now);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // The bank file is replaced in one step, so a failure leaves the old one.
            return new($"The import failed, so your bank wasn't changed: {ex.Message}");
        }
        pending.Reload();
        return new($"Imported {file.FileName}: the bank now holds {Describe(pending.Bank)}. The old bank was kept as a snapshot.");
    }

    const string PendingRefusal = "Save or discard the pending changes first: an import replaces the whole bank.";

    /// <summary>A bank in a few words, e.g. "12 Pokémon (2 out in games), 10 boxes, 3 saves".</summary>
    public static string Describe(Bank bank)
    {
        var away = bank.Pokemon.Count(p => !p.IsInBank);
        return $"{Count(bank.Pokemon.Count, "Pokémon", "Pokémon")}{(away > 0 ? $" ({away} out in games)" : "")}, " +
               $"{Count(bank.Boxes.Boxes.Count, "box", "boxes")}, {Count(bank.Saves.Count, "save", "saves")}";
    }

    static string Count(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";
}
