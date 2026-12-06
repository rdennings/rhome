namespace Rhome.Core;

/// <summary>
/// Whether some bytes are a bank this rhome can take in full (PLAN.md §2 "Safety"): an export picked for import
/// (issue #53), or a bank snapshot before it's put back. Check before anything is replaced: a file that fails here is
/// refused and nothing changes.
/// </summary>
public static class BankValidation
{
    /// <summary>
    /// Reads <paramref name="data"/> as a bank (<see cref="BankJson.Read"/>: the header, the format version, the bank's
    /// own rules), then checks that every snapshot turns back into a Pokémon of its format.
    /// </summary>
    /// <returns>The bank, or why it can't be used. Never throws for bad data.</returns>
    public static BankValidationResult Validate(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty)
            return BankValidationResult.Refused("The file is empty.");

        Bank bank;
        try
        {
            using var stream = new MemoryStream(data.ToArray(), writable: false);
            bank = BankJson.Read(stream);
        }
        catch (BankFormatException e)
        {
            return BankValidationResult.Refused(e.Message);
        }
        catch (Exception e) when (e is FormatException or InvalidOperationException or ArgumentException or OverflowException)
        {
            // The reader should turn bad data into a BankFormatException, but a refusal must never depend on it.
            return BankValidationResult.Refused($"The bank file is damaged: {e.Message}");
        }

        foreach (var pokemon in bank.Pokemon)
        foreach (var snapshot in pokemon.Snapshots)
            if (SnapshotProblem(snapshot) is { } problem)
                return BankValidationResult.Refused($"The bank file is damaged: Pokémon {pokemon.Id} has a {problem}.");

        return new BankValidationResult(bank, null);
    }

    /// <summary>What's wrong with a snapshot, or null when it reads back as a Pokémon of its format.</summary>
    static string? SnapshotProblem(Snapshot snapshot)
    {
        if (!Snapshot.KnownFormats.Contains(snapshot.Format))
            return $"{snapshot.Format} snapshot, which this rhome can't read";
        try
        {
            var pk = snapshot.ToPkm();
            return snapshot.Data.Length == pk.SIZE_STORED
                ? null
                : $"{snapshot.Format} snapshot of {snapshot.Data.Length} bytes instead of {pk.SIZE_STORED}";
        }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or InvalidOperationException)
        {
            return $"{snapshot.Format} snapshot that can't be read ({e.Message})";
        }
    }
}

/// <summary>What <see cref="BankValidation.Validate"/> found.</summary>
/// <param name="Bank">The bank the data holds, when it can be used.</param>
/// <param name="Problem">Why it can't be used, for showing to the user; null when it can.</param>
public sealed record BankValidationResult(Bank? Bank, string? Problem)
{
    public bool IsValid => Problem is null;

    internal static BankValidationResult Refused(string problem) => new(null, problem);
}
