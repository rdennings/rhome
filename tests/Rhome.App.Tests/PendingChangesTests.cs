using Rhome.Core;
using Rhome.FileSystem;

namespace Rhome.App.Tests;

/// <summary>Pending bank changes (issue #44): staged and previewed one at a time, written only on Save.</summary>
public sealed class PendingChangesTests : IDisposable
{
    static readonly DateTimeOffset Now = new(2026, 11, 11, 18, 0, 0, TimeSpan.Zero);

    readonly string root = Directory.CreateTempSubdirectory("rhome-test-").FullName;
    readonly AppStorage storage;

    public PendingChangesTests() => storage = new AppStorage(root);

    public void Dispose() => Directory.Delete(root, recursive: true);

    static IEnumerable<string> Names(Bank bank) => bank.Boxes.Boxes.Select(b => b.Name);

    [Fact]
    public void Staged_changes_show_in_the_bank_but_arent_written_until_save()
    {
        var pending = new PendingChanges(storage);

        Assert.True(pending.Stage(new RenameBoxChange(1, "Starters"), Now).Succeeded);
        Assert.True(pending.Stage(new MoveBoxChange(1, 3), Now).Succeeded);

        Assert.Equal(["Box 2", "Box 3", "Starters"], Names(pending.Bank).Take(3));
        Assert.Equal(["Rename box Box 1 to Starters", "Move box Starters to place 3"], pending.Outcomes.Select(o => o.Description));
        Assert.False(storage.BankFile.Exists);

        var result = pending.Save(Now);

        Assert.True(result.Written, result.Refusal);
        Assert.True(pending.IsEmpty);
        Assert.Equal(["Box 2", "Box 3", "Starters"], Names(storage.Bank.Load()).Take(3));
    }

    [Fact]
    public void A_change_that_cant_be_done_is_refused_and_not_kept()
    {
        var pending = new PendingChanges(storage);

        Assert.Equal("A box needs a name.", pending.Stage(new RenameBoxChange(1, " "), Now).Refusal);

        Assert.True(pending.IsEmpty);
        Assert.Equal("Box 1", pending.Bank.Boxes.Boxes[0].Name);
    }

    [Fact]
    public void Undo_takes_back_any_one_change_and_discard_all_of_them()
    {
        var pending = new PendingChanges(storage);
        pending.Stage(new AddBoxChange(pending.Bank.Boxes.NextId, "Eleven"), Now);
        pending.Stage(new AddBoxChange(pending.Bank.Boxes.NextId, "Twelve"), Now);
        pending.Stage(new RenameBoxChange(1, "First"), Now);

        Assert.Null(pending.Undo(0, Now));
        Assert.Equal(["First", "Twelve"], new[] { Names(pending.Bank).First(), Names(pending.Bank).Last() });
        Assert.Equal(2, pending.Outcomes.Count);

        Assert.Null(pending.Undo(1, Now));
        Assert.Equal("Twelve", Names(pending.Bank).Last());
        Assert.Single(pending.Outcomes);

        pending.Discard();
        Assert.True(pending.IsEmpty);
        Assert.Equal(10, pending.Bank.Boxes.Boxes.Count);
    }

    [Fact]
    public void A_change_a_later_one_needs_stays()
    {
        var pending = new PendingChanges(storage);
        var id = pending.Bank.Boxes.NextId;
        pending.Stage(new AddBoxChange(id, "Eleven"), Now);
        pending.Stage(new RenameBoxChange(id, "Favourites"), Now);

        var refusal = pending.Undo(0, Now);

        Assert.Equal("Can't undo that on its own: change 2 (Rename box Eleven to Favourites) needs it. Undo that one first.", refusal);
        Assert.Equal("Favourites", Names(pending.Bank).Last());
        Assert.Equal(2, pending.Outcomes.Count);
    }

    [Fact]
    public void Saving_backs_up_the_bank_first()
    {
        var pending = new PendingChanges(storage);
        pending.Stage(new RenameBoxChange(1, "First"), Now);
        pending.Save(Now);

        pending.Stage(new RenameBoxChange(1, "Second"), Now.AddMinutes(1));
        pending.Save(Now.AddMinutes(1));

        var backups = storage.Backups.BankBackups();
        Assert.Equal(2, backups.Count);
        using var stream = File.OpenRead(backups[^1]);
        Assert.Equal("First", BankJson.Read(stream).Boxes.Boxes[0].Name);
    }

    [Fact]
    public void A_bank_that_cant_be_read_is_never_written_over()
    {
        Directory.CreateDirectory(root);
        File.WriteAllText(storage.BankFile.Path, "{ not a bank");

        var pending = new PendingChanges(storage);

        Assert.NotNull(pending.LoadProblem);
        Assert.Equal(pending.LoadProblem, pending.Stage(new RenameBoxChange(1, "x"), Now).Refusal);
        Assert.Equal("{ not a bank", File.ReadAllText(storage.BankFile.Path));
        Assert.Null(pending.Restorable); // there's no backup yet
        Assert.Null(pending.RestoreOffer);
        Assert.Throws<InvalidOperationException>(() => pending.RestoreBackup(Now));
    }

    [Fact]
    public void A_damaged_bank_offers_its_newest_backup_and_restoring_it_makes_the_bank_usable_again()
    {
        // Issue #55. Two saves make two backups: the bank before each one.
        var first = new PendingChanges(storage);
        first.Stage(new RenameBoxChange(1, "First"), Now);
        first.Save(Now);
        first.Stage(new RenameBoxChange(1, "Second"), Now.AddMinutes(1));
        first.Save(Now.AddMinutes(1));
        var damaged = File.ReadAllBytes(storage.BankFile.Path)[..^20];
        File.WriteAllBytes(storage.BankFile.Path, damaged);

        var pending = new PendingChanges(storage);

        Assert.Contains("Open the bank to restore its newest backup.", pending.LoadProblem, StringComparison.Ordinal);
        Assert.Equal(storage.Backups.BankBackups()[^1], pending.Restorable?.Path);
        Assert.Contains($"from {Now.AddMinutes(1).ToLocalTime():g}", pending.RestoreOffer, StringComparison.Ordinal);
        Assert.Contains("just before the Save made then", pending.RestoreOffer, StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => pending.Open(null!)); // nothing can take part yet

        Assert.Null(pending.RestoreBackup(Now.AddMinutes(2)));

        Assert.Null(pending.LoadProblem);
        Assert.Null(pending.Restorable);
        Assert.Equal("First", pending.Bank.Boxes.Boxes[0].Name); // as it was before the second save
        Assert.Equal(damaged, File.ReadAllBytes(Assert.Single(Directory.GetFiles(BankRestore.DamagedFolder(storage)))));
        Assert.True(pending.Stage(new RenameBoxChange(1, "Third"), Now.AddMinutes(3)).Succeeded);
        Assert.True(pending.Save(Now.AddMinutes(3)).Written);
        Assert.Equal("Third", storage.Bank.Load().Boxes.Boxes[0].Name);
    }
}
