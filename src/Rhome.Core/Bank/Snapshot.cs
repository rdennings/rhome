using PKHeX.Core;

namespace Rhome.Core;

/// <summary>
/// A Pokémon's raw data in one format, exactly as a game stored it (PLAN.md §5). Kept so that sending it
/// back to a game in that format restores everything the format holds, even fields no other format has.
/// </summary>
/// <param name="Format">The PKHeX format name: "PK3", "PK4" or "PK5" for the MVP's games.</param>
/// <param name="Data">The decrypted box data (no party stats; those are recalculated). Base64 in the JSON.</param>
/// <param name="CapturedAt">When rhome read it.</param>
/// <param name="FromSave">The save it was read from, or null when it didn't come from a save.</param>
public sealed record Snapshot(string Format, byte[] Data, DateTimeOffset CapturedAt, Guid? FromSave)
{
    /// <summary>The formats a snapshot can be turned back into a Pokémon from today.</summary>
    public static IReadOnlyList<string> KnownFormats { get; } = ["PK3", "PK4", "PK5"];

    static readonly Dictionary<string, int> StoredSizes = new()
    {
        ["PK3"] = new PK3().SIZE_STORED,
        ["PK4"] = new PK4().SIZE_STORED,
        ["PK5"] = new PK5().SIZE_STORED,
    };

    public static Snapshot Of(PKM pk, Guid? fromSave, DateTimeOffset capturedAt)
    {
        var data = new byte[pk.SIZE_STORED];
        pk.WriteDecryptedDataStored(data);
        return new(pk.GetType().Name, data, capturedAt, fromSave);
    }

    /// <summary>The Pokémon this snapshot holds, ready to write into a save of its own format.</summary>
    /// <remarks>
    /// The data is box data, so the party-only bytes start at PKHeX's defaults; the party stats are recalculated
    /// before a withdraw writes it. Gen 3's held-mail ID is set here: 0 would mean the save's first letter (#134).
    /// </remarks>
    public PKM ToPkm()
    {
        switch (Format)
        {
            case "PK3":
                var pk3 = new PK3((byte[])Data.Clone());
                Gen3Mail.ClearUnlessHoldingMail(pk3);
                return pk3;
            case "PK4":
                return new PK4((byte[])Data.Clone());
            case "PK5":
                return new PK5((byte[])Data.Clone());
            default:
                throw new NotSupportedException($"rhome can't read {Format} snapshots yet.");
        }
    }

    /// <summary>
    /// Why this snapshot can't be trusted, or null when it can: a format rhome doesn't know, the wrong length, or data
    /// that fails the Pokémon's own checksum (issue #55). rhome only keeps snapshots whose checksum is valid, so a bad
    /// one was damaged after it was written; withdrawing it would bake the damage into a game.
    /// </summary>
    public string? Problem()
    {
        if (!StoredSizes.TryGetValue(Format, out var size))
            return $"is in a format rhome doesn't know ({Format})";
        if (Data.Length != size)
            return $"is {Data.Length} bytes, not the {size} a {Format} holds";
        return ToPkm().ChecksumValid ? null : "fails its checksum";
    }

    // Records compare arrays by reference; compare the bytes instead.
    public bool Equals(Snapshot? other) =>
        other is not null
        && Format == other.Format
        && Data.AsSpan().SequenceEqual(other.Data)
        && CapturedAt == other.CapturedAt
        && FromSave == other.FromSave;

    public override int GetHashCode() => HashCode.Combine(Format, Data.Length, CapturedAt, FromSave);
}
