using System.Text;
using System.Text.Json.Nodes;
using PKHeX.Core;
using Rhome.Core;

namespace Rhome.Core.Tests;

/// <summary>
/// Fuzz and robustness tests (PLAN.md §6 item 6, risk R2; issue #55): truncated, padded, bit-flipped and wrongly
/// checksummed saves and bank files are refused with a reason, and nothing is written. Every damaged input is made in
/// memory from the fixtures; none is stored.
/// </summary>
public class RobustnessTests
{
    static readonly DateTimeOffset Monday = TestBank.Monday;

    public static TheoryData<string> AllFixtures() => ChangesetTests.AllFixtures();

    /// <summary>A seed that's the same on every run (string hash codes aren't), so a failure can be repeated.</summary>
    static int Seed(string text) => text.Aggregate(17, (hash, c) => hash * 31 + c);

    /// <summary>
    /// Asserts that rhome refuses to write <paramref name="bytes"/> as <paramref name="fixture"/>'s save, and touches
    /// nothing: no save write, no backup, the bank file as it was.
    /// </summary>
    static string AssertRefusedAndUntouched(string fixture, byte[] bytes)
    {
        var world = new World(fixture);
        world.Save(fixture).Bytes = bytes.ToArray();
        var changeset = world.Changeset(fixture); // opened as it is now, so only the damage can stop it
        changeset.Add(new RenameBoxChange(1, "Touched"));
        changeset.Add(new ImportChange(world.Id(fixture), new SaveSlot(null, 1), How: ImportAs.New));
        var before = world.Files();

        var result = world.Runner.Apply(changeset, Monday);

        Assert.False(result.Succeeded);
        Assert.False(result.Written);
        Assert.Null(result.Failed); // refused for the save as a whole, before any change ran
        Assert.StartsWith(fixture + " ", result.Refusal, StringComparison.Ordinal);
        Assert.EndsWith("Nothing was written.", result.Refusal, StringComparison.Ordinal);
        Assert.Equal(0, world.Save(fixture).Writes);
        Assert.Empty(world.Backups.Saves);
        Assert.Empty(world.Backups.Banks);
        before.AssertSameAs(world);
        Assert.Equal(bytes, world.Save(fixture).Bytes);
        return result.Refusal!;
    }

    static string Refusal(byte[] bytes)
    {
        var (save, problem) = SaveIntegrity.Check(bytes);
        Assert.Null(save);
        Assert.False(string.IsNullOrWhiteSpace(problem));
        return problem!;
    }

    // --- Saves ---

    [Theory]
    [MemberData(nameof(AllFixtures))]
    public void Every_fixture_is_a_save_rhome_may_write_to(string fixture)
    {
        var bytes = Fixtures.Bytes(fixture);

        var (save, problem) = SaveIntegrity.Check(bytes);

        Assert.Null(problem);
        Assert.NotNull(save);
        Assert.Equal(SaveIntegrity.ExpectedSize(save.Save), bytes.Length);
    }

    [Theory]
    [MemberData(nameof(AllFixtures))]
    public void Truncated_saves_are_refused_and_never_written(string fixture)
    {
        var original = Fixtures.Bytes(fixture);
        int[] lengths = [0, 1, 0x10, 0x1000, original.Length / 2, original.Length - 0x1000, original.Length - 0x10, original.Length - 1];

        foreach (var length in lengths)
        {
            var refusal = AssertRefusedAndUntouched(fixture, original[..length]);
            Assert.Matches(length == 0 ? "is empty" : "cut short", refusal);
        }
    }

    [Theory]
    [MemberData(nameof(AllFixtures))]
    public void Padded_saves_are_refused_and_never_written(string fixture)
    {
        var original = Fixtures.Bytes(fixture);
        var random = new Random(Seed(fixture));

        foreach (var extra in new[] { 1, 0x10, 0x30, 122, 0x1000, original.Length })
        foreach (var fill in new Func<int, byte>[] { _ => 0, _ => 0xFF, _ => (byte)random.Next(256) })
        {
            var padded = original.Concat(Enumerable.Range(0, extra).Select(fill)).ToArray();
            var refusal = AssertRefusedAndUntouched(fixture, padded);
            Assert.Contains("have something added to the end", refusal, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_GBA_save_with_a_few_bytes_added_reads_but_is_still_refused()
    {
        // PKHeX accepts a GBA save with up to a few dozen bytes after it and writes them back unchanged; what they are
        // isn't known, so rhome refuses the file rather than guess (the size check, not the checksums, catches it).
        var padded = Fixtures.Bytes("emerald").Concat(new byte[0x10]).ToArray();
        Assert.NotNull(SaveDetector.Detect(padded));

        Assert.Contains("but a GBA Pokémon save is 131,072 bytes", Refusal(padded), StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(AllFixtures))]
    public void Wrong_checksums_are_refused_and_never_written(string fixture)
    {
        // Make a valid edit with PKHeX (money in the main block, a box name in the storage block), then apply just one
        // of the bytes it changed: either data whose checksum wasn't updated, or a checksum that no longer matches.
        var original = Fixtures.Bytes(fixture);
        var save = Fixtures.Load(fixture);
        save.Money += 1;
        Assert.IsAssignableFrom<IBoxDetailName>(save).SetBoxName(0, "ZZ");
        var edited = save.Write().ToArray();
        var changed = Enumerable.Range(0, original.Length).Where(i => original[i] != edited[i]).ToList();
        Assert.True(changed.Count >= 4, $"the edit changed only {changed.Count} bytes");

        foreach (var offset in changed)
        {
            var bytes = original.ToArray();
            bytes[offset] = edited[offset];
            Assert.Matches("fails its own checksums|isn't a save rhome recognizes", Refusal(bytes));
        }

        var one = original.ToArray();
        one[changed[0]] = edited[changed[0]];
        AssertRefusedAndUntouched(fixture, one);
    }

    [Theory]
    [MemberData(nameof(AllFixtures))]
    public void Bit_flips_are_refused_or_left_exactly_where_they_are(string fixture)
    {
        // A flipped bit inside the data the game checks fails a checksum and is refused. So is one PKHeX would cover
        // with a new checksum on a write: in Diamond to SoulSilver, PKHeX doesn't check the older copy of each block
        // but does recompute its checksum when writing, so the no-op write no longer gives the same bytes. One that
        // still passes is in bytes nothing covers (gaps between blocks, the GBA and Gen 5 games' older copy): then
        // writing the save must leave the flip exactly as it was and change nothing else differently, so rhome
        // never hides damage under a new checksum.
        var original = Fixtures.Bytes(fixture);
        var random = new Random(Seed(fixture));
        var editedOriginal = Edit(original);
        var (refused, accepted) = (0, 0);

        for (var round = 0; round < 200; round++)
        {
            var offset = random.Next(original.Length);
            var bytes = original.ToArray();
            bytes[offset] ^= (byte)(1 << random.Next(8));

            var (save, problem) = SaveIntegrity.Check(bytes);
            if (save is null)
            {
                Assert.Matches("fails its own checksums|isn't a save rhome recognizes|doesn't come back byte for byte", problem);
                if (refused++ < 3)
                    AssertRefusedAndUntouched(fixture, bytes);
                continue;
            }

            accepted++;
            var edited = Edit(bytes);
            var differences = Enumerable.Range(0, original.Length).Where(i => edited[i] != editedOriginal[i]).ToList();
            Assert.True(differences.SequenceEqual([offset]),
                $"a flip at 0x{offset:X} that passes every check changed the written save at {string.Join(", ", differences.Select(i => $"0x{i:X}"))}");
        }

        Assert.True(refused > 0, "no flip was refused");
        Assert.True(refused + accepted == 200);
    }

    /// <summary>The save after a small real change (a box name), as rhome would write it.</summary>
    static byte[] Edit(byte[] bytes)
    {
        var save = SaveDetector.Detect(bytes)!.Save;
        ((IBoxDetailName)save).SetBoxName(0, "ZZ");
        return save.Write().ToArray();
    }

    // --- A save changing on disk between reading it and Save ---

    [Fact]
    public void A_save_the_game_writes_while_backups_are_made_stops_the_save()
    {
        var world = new World("platinum-us");
        var changeset = world.Changeset("platinum-us");
        changeset.Add(new ImportChange(world.Id("platinum-us"), new SaveSlot(1, 3)));
        var bank = world.BankFile.Bytes!.ToArray();
        var played = Edit(world.Save("platinum-us").Bytes);
        world.Backups.AfterKeepSave = () => world.Save("platinum-us").Bytes = played; // the emulator saves right then

        var e = Assert.Throws<ChangesetWriteException>(() => world.Runner.Apply(changeset, Monday));

        Assert.Contains("platinum-us changed on disk just before rhome wrote to it", e.Message, StringComparison.Ordinal);
        Assert.Contains("Nothing was changed", e.Message, StringComparison.Ordinal);
        Assert.Equal(played, world.Save("platinum-us").Bytes); // the game's save is kept, not overwritten
        Assert.Equal(0, world.Save("platinum-us").Writes);
        Assert.Equal(bank, world.BankFile.Bytes);
    }

    [Fact]
    public void A_save_the_game_writes_while_another_is_written_stops_the_save_and_puts_the_first_back()
    {
        var world = new World("platinum-us", "emerald");
        var import = world.Changeset("platinum-us");
        import.Add(new ImportChange(world.Id("platinum-us"), new SaveSlot(1, 3)));
        Assert.True(world.Runner.Apply(import, Monday).Written);
        var gastly = Assert.Single(world.Bank.Pokemon);

        var changeset = world.Changeset("platinum-us", "emerald");
        changeset.Add(new ImportChange(world.Id("platinum-us"), new SaveSlot(1, 1)));
        changeset.Add(new WithdrawChange(gastly.Id, world.Id("emerald")));
        var before = world.Files();
        var played = Edit(world.Save("emerald").Bytes);
        world.Save("platinum-us").AfterWrite = () => world.Save("emerald").Bytes = played;

        var e = Assert.Throws<ChangesetWriteException>(() => world.Runner.Apply(changeset, Monday.AddHours(1)));

        Assert.Contains("emerald changed on disk just before rhome wrote to it", e.Message, StringComparison.Ordinal);
        Assert.Contains("the saves written so far were put back", e.Message, StringComparison.Ordinal);
        Assert.Equal(before.Saves["platinum-us"], world.Save("platinum-us").Bytes);
        Assert.Equal(played, world.Save("emerald").Bytes);
        Assert.Equal(0, world.Save("emerald").Writes);
        Assert.Equal(before.Bank, world.BankFile.Bytes);
        Assert.True(world.Bank.Pokemon.Single().CheckedOut is null);
    }

    // --- The bank file ---

    /// <summary>A bank holding every Pokémon of three fixtures, one per generation, as JSON.</summary>
    static byte[] SampleBankJson()
    {
        var bank = new TestBank("emerald", "platinum-us", "white");
        var slot = 1;
        foreach (var name in new[] { "emerald", "platinum-us", "white" })
        {
            var save = bank.Save(name);
            foreach (var pk in SaveContents.Party(save).Concat(SaveContents.Boxes(save)).Select(s => s.Pokemon))
                bank.Add(pk, name, slot++);
        }
        return BankJson.ToBytes(bank.Bank);
    }

    static Bank ReadBank(byte[] bytes) => BankJson.Read(new MemoryStream(bytes));

    [Fact]
    public void A_truncated_bank_file_is_always_refused()
    {
        var json = SampleBankJson();
        Assert.Equal(23, ReadBank(json).Pokemon.Count);

        for (var length = 0; length < json.Length; length += length < 64 || length > json.Length - 64 ? 1 : 97)
            Assert.Throws<BankFormatException>(() => ReadBank(json[..length]));
    }

    [Theory]
    [InlineData(new byte[] { 0 })]
    [InlineData(new byte[] { 0, 0, 0, 0, 0, 0, 0, 0 })]
    [InlineData(new byte[] { 0xFF, 0xFE })]
    [InlineData(new byte[] { (byte)'}' })]
    [InlineData(new byte[] { (byte)'x', (byte)'y', (byte)'z' })]
    public void A_padded_bank_file_is_refused(byte[] extra)
    {
        var json = SampleBankJson();

        Assert.Throws<BankFormatException>(() => ReadBank([.. json, .. extra]));
        Assert.Throws<BankFormatException>(() => ReadBank([.. json, .. json])); // written twice
    }

    [Fact]
    public void Whitespace_after_the_bank_is_not_damage()
    {
        var json = SampleBankJson();

        Assert.Equal(json, BankJson.ToBytes(ReadBank([.. json, .. "\n\n  "u8])));
    }

    [Fact]
    public void Damage_inside_a_Pokemons_data_fails_its_checksum_and_the_bank_is_refused()
    {
        // The JSON itself still reads; only the Pokémon's own checksum can tell (issue #55).
        var json = JsonNode.Parse(SampleBankJson())!.AsObject();
        foreach (var (pokemon, format, checkedFrom) in new[] { (0, "PK3", 32), (2, "PK4", 8), (13, "PK5", 8) })
        {
            var snapshot = json["pokemon"]![pokemon]!["snapshots"]![0]!;
            Assert.Equal(format, snapshot["format"]!.GetValue<string>());
            var data = Convert.FromBase64String(snapshot["data"]!.GetValue<string>());

            for (var offset = checkedFrom; offset < data.Length; offset++)
            {
                var damaged = data.ToArray();
                damaged[offset] ^= (byte)(1 << (offset % 8));
                var copy = json.DeepClone().AsObject();
                copy["pokemon"]![pokemon]!["snapshots"]![0]!["data"] = Convert.ToBase64String(damaged);

                var e = Assert.Throws<BankFormatException>(() => ReadBank(Encoding.UTF8.GetBytes(copy.ToJsonString())));
                Assert.Contains($"{format} snapshot fails its checksum", e.Message, StringComparison.Ordinal);
            }
        }
    }

    [Theory]
    [InlineData("PK6", "in a format rhome doesn't know")]
    [InlineData("PK3", "is 79 bytes")]
    public void A_snapshot_rhome_cant_read_is_refused(string format, string problem)
    {
        var json = JsonNode.Parse(SampleBankJson())!.AsObject();
        var snapshot = json["pokemon"]![0]!["snapshots"]![0]!;
        snapshot["format"] = format;
        snapshot["data"] = Convert.ToBase64String(Convert.FromBase64String(snapshot["data"]!.GetValue<string>())[..^1]);

        var e = Assert.Throws<BankFormatException>(() => ReadBank(Encoding.UTF8.GetBytes(json.ToJsonString())));
        Assert.Contains(problem, e.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\"boxes\": [", "\"coxes\": [")] // the list inside the box group
    [InlineData("\"snapshots\"", "\"snapshotr\"")]
    [InlineData("\"rhome-bank\"", "\"rhome\xFF-bank\"")] // not UTF-8
    [InlineData("\"Box 1\"", "\"Box\xC3 1\"")]
    public void Damage_found_by_fuzzing_is_refused_as_a_damaged_bank(string from, string to)
    {
        // These once escaped as other errors (a null list, text that isn't UTF-8), which the app doesn't expect.
        var json = Encoding.Latin1.GetString(SampleBankJson());
        var index = json.IndexOf(from, StringComparison.Ordinal);
        Assert.True(index >= 0, from);
        var damaged = Encoding.Latin1.GetBytes(json[..index] + to + json[(index + from.Length)..]);

        Assert.Throws<BankFormatException>(() => ReadBank(damaged));
    }

    [Fact]
    public void Bit_flips_in_the_bank_file_are_refused_cleanly_or_change_only_plain_values()
    {
        // A flip either breaks the file (refused with BankFormatException, never another error), or lands in a plain
        // value the file can't check (a nickname, a number, a date): then the file still holds a valid bank. Flips in
        // a Pokémon's data are caught by its checksum (test above). A whole-file checksum is an open question.
        var json = SampleBankJson();
        var random = new Random(Seed("bank"));
        var refused = 0;

        for (var round = 0; round < 1000; round++)
        {
            var bytes = json.ToArray();
            bytes[random.Next(bytes.Length)] ^= (byte)(1 << random.Next(8));
            try
            {
                var bank = ReadBank(bytes);
                Assert.Empty(bank.Problems());
            }
            catch (BankFormatException)
            {
                refused++;
            }
        }

        Assert.True(refused > 500, $"only {refused} of 1000 flips were refused");
    }
}
