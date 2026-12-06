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
        if (bytes.IsEmpty)
            return (null, "is empty: there's no save in it.");

        var detected = SaveDetector.Detect(bytes);
        if (detected is null)
            return (null, SaveUtil.IsSizeValid(bytes.Length)
                ? "isn't a save rhome recognizes: it may be damaged, cut short, or have something added to the end."
                : $"is {Bytes(bytes.Length)}, which isn't the size of a Pokémon save: it may be cut short, or have something added to the end.");

        // Tested through SaveDetector.IsSupported (SaveDetectorTests) rather than from bytes: PKHeX's blank saves of
        // other generations (Gen 1/2, 6–9) aren't recognized from their own written bytes, and there are no fixtures
        // for those games yet (#61). A real one detects, then lands here (issue #146).
        if (!detected.IsSupported)
            return (null, $"is a Gen {detected.Generation} save; rhome only works with the GBA and DS games so far.");

        return Damage(detected, bytes) is { } damage ? (null, damage) : (detected, null);
    }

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
        if (!detected.Save.Write().Span.SequenceEqual(bytes))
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

    static string Bytes(int count) => count.ToString("N0", CultureInfo.InvariantCulture) + " bytes";
}
