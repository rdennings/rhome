using Rhome.Core;

namespace Rhome.FileSystem;

/// <summary>
/// The app's own folder (PLAN.md §2 "Safety"): the bank, and the backups of saves and of the bank. On Android it's
/// the app's private storage, which needs no permission and is never an emulator's file.
/// </summary>
/// <remarks>
/// <code>
/// &lt;root&gt;/bank.json               the bank
/// &lt;root&gt;/setup.json              the save folders set up in first-run setup, and whether it's done
/// &lt;root&gt;/saves.json              the saves the last scan found, for the launch check
/// &lt;root&gt;/settings.json           how many backups to keep, when the disclaimer was acknowledged, beta features
/// &lt;root&gt;/backups/saves/&lt;id&gt;/     each save as it was before rhome wrote it
/// &lt;root&gt;/backups/bank/            the bank as it was before each change
/// &lt;root&gt;/backups/damaged/         bank files that couldn't be read, kept when a backup was restored over them (never cleared)
/// &lt;root&gt;/sprites/&lt;commit&gt;/        sprites loaded from PokeAPI/sprites, kept for good (rhome never ships them)
/// </code>
/// </remarks>
public sealed class AppStorage(string root)
{
    AppSettings? settings;
    string? settingsProblem;

    public string Root { get; } = Path.GetFullPath(root);

    public FileOnDisk BankFile => new(Path.Combine(Root, "bank.json"));

    public JsonBankStore Bank => new(BankFile);

    public FileOnDisk SetupFile => new(Path.Combine(Root, "setup.json"));

    public FileOnDisk SavesFile => new(Path.Combine(Root, "saves.json"));

    public FileOnDisk SettingsFile => new(Path.Combine(Root, "settings.json"));

    public string SpritesFolder => Path.Combine(Root, "sprites");

    /// <summary>The settings (issue #54), read from <c>settings.json</c> the first time they're needed.</summary>
    public AppSettings Settings
    {
        get
        {
            if (settings is null)
                (settings, settingsProblem) = AppSettings.Load(SettingsFile);
            return settings;
        }
    }

    /// <summary>Why <c>settings.json</c> couldn't be read, if it couldn't (see <see cref="AppSettings.Unreadable"/>).</summary>
    public string? SettingsProblem
    {
        get
        {
            _ = Settings;
            return settingsProblem;
        }
    }

    /// <summary>
    /// Writes the settings, and uses them from now on. Nothing is deleted here: a lower backup count applies the next
    /// time a backup is taken (<see cref="BackupFolder"/>).
    /// </summary>
    /// <exception cref="IOException">The file couldn't be written; the settings in use don't change.</exception>
    public void SaveSettings(AppSettings value)
    {
        value = value.Usable();
        value.Save(SettingsFile);
        settings = value;
        settingsProblem = null;
    }

    public BackupFolder Backups => new(Path.Combine(Root, "backups"), Settings.SaveBackups, Settings.BankSnapshots);
}
