using PKHeX.Core;

namespace Rhome.Core.Tests;

/// <summary>The test saves in fixtures/, loaded by name ("emerald", "platinum-us" …).</summary>
static class Fixtures
{
    public static string Path(string name) => System.IO.Path.Combine(AppContext.BaseDirectory, "fixtures", name + ".sav");

    public static byte[] Bytes(string name) => File.ReadAllBytes(Path(name));

    public static SaveFile Load(string name) => SaveDetector.Detect(Bytes(name))!.Save;

    public static PKM Party(string name, int slot) => SaveContents.Party(Load(name))[slot - 1].Pokemon;

    public static PKM Box(string name, int box, int slot) =>
        SaveContents.Boxes(Load(name)).Single(s => s.Where == new SaveSlot(box, slot)).Pokemon;

    /// <summary>
    /// The fixture with its money changed and its checksum not: still a save PKHeX recognizes, so a scan lists it, but
    /// one that fails its checksums. Made in memory, never stored.
    /// </summary>
    public static byte[] FailingChecksums(string name)
    {
        var original = Bytes(name);
        var save = Load(name);
        save.Money += 1;
        var edited = save.Write().ToArray();
        foreach (var offset in Enumerable.Range(0, original.Length).Where(i => original[i] != edited[i]))
        {
            var bytes = original.ToArray();
            bytes[offset] = edited[offset];
            if (SaveIntegrity.Check(bytes).Problem?.StartsWith("fails its own checksums", StringComparison.Ordinal) == true)
                return bytes;
        }
        throw new InvalidOperationException($"no single changed byte of {name} fails its checksums and still reads as a save");
    }
}
