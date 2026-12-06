using System.Text;
using System.Text.Json.Nodes;
using Rhome.Core;

namespace Rhome.Core.Tests;

/// <summary>Bank export and import (issue #53): the file is the bank's own JSON, checked before anything is replaced.</summary>
public class BankExchangeTests
{
    static readonly DateTimeOffset Now = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// A bank with a Pokémon from each generation, one of them sent on into a newer game (so it has two snapshots and
    /// is checked out), and a renamed and an added box.
    /// </summary>
    static Bank SampleBank()
    {
        var setup = new TestBank("emerald", "platinum-us", "white");
        var slot = 1;
        foreach (var fixture in new[] { "emerald", "platinum-us", "white" })
            setup.Add(Fixtures.Party(fixture, 1), fixture, slot++);
        var fromEmerald = setup.Bank.Pokemon[0];
        Assert.Null(setup.Withdraw(fromEmerald, "platinum-us").Refusal);
        setup.Bank.Boxes.Box(2)!.Name = "Keepers";
        Assert.Equal(2, fromEmerald.Snapshots.Count);
        Assert.False(fromEmerald.IsInBank);
        return setup.Bank;
    }

    static void AssertSameBank(Bank expected, Bank actual)
    {
        Assert.Equal(BankJson.ToBytes(expected), BankJson.ToBytes(actual));
        Assert.Equal(expected.Boxes.Boxes.Select(b => (b.Id, b.Name)), actual.Boxes.Boxes.Select(b => (b.Id, b.Name)));
        Assert.Equal(expected.Saves, actual.Saves);
        Assert.Equal(expected.Pokemon.Count, actual.Pokemon.Count);
        for (var i = 0; i < expected.Pokemon.Count; i++)
        {
            var (before, after) = (expected.Pokemon[i], actual.Pokemon[i]);
            Assert.Equal(before.Id, after.Id);
            Assert.Equal(before.Slot, after.Slot);
            Assert.Equal(before.CheckedOut, after.CheckedOut);
            Assert.Equal(before.Fingerprint, after.Fingerprint);
            Assert.Equal(before.Summary, after.Summary);
            Assert.Equal(before.Snapshots, after.Snapshots);
        }
    }

    static byte[] Utf8(string json) => Encoding.UTF8.GetBytes(json);

    [Fact]
    public void Export_then_import_gives_an_identical_bank()
    {
        var bank = SampleBank();
        var file = new MemoryFile();
        var backups = new MemoryBackups();

        var export = BankExchange.Export(bank);
        var checkedFile = BankValidation.Validate(export);
        Assert.True(checkedFile.IsValid, checkedFile.Problem);
        BankExchange.Replace(file, backups, checkedFile.Bank!, Now);

        AssertSameBank(bank, new JsonBankStore(file).Load());
        Assert.Equal(export, file.Bytes);
    }

    [Fact]
    public void The_export_is_the_banks_own_storage_format()
    {
        var bank = SampleBank();
        var file = new MemoryFile();
        new JsonBankStore(file).Save(bank);

        Assert.Equal(file.Bytes, BankExchange.Export(bank));
    }

    [Fact]
    public void Import_keeps_the_stored_bank_as_a_snapshot_first()
    {
        var file = new MemoryFile();
        new JsonBankStore(file).Save(new Bank());
        var before = file.Bytes!.ToArray();
        var backups = new MemoryBackups();

        BankExchange.Replace(file, backups, SampleBank(), Now);

        Assert.Equal(before, Assert.Single(backups.Banks));
        Assert.Equal(3, new JsonBankStore(file).Load().Pokemon.Count);
    }

    [Fact]
    public void A_stored_bank_that_cant_be_read_is_still_kept_byte_for_byte()
    {
        var damaged = Utf8("{\"format\":\"rhome-bank\",\"version\":1,\"boxes\":");
        var file = new MemoryFile { Bytes = damaged };
        var backups = new MemoryBackups();

        BankExchange.Replace(file, backups, SampleBank(), Now);

        Assert.Equal(damaged, Assert.Single(backups.Banks));
        Assert.Equal(3, new JsonBankStore(file).Load().Pokemon.Count);
    }

    [Fact]
    public void With_no_stored_bank_there_is_nothing_to_keep()
    {
        var file = new MemoryFile();
        var backups = new MemoryBackups();

        BankExchange.Replace(file, backups, SampleBank(), Now);

        Assert.Empty(backups.Banks);
        Assert.True(file.Exists);
    }

    [Fact]
    public void A_bank_that_breaks_its_rules_is_refused_before_anything_is_touched()
    {
        var file = new MemoryFile();
        new JsonBankStore(file).Save(new Bank());
        var before = file.Bytes!.ToArray();
        var backups = new MemoryBackups();
        var broken = SampleBank();
        broken.Pokemon.Add(broken.Pokemon[0]);

        Assert.Throws<InvalidOperationException>(() => BankExchange.Replace(file, backups, broken, Now));

        Assert.Equal(before, file.Bytes);
        Assert.Empty(backups.Banks);
    }

    [Fact]
    public void A_failed_write_leaves_the_stored_bank_as_it_was()
    {
        var file = new MemoryFile();
        new JsonBankStore(file).Save(new Bank());
        var before = file.Bytes!.ToArray();
        file.FailWrites = true;

        Assert.Throws<IOException>(() => BankExchange.Replace(file, new MemoryBackups(), SampleBank(), Now));

        Assert.Equal(before, file.Bytes);
    }

    [Theory]
    [InlineData("", "empty")]
    [InlineData("not json at all", "isn't valid JSON")]
    [InlineData("[1, 2, 3]", "isn't a bank file")]
    [InlineData("{\"format\":\"something-else\",\"version\":1}", "isn't a bank file")]
    [InlineData("{\"format\":\"rhome-bank\"}", "no valid format version")]
    [InlineData("{\"format\":\"rhome-bank\",\"version\":99}", "newer rhome")]
    [InlineData("{\"format\":\"rhome-bank\",\"version\":1}", "damaged")]
    public void A_file_that_isnt_a_bank_is_refused(string contents, string reason)
    {
        var result = BankValidation.Validate(Utf8(contents));

        Assert.False(result.IsValid);
        Assert.Null(result.Bank);
        Assert.Contains(reason, result.Problem);
    }

    [Fact]
    public void A_cut_short_export_is_refused()
    {
        var export = BankExchange.Export(SampleBank());

        foreach (var length in new[] { 1, export.Length / 3, export.Length / 2, export.Length - 2 })
            Assert.False(BankValidation.Validate(export.AsSpan(0, length)).IsValid, $"cut to {length} bytes");
    }

    [Fact]
    public void A_bank_that_breaks_its_rules_is_refused()
    {
        var json = JsonNode.Parse(BankExchange.Export(SampleBank()))!.AsObject();
        var pokemon = json["pokemon"]!.AsArray();
        pokemon.Add(pokemon[0]!.DeepClone());

        var result = BankValidation.Validate(Utf8(json.ToJsonString()));

        Assert.Contains("listed more than once", result.Problem);
    }

    /// <summary>A snapshot whose bytes were damaged: the bank's own rules can't see it, so validation looks.</summary>
    [Theory]
    [InlineData("AAAA", "PK3 snapshot")]
    [InlineData("not base64!", "damaged")]
    public void A_damaged_snapshot_is_refused(string data, string reason)
    {
        var json = JsonNode.Parse(BankExchange.Export(SampleBank()))!.AsObject();
        var emerald = json["pokemon"]!.AsArray().First(p => p!["snapshots"]!.AsArray().Any(s => (string?)s!["format"] == "PK3"))!;
        emerald["snapshots"]!.AsArray().First(s => (string?)s!["format"] == "PK3")!["data"] = data;

        var result = BankValidation.Validate(Utf8(json.ToJsonString()));

        Assert.Contains(reason, result.Problem);
    }

    [Fact]
    public void A_snapshot_in_a_format_this_rhome_cant_read_is_refused()
    {
        var json = JsonNode.Parse(BankExchange.Export(SampleBank()))!.AsObject();
        json["pokemon"]![0]!["snapshots"]![0]!["format"] = "PK9";

        Assert.Contains("PK9 snapshot", BankValidation.Validate(Utf8(json.ToJsonString())).Problem);
    }
}
