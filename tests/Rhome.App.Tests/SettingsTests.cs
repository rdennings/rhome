using Rhome.FileSystem;

namespace Rhome.App.Tests;

/// <summary>The disclaimer and the settings (issue #54), on real folders with a pretend platform.</summary>
public sealed class SettingsTests : IDisposable
{
    static readonly DateTimeOffset Monday = new(2026, 12, 7, 9, 0, 0, TimeSpan.Zero);

    readonly string root = Directory.CreateTempSubdirectory("rhome-test-").FullName;
    readonly FakePlatform platform;

    public SettingsTests() => platform = new FakePlatform(Path.Combine(root, "app"));

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Fact]
    public void The_disclaimer_shows_until_it_is_acknowledged_and_then_never_again()
    {
        var settings = new Settings(platform);
        Assert.True(settings.NeedsDisclaimer);

        Assert.Equal("disclaimer: acknowledged", settings.AcceptDisclaimer(Monday));

        Assert.False(settings.NeedsDisclaimer);
        Assert.False(new Settings(new FakePlatform(Path.Combine(root, "app"))).NeedsDisclaimer);
        Assert.Equal(Monday, new AppStorage(Path.Combine(root, "app")).Settings.DisclaimerAccepted);
    }

    [Fact]
    public void An_acknowledgement_that_cant_be_written_lets_the_user_on_and_asks_again_next_launch()
    {
        var blocked = Path.Combine(root, "blocked");
        File.WriteAllText(blocked, "a file where the app's folder should be");
        var settings = new Settings(new FakePlatform(blocked));

        var line = settings.AcceptDisclaimer(Monday);

        Assert.False(settings.NeedsDisclaimer);
        Assert.Contains("shows again next launch", line, StringComparison.Ordinal);
        Assert.True(new Settings(new FakePlatform(blocked)).NeedsDisclaimer);
    }

    [Fact]
    public void Acknowledging_keeps_the_backup_counts()
    {
        var settings = new Settings(platform);
        settings.SetSaveBackups(4);

        settings.AcceptDisclaimer(Monday);

        Assert.Equal(new AppSettings(4, AppSettings.DefaultBackups, Monday), platform.Storage.Settings);
    }

    [Fact]
    public void Backup_counts_are_kept_and_used_by_the_backups()
    {
        var settings = new Settings(platform);

        Assert.Equal("settings: keep 3 backups of each save", settings.SetSaveBackups(3));
        Assert.Equal("settings: keep 1 snapshot of the bank", settings.SetBankSnapshots(1));

        Assert.Equal(3, platform.Storage.Backups.Keep);
        Assert.Equal(1, platform.Storage.Backups.KeepForBank);
        var again = new AppStorage(Path.Combine(root, "app")).Settings;
        Assert.Equal((3, 1), (again.SaveBackups, again.BankSnapshots));
    }

    [Theory]
    [InlineData(0, AppSettings.MinBackups)]
    [InlineData(-5, AppSettings.MinBackups)]
    [InlineData(51, AppSettings.MaxBackups)]
    [InlineData(1000, AppSettings.MaxBackups)]
    public void Backup_counts_stay_between_one_and_fifty(int asked, int kept)
    {
        var settings = new Settings(platform);

        settings.SetSaveBackups(asked);
        settings.SetBankSnapshots(asked);

        Assert.Equal((kept, kept), (settings.Current.SaveBackups, settings.Current.BankSnapshots));
    }

    [Fact]
    public void A_count_that_cant_be_written_isnt_used()
    {
        var blocked = Path.Combine(root, "blocked");
        File.WriteAllText(blocked, "a file where the app's folder should be");
        var settings = new Settings(new FakePlatform(blocked));

        var line = settings.SetSaveBackups(2);

        Assert.Contains("couldn't be written", line, StringComparison.Ordinal);
        Assert.Contains("still keeps 10 backups", line, StringComparison.Ordinal);
        Assert.Equal(AppSettings.DefaultBackups, settings.Current.SaveBackups);
    }

    [Fact]
    public void Beta_features_are_off_until_turned_on_and_are_kept()
    {
        var settings = new Settings(platform);
        settings.SetSaveBackups(4);
        Assert.Equal([3], Enumerable.Range(1, 9).Where(g => settings.Current.Reads((byte)g)));

        Assert.Equal("settings: reading Gen 4 saves (beta) is on", settings.SetReadGen4(true));
        Assert.Equal("settings: reading Gen 5 saves (beta) is on", settings.SetReadGen5(true));
        Assert.Equal("settings: reading Gen 4 saves (beta) is off", settings.SetReadGen4(false));

        var again = new AppStorage(Path.Combine(root, "app")).Settings;
        Assert.Equal([3, 5], Enumerable.Range(1, 9).Where(g => again.Reads((byte)g)));
        Assert.Equal(4, again.SaveBackups);
    }

    [Fact]
    public void A_beta_feature_that_cant_be_written_stays_as_it_was()
    {
        var blocked = Path.Combine(root, "blocked");
        File.WriteAllText(blocked, "a file where the app's folder should be");
        var settings = new Settings(new FakePlatform(blocked));

        Assert.EndsWith("so reading Gen 4 saves (beta) stays off", settings.SetReadGen4(true), StringComparison.Ordinal);
        Assert.False(settings.Current.ReadGen4);
    }

    [Fact]
    public void Changing_a_count_deletes_no_backups()
    {
        var save = Guid.NewGuid();
        for (var i = 1; i <= 4; i++)
            platform.Storage.Backups.KeepSave(save, [(byte)i], Monday.AddMinutes(i));

        new Settings(platform).SetSaveBackups(1);

        Assert.Equal(4, platform.Storage.Backups.SaveBackups(save).Count);
    }

    [Fact]
    public void The_version_is_the_platforms_without_build_metadata()
    {
        platform.Version = "0.4.2";
        Assert.Equal("0.4.2", new Settings(platform).Version);

        platform.Version = null;
        var fallback = new Settings(platform).Version;
        Assert.False(string.IsNullOrWhiteSpace(fallback));
        Assert.DoesNotContain('+', fallback);
    }

    [Fact]
    public void The_disclaimer_says_what_the_readme_says()
    {
        var text = string.Join(" ", Disclaimer.Paragraphs);

        Assert.Contains("Think before moving Pokémon into a save", text, StringComparison.Ordinal);
        Assert.Contains("built for emulators", text, StringComparison.Ordinal);
        Assert.Contains("official hardware isn't recommended", text, StringComparison.Ordinal);
        Assert.Contains("aren't responsible for lost or corrupted saves, bricked or locked games", text, StringComparison.Ordinal);
    }
}
