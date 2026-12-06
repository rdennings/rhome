using Rhome.Core;
using Rhome.FileSystem;

namespace Rhome.FileSystem.Tests;

/// <summary>Restoring a damaged bank file from its newest backup that reads (issue #55), on real files.</summary>
public sealed class BankRestoreTests : IDisposable
{
    static readonly DateTimeOffset Monday = new(2026, 11, 9, 18, 30, 0, TimeSpan.FromHours(-5));

    readonly string root = Directory.CreateTempSubdirectory("rhome-test-").FullName;
    readonly AppStorage storage;

    public BankRestoreTests() => storage = new AppStorage(root);

    public void Dispose() => Directory.Delete(root, recursive: true);

    static byte[] BankNamed(string firstBox)
    {
        var bank = new Bank();
        bank.Boxes.Boxes[0].Name = firstBox;
        return BankJson.ToBytes(bank);
    }

    static string FirstBox(Bank bank) => bank.Boxes.Boxes[0].Name;

    [Fact]
    public void The_newest_backup_that_reads_is_offered_skipping_damaged_ones()
    {
        storage.Backups.KeepBank(BankNamed("Oldest"), Monday);
        storage.Backups.KeepBank(BankNamed("Good"), Monday.AddMinutes(1));
        storage.Backups.KeepBank(BankNamed("Damaged")[..^10], Monday.AddMinutes(2));

        var backup = BankRestore.NewestReadable(storage.Backups);

        Assert.NotNull(backup);
        Assert.Equal(storage.Backups.BankBackups()[1], backup.Path);
        Assert.Equal(Monday.AddMinutes(1), backup.Taken);
        Assert.Equal(1, backup.Skipped);
    }

    [Fact]
    public void Nothing_is_offered_when_no_backup_reads()
    {
        Assert.Null(BankRestore.NewestReadable(storage.Backups));

        storage.Backups.KeepBank("{ not a bank"u8, Monday);

        Assert.Null(BankRestore.NewestReadable(storage.Backups));
    }

    [Fact]
    public void Restoring_keeps_the_damaged_file_and_puts_the_backup_in_its_place()
    {
        storage.Backups.KeepBank(BankNamed("Backup"), Monday);
        var damaged = BankNamed("Lost")[..^1];
        storage.BankFile.Replace(damaged);
        Assert.Throws<BankFormatException>(() => storage.Bank.Load());

        var restored = BankRestore.Restore(storage, BankRestore.NewestReadable(storage.Backups)!, Monday.AddDays(1));

        Assert.Equal("Backup", FirstBox(restored));
        Assert.Equal("Backup", FirstBox(storage.Bank.Load()));
        var kept = Assert.Single(Directory.GetFiles(BankRestore.DamagedFolder(storage)));
        Assert.Equal(damaged, File.ReadAllBytes(kept));
        Assert.Single(storage.Backups.BankBackups()); // the damaged file doesn't push a good backup out
    }

    [Fact]
    public void A_backup_that_no_longer_reads_changes_nothing()
    {
        storage.Backups.KeepBank(BankNamed("Backup"), Monday);
        var backup = BankRestore.NewestReadable(storage.Backups)!;
        File.WriteAllText(backup.Path, "{ damaged since");
        var damaged = "{ also damaged"u8.ToArray();
        storage.BankFile.Replace(damaged);

        Assert.Throws<BankFormatException>(() => BankRestore.Restore(storage, backup, Monday.AddDays(1)));

        Assert.Equal(damaged, File.ReadAllBytes(storage.BankFile.Path));
        Assert.False(Directory.Exists(BankRestore.DamagedFolder(storage)));
    }
}
