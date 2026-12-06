using System.Text;
using Rhome.Core;

namespace Rhome.App.Tests;

/// <summary>Bank export and import from the app (issue #53): picked through the platform, confirmed before replacing.</summary>
public sealed class BankFilesTests : IDisposable
{
    static readonly DateTimeOffset Now = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);

    readonly string root = Directory.CreateTempSubdirectory("rhome-test-").FullName;

    public void Dispose() => Directory.Delete(root, recursive: true);

    /// <summary>A device: its own app storage, and a platform whose pickers the test drives.</summary>
    FakePlatform Device(string name)
    {
        var platform = new FakePlatform(Path.Combine(root, name));
        Directory.CreateDirectory(platform.Storage.Root);
        return platform;
    }

    /// <summary>A bank with renamed and added boxes, saved on <paramref name="platform"/>.</summary>
    static PendingChanges WithSavedChanges(FakePlatform platform)
    {
        var pending = new PendingChanges(platform.Storage);
        Assert.True(pending.Stage(new RenameBoxChange(1, "Starters"), Now).Succeeded);
        Assert.True(pending.Stage(new AddBoxChange(pending.Bank.Boxes.NextId, "Keepers"), Now).Succeeded);
        Assert.True(pending.Save(Now).Written);
        return pending;
    }

    [Fact]
    public async Task Export_then_import_on_another_device_gives_an_identical_bank()
    {
        var thor = Device("thor");
        WithSavedChanges(thor);
        var exportPath = Path.Combine(root, "export.json");
        thor.NextSaveAs = exportPath;

        var exported = await new BankFiles(thor, new PendingChanges(thor.Storage)).ExportAsync(Now);

        Assert.Equal("rhome-bank-2026-12-06.json", thor.LastSuggestedName);
        Assert.Contains("Exported the bank (0 Pokémon, 11 boxes, 0 saves) to export.json", exported.Message);
        Assert.Equal(File.ReadAllBytes(thor.Storage.BankFile.Path), File.ReadAllBytes(exportPath));

        var computer = Device("computer");
        var pending = new PendingChanges(computer.Storage);
        var files = new BankFiles(computer, pending);
        computer.NextRead = new ReadFile("export.json", File.ReadAllBytes(exportPath));

        var picked = await files.PickImportAsync();
        Assert.NotNull(picked.Import);
        Assert.Equal("Replace your bank with export.json? It holds 0 Pokémon, 11 boxes, 0 saves. " +
                     "Your bank now holds 0 Pokémon, 10 boxes, 0 saves; it's kept as a bank snapshot first.", picked.Message);
        Assert.False(computer.Storage.BankFile.Exists); // nothing changes before the user confirms

        var imported = files.Import(picked.Import, Now);

        Assert.StartsWith("Imported export.json", imported.Message);
        Assert.Equal(File.ReadAllBytes(thor.Storage.BankFile.Path), File.ReadAllBytes(computer.Storage.BankFile.Path));
        Assert.Equal(BankJson.ToBytes(thor.Storage.Bank.Load()), BankJson.ToBytes(pending.Bank)); // the screens see it at once
        Assert.Equal("Starters", pending.Bank.Boxes.Boxes[0].Name);
        Assert.Equal(BankFiles.MaxImportBytes, computer.LastMaxBytes);
    }

    [Fact]
    public async Task Import_keeps_the_bank_it_replaces_as_a_snapshot()
    {
        var device = Device("thor");
        WithSavedChanges(device);
        var before = File.ReadAllBytes(device.Storage.BankFile.Path);
        var pending = new PendingChanges(device.Storage);
        var files = new BankFiles(device, pending);
        device.NextRead = new ReadFile("other.json", BankJson.ToBytes(new Bank()));

        var picked = await files.PickImportAsync();
        files.Import(picked.Import!, Now);

        var snapshot = device.Storage.Backups.BankBackups()[^1]; // the one before it is from the Save
        Assert.Equal(before, File.ReadAllBytes(snapshot));
        Assert.Equal("Box 1", pending.Bank.Boxes.Boxes[0].Name);
    }

    [Fact]
    public async Task A_file_that_isnt_a_bank_is_refused_and_nothing_changes()
    {
        var device = Device("thor");
        WithSavedChanges(device);
        var before = File.ReadAllBytes(device.Storage.BankFile.Path);
        var backupsBefore = device.Storage.Backups.BankBackups();
        var files = new BankFiles(device, new PendingChanges(device.Storage));
        device.NextRead = new ReadFile("emerald.sav", File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "fixtures", "emerald.sav")));

        var picked = await files.PickImportAsync();

        Assert.Null(picked.Import);
        Assert.StartsWith("emerald.sav can't be imported, so nothing was changed.", picked.Message);
        Assert.Equal(before, File.ReadAllBytes(device.Storage.BankFile.Path));
        Assert.Equal(backupsBefore, device.Storage.Backups.BankBackups());
    }

    [Fact]
    public async Task A_cut_short_export_is_refused()
    {
        var device = Device("thor");
        var export = BankJson.ToBytes(new Bank());
        var files = new BankFiles(device, new PendingChanges(device.Storage));
        device.NextRead = new ReadFile("half.json", export[..(export.Length / 2)]);

        var picked = await files.PickImportAsync();

        Assert.Null(picked.Import);
        Assert.Contains("can't be imported", picked.Message);
        Assert.False(device.Storage.BankFile.Exists);
    }

    [Fact]
    public async Task Nothing_is_imported_while_changes_are_pending()
    {
        var device = Device("thor");
        var pending = new PendingChanges(device.Storage);
        var files = new BankFiles(device, pending);
        device.NextRead = new ReadFile("bank.json", BankJson.ToBytes(new Bank()));
        Assert.True(pending.Stage(new RenameBoxChange(1, "Starters"), Now).Succeeded);

        var picked = await files.PickImportAsync();

        Assert.Null(picked.Import);
        Assert.StartsWith("Save or discard the pending changes first", picked.Message);

        // Changes staged after the file was picked: the import still waits for them.
        pending.Discard();
        var waiting = (await files.PickImportAsync()).Import!;
        Assert.True(pending.Stage(new RenameBoxChange(1, "Starters"), Now).Succeeded);
        Assert.StartsWith("Save or discard", files.Import(waiting, Now).Message);
        Assert.False(device.Storage.BankFile.Exists);
    }

    [Fact]
    public async Task A_bank_that_cant_be_read_can_be_replaced_by_an_import_and_is_kept()
    {
        var device = Device("thor");
        var damaged = Encoding.UTF8.GetBytes("{\"format\":\"rhome-bank\",\"version\":1,\"bo");
        File.WriteAllBytes(device.Storage.BankFile.Path, damaged);
        var pending = new PendingChanges(device.Storage);
        Assert.NotNull(pending.LoadProblem);
        var files = new BankFiles(device, pending);
        device.NextRead = new ReadFile("bank.json", BankJson.ToBytes(new Bank()));

        var picked = await files.PickImportAsync();
        Assert.Contains("Your bank now can't be read; it's kept as a bank snapshot first.", picked.Message);
        files.Import(picked.Import!, Now);

        Assert.Null(pending.LoadProblem);
        Assert.Equal(damaged, File.ReadAllBytes(Assert.Single(device.Storage.Backups.BankBackups())));
    }

    [Fact]
    public async Task A_bank_that_cant_be_read_isnt_exported()
    {
        var device = Device("thor");
        File.WriteAllText(device.Storage.BankFile.Path, "not a bank");
        device.NextSaveAs = Path.Combine(root, "export.json");

        var result = await new BankFiles(device, new PendingChanges(device.Storage)).ExportAsync(Now);

        Assert.StartsWith("The bank can't be exported:", result.Message);
        Assert.False(File.Exists(device.NextSaveAs));
    }

    [Fact]
    public async Task Cancelling_a_picker_does_nothing()
    {
        var device = Device("thor");
        var files = new BankFiles(device, new PendingChanges(device.Storage));

        Assert.Null((await files.ExportAsync(Now)).Message);
        Assert.Null((await files.PickImportAsync()).Message);
        Assert.False(device.Storage.BankFile.Exists);
    }

    [Fact]
    public async Task A_file_that_cant_be_read_is_reported()
    {
        var device = Device("thor");
        device.ReadFails = new IOException("too big");

        var result = await new BankFiles(device, new PendingChanges(device.Storage)).PickImportAsync();

        Assert.Equal("The file couldn't be read, so nothing was imported: too big", result.Message);
    }
}
