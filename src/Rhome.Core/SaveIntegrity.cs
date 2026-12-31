using System.Buffers.Binary;
using System.Globalization;
using PKHeX.Core;

namespace Rhome.Core;

/// <summary>
/// Whether a save's bytes are sound enough for rhome to write to (PLAN.md §6 item 6, risk R2; issue #55). A damaged,
/// cut-short or padded save is refused with a reason, never written: rewriting it would recompute its checksums over
/// whatever is damaged, and the game would then trust it.
/// </summary>
/// <remarks>
/// The checks, in order: the bytes are a save PKHeX recognizes, of a game rhome works with; the file is exactly that
/// game's own save size; every checksum the game keeps matches; and writing the save back unchanged gives the same bytes,
/// so a later write changes only what rhome meant to change.
/// <para>
/// The no-op write matters for damage the checksums PKHeX checks don't see. In Diamond to SoulSilver, PKHeX checks only
/// the newer copy of each block but recomputes the older copy's checksum when it writes, which would make a damaged
/// older copy look sound to the game; such a save doesn't come back byte for byte, so it's refused. What's left unseen
/// is a change in bytes nothing covers (gaps between blocks, the GBA and Gen 5 games' older copy): PKHeX passes those
/// through unchanged, so rhome never makes them worse.
/// </para>
/// <para>
/// One change on a no-op write is expected and allowed: HeartGold and SoulSilver keep a "boxes changed" mask so the game
/// saves only the boxes that changed, and PKHeX sets every box's bit on each write so the game's next save copies them
/// all (issue #161). The game clears the mask when it saves, so every save fresh from the game comes back with that
/// field and its block's checksum changed. That's accepted only when nothing else differs and the block's checksum
/// matched its data before the write, so damage the checksum would have shown is still refused.
/// </para>
/// </remarks>
public static class SaveIntegrity
{
    /// <summary>A GBA Pokémon game's save: 128 KB of flash, the same for Ruby to Emerald and FireRed/LeafGreen.</summary>
    public const int GbaSaveSize = 0x20000;

    /// <summary>A DS Pokémon game's save: 512 KB, the same for Diamond to SoulSilver and Black to White 2.</summary>
    public const int DsSaveSize = 0x80000;

    /// <summary>
    /// The save, when rhome can safely write to it; otherwise null and why not, as the end of a sentence that starts
    /// with the save's name, e.g. "fails its own checksums, …".
    /// </summary>
    public static (DetectedSave? Save, string? Problem) Check(ReadOnlySpan<byte> bytes)
    {
        var detected = SaveDetector.Detect(bytes);
        if (detected is null)
            return (null, Unrecognized(bytes.Length));

        // Tested through SaveDetector.IsSupported (SaveDetectorTests) rather than from bytes: PKHeX's blank saves of
        // other generations (Gen 1/2, 6–9) aren't recognized from their own written bytes, and there are no fixtures
        // for those games yet (#61). A real one detects, then lands here (issue #146).
        if (!detected.IsSupported)
            return (null, $"is a Gen {detected.Generation} save; rhome only works with the GBA and DS games so far.");

        return Damage(detected, bytes) is { } damage ? (null, damage) : (detected, null);
    }

    /// <summary>
    /// Why a file of this size that <see cref="SaveDetector"/> doesn't recognize isn't a save rhome can use, as the end
    /// of a sentence that starts with its name.
    /// </summary>
    public static string Unrecognized(long size) =>
        size == 0 ? "is empty: there's no save in it."
        : size <= int.MaxValue && SaveUtil.IsSizeValid((int)size)
            ? "isn't a save rhome recognizes: it may be damaged, cut short, or have something added to the end."
            : $"is {Bytes(size)}, which isn't the size of a Pokémon save: it may be cut short, or have something added to the end.";

    /// <summary>
    /// What's wrong with a save of a game rhome works with, already detected from <paramref name="bytes"/>, as the end of
    /// a sentence that starts with the save's name; null when it's sound. These are <see cref="Check"/>'s checks after
    /// detection, so a caller that has just detected the save doesn't parse it twice (My saves, issue #145).
    /// </summary>
    /// <remarks>
    /// The no-op write may recompute checksums in <paramref name="detected"/>'s own copy of the save, so it may no
    /// longer match <paramref name="bytes"/> afterwards: read what's needed from it first. The file itself is never touched.
    /// </remarks>
    public static string? Damage(DetectedSave detected, ReadOnlySpan<byte> bytes)
    {
        if (ExpectedSize(detected.Save) is { } size && bytes.Length != size)
            return $"is {Bytes(bytes.Length)}, but a {(size == GbaSaveSize ? "GBA" : "DS")} Pokémon save is {Bytes(size)}: " +
                   "it may be cut short, or have something added to the end. rhome only writes saves of exactly the game's own size.";

        if (!detected.Save.ChecksumsValid)
            return "fails its own checksums, so it may be damaged, and the game may not load it.";

        // A no-op write must give the same bytes back (PLAN.md §6 item 2), or a real one would change more than intended.
        var written = detected.Save.Write().Span;
        if (!written.SequenceEqual(bytes) && !OnlyHgssBoxesChanged(detected.Save, bytes, written))
            return "doesn't come back byte for byte when it's written unchanged, so rhome can't write to it without changing something it shouldn't.";

        return null;
    }

    /// <summary>The size of a Tier 1 game's save file, or null for a save rhome doesn't work with.</summary>
    public static int? ExpectedSize(SaveFile save) => save switch
    {
        SAV3 => GbaSaveSize,
        SAV4 or SAV5 => DsSaveSize,
        _ => null,
    };

    // HeartGold/SoulSilver's layout, from PKHeX's SAV4HGSS and SAV4: two copies (partitions) of the save, 0x40000 apart;
    // each has its storage block at +0xF700, 0x12310 bytes long with a 0x10-byte footer that ends in a CRC-16 of the
    // rest. The mask (FlagsBoxContentChanged, an Int32 with a bit for each of the 18 boxes) follows the boxes, at +0x12004.
    const int HgssPartition = 0x40000;
    const int HgssStorage = 0xF700;
    const int HgssStorageChecked = 0x12300;
    const int HgssStorageChecksum = 0x1230E;
    const int HgssBoxesChanged = 0x12004;
    const int HgssAllBoxesChanged = 0x3_FFFF;

    /// <summary>
    /// True when <paramref name="written"/> differs from <paramref name="bytes"/> only by PKHeX setting HGSS's "boxes
    /// changed" mask, and the checksum that goes with it, in one copy whose storage block was sound to begin with.
    /// </summary>
    static bool OnlyHgssBoxesChanged(SaveFile save, ReadOnlySpan<byte> bytes, ReadOnlySpan<byte> written)
    {
        if (save is not SAV4HGSS || written.Length != bytes.Length)
            return false;

        foreach (var partition in (ReadOnlySpan<int>)[0, HgssPartition])
        {
            var storage = partition + HgssStorage;
            var mask = storage + HgssBoxesChanged;
            var checksum = storage + HgssStorageChecksum;
            if (!SameExcept(bytes, written, (mask, 4), (checksum, 2)))
                continue;

            return BinaryPrimitives.ReadInt32LittleEndian(written[mask..]) == HgssAllBoxesChanged
                && ChecksumMatches(bytes, storage) && ChecksumMatches(written, storage);
        }

        return false;
    }

    static bool ChecksumMatches(ReadOnlySpan<byte> bytes, int storage) =>
        Checksums.CRC16_CCITT(bytes.Slice(storage, HgssStorageChecked))
        == BinaryPrimitives.ReadUInt16LittleEndian(bytes[(storage + HgssStorageChecksum)..]);

    /// <summary>Whether the two are the same everywhere outside the two ranges (start, length).</summary>
    static bool SameExcept(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b, (int Start, int Length) first, (int Start, int Length) second)
    {
        for (var i = 0; i < a.Length; i++)
        {
            var allowed = (i >= first.Start && i < first.Start + first.Length) || (i >= second.Start && i < second.Start + second.Length);
            if (!allowed && a[i] != b[i])
                return false;
        }
        return true;
    }

    static string Bytes(long count) => count.ToString("N0", CultureInfo.InvariantCulture) + " bytes";
}
