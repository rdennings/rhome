namespace Rhome.FileSystem.Tests;

/// <summary><c>settings.json</c> and the backup counts it sets (issue #54).</summary>
public sealed class AppSettingsTests : IDisposable
{
    static readonly DateTimeOffset Monday = new(2026, 12, 7, 9, 0, 0, TimeSpan.Zero);

    readonly string root = Directory.CreateTempSubdirectory("rhome-test-").FullName;

    public void Dispose() => Directory.Delete(root, recursive: true);

    AppStorage Storage() => new(Path.Combine(root, "files"));

    string SettingsPath => Path.Combine(root, "files", "settings.json");

    [Fact]
    public void Without_a_settings_file_rhome_keeps_ten_of_each_and_writes_nothing()
    {
        var storage = Storage();

        Assert.Equal(AppSettings.Default, storage.Settings);
        Assert.Equal(10, storage.Backups.Keep);
        Assert.Equal(10, storage.Backups.KeepForBank);
        Assert.Null(storage.Settings.DisclaimerAccepted);
        Assert.Null(storage.SettingsProblem);
        Assert.False(File.Exists(SettingsPath));
    }

    [Fact]
    public void Saved_settings_are_read_back_by_the_next_launch()
    {
        Storage().SaveSettings(new AppSettings(SaveBackups: 3, BankSnapshots: 25, DisclaimerAccepted: Monday));

        var storage = Storage();

        Assert.Equal(new AppSettings(3, 25, Monday), storage.Settings);
        Assert.Equal(3, storage.Backups.Keep);
        Assert.Equal(25, storage.Backups.KeepForBank);
    }

    [Fact]
    public void A_field_the_file_lacks_takes_its_default()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, """{ "saveBackups": 4 }""");

        Assert.Equal(new AppSettings(SaveBackups: 4), Storage().Settings);
    }

    [Theory]
    [InlineData("{ \"saveBackups\": ")]
    [InlineData("not json")]
    [InlineData("null")]
    public void A_damaged_file_keeps_the_most_backups_and_is_left_alone_until_the_settings_change(string contents)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, contents);
        var storage = Storage();

        Assert.Equal(AppSettings.Unreadable, storage.Settings);
        Assert.Equal(AppSettings.MaxBackups, storage.Backups.Keep);
        Assert.Equal(AppSettings.MaxBackups, storage.Backups.KeepForBank);
        Assert.Contains("settings.json couldn't be read", storage.SettingsProblem, StringComparison.Ordinal);
        Assert.Equal(contents, File.ReadAllText(SettingsPath));

        storage.SaveSettings(storage.Settings with { SaveBackups = 5 });

        Assert.Null(storage.SettingsProblem);
        Assert.Equal(new AppSettings(5, AppSettings.MaxBackups), Storage().Settings);
    }

    [Fact]
    public void A_count_below_one_keeps_the_most_and_a_count_above_the_most_is_kept()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, """{ "saveBackups": 0, "bankSnapshots": 80 }""");

        Assert.Equal(new AppSettings(AppSettings.MaxBackups, 80), Storage().Settings);
    }

    [Fact]
    public void Lowering_a_count_deletes_nothing_until_the_next_backup()
    {
        var storage = Storage();
        var save = Guid.NewGuid();
        for (var i = 1; i <= 6; i++)
        {
            storage.Backups.KeepSave(save, [(byte)i], Monday.AddMinutes(i));
            storage.Backups.KeepBank([(byte)i], Monday.AddMinutes(i));
        }

        storage.SaveSettings(storage.Settings with { SaveBackups = 2, BankSnapshots = 3 });

        Assert.Equal(6, storage.Backups.SaveBackups(save).Count);
        Assert.Equal(6, storage.Backups.BankBackups().Count);

        storage.Backups.KeepSave(save, [7], Monday.AddMinutes(7));

        Assert.Equal([[6], [7]], storage.Backups.SaveBackups(save).Select(File.ReadAllBytes));
        Assert.Equal(6, storage.Backups.BankBackups().Count); // the bank's turn comes at its own next snapshot

        storage.Backups.KeepBank([7], Monday.AddMinutes(7));

        Assert.Equal([[5], [6], [7]], storage.Backups.BankBackups().Select(File.ReadAllBytes));
    }

    [Fact]
    public void Saves_and_the_bank_keep_their_own_counts()
    {
        var backups = new BackupFolder(Path.Combine(root, "backups"), keep: 1, keepBank: 2);
        var save = Guid.NewGuid();
        for (var i = 1; i <= 3; i++)
        {
            backups.KeepSave(save, [(byte)i], Monday.AddMinutes(i));
            backups.KeepBank([(byte)i], Monday.AddMinutes(i));
        }

        Assert.Equal([[3]], backups.SaveBackups(save).Select(File.ReadAllBytes));
        Assert.Equal([[2], [3]], backups.BankBackups().Select(File.ReadAllBytes));
        Assert.Equal(4, new BackupFolder(root, keep: 4).KeepForBank);
        Assert.Throws<ArgumentOutOfRangeException>(() => new BackupFolder(root, keep: 3, keepBank: 0));
    }
}
