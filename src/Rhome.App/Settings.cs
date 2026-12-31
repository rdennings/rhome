using System.Reflection;
using Rhome.FileSystem;

namespace Rhome.App;

/// <summary>
/// The first-launch disclaimer (docs/SCOPE.md "Safety and principles", issue #54), in the words the README's
/// "Before you start" and "Legal" sections use.
/// </summary>
public static class Disclaimer
{
    public const string Title = "Before you start";

    public static IReadOnlyList<string> Paragraphs { get; } =
    [
        "rhome writes Pokémon into your game saves. It backs every save up before it writes, but writing a save always " +
        "carries some risk. Think before moving Pokémon into a save you'd hate to lose.",
        "rhome is built for emulators. Importing data into games on official hardware isn't recommended.",
        "rhome is a fan project, not affiliated with, endorsed by, or sponsored by Nintendo, Game Freak, Creatures Inc., " +
        "or The Pokémon Company. The authors aren't responsible for lost or corrupted saves, bricked or locked games, or " +
        "any action taken against your account.",
    ];

    public const string Accept = "I understand";
}

/// <summary>
/// The app's settings (issue #54): the disclaimer acknowledgement, how many backups to keep and the beta features, kept in
/// <c>settings.json</c> through <see cref="AppStorage"/>, which the backups read. Also the version About shows.
/// </summary>
public sealed class Settings(IAppPlatform platform)
{
    public const string RepoUrl = "https://github.com/rdennings/rhome";

    AppStorage Storage => platform.Storage;

    /// <summary>Acknowledged this session, also when it couldn't be written down.</summary>
    bool acceptedNow;

    public AppSettings Current => Storage.Settings;

    /// <summary>Why <c>settings.json</c> couldn't be read, if it couldn't.</summary>
    public string? LoadProblem => Storage.SettingsProblem;

    /// <summary>Whether the disclaimer still has to be shown: it hasn't been acknowledged on this device.</summary>
    public bool NeedsDisclaimer => !acceptedNow && Current.DisclaimerAccepted is null;

    /// <summary>
    /// The user acknowledged the disclaimer. It isn't shown again, unless <c>settings.json</c> can't be written, in
    /// which case it's shown again next launch. Returns a line for the log.
    /// </summary>
    public string AcceptDisclaimer(DateTimeOffset now)
    {
        acceptedNow = true;
        return Change(Current with { DisclaimerAccepted = now }) is { } problem
            ? $"disclaimer: acknowledged, but {problem}, so it shows again next launch"
            : "disclaimer: acknowledged";
    }

    /// <summary>
    /// Sets how many backups to keep of each save, between <see cref="AppSettings.MinBackups"/> and
    /// <see cref="AppSettings.MaxBackups"/>. Nothing is deleted now. Returns a line for the log.
    /// </summary>
    public string SetSaveBackups(int count)
    {
        count = Math.Clamp(count, AppSettings.MinBackups, AppSettings.MaxBackups);
        return Change(Current with { SaveBackups = count }) is { } problem
            ? $"settings: {problem}, so rhome still keeps {Backups(Current.SaveBackups)} of each save"
            : $"settings: keep {Backups(count)} of each save";
    }

    /// <summary>Sets how many bank snapshots to keep, like <see cref="SetSaveBackups"/>. Returns a line for the log.</summary>
    public string SetBankSnapshots(int count)
    {
        count = Math.Clamp(count, AppSettings.MinBackups, AppSettings.MaxBackups);
        return Change(Current with { BankSnapshots = count }) is { } problem
            ? $"settings: {problem}, so rhome still keeps {Snapshots(Current.BankSnapshots)} of the bank"
            : $"settings: keep {Snapshots(count)} of the bank";
    }

    /// <summary>Beta feature: whether My saves lists Gen 4 saves. Returns a line for the log.</summary>
    public string SetReadGen4(bool on) => SetBeta("reading Gen 4 saves", Current with { ReadGen4 = on }, on);

    /// <summary>Beta feature: whether My saves lists Gen 5 saves. Returns a line for the log.</summary>
    public string SetReadGen5(bool on) => SetBeta("reading Gen 5 saves", Current with { ReadGen5 = on }, on);

    string SetBeta(string what, AppSettings value, bool on) =>
        Change(value) is { } problem
            ? $"settings: {problem}, so {what} (beta) stays {(on ? "off" : "on")}"
            : $"settings: {what} (beta) is {(on ? "on" : "off")}";

    /// <summary>
    /// The app's version, e.g. "0.1.0": the platform's (on Android the package's, from the release tag), else the
    /// assembly's, without the commit hash the SDK appends.
    /// </summary>
    public string Version
    {
        get
        {
            var version = platform.Version;
            if (string.IsNullOrWhiteSpace(version))
            {
                var assembly = Assembly.GetEntryAssembly() ?? typeof(Settings).Assembly;
                version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                          ?? assembly.GetName().Version?.ToString();
            }
            return string.IsNullOrWhiteSpace(version) ? "unknown" : version.Split('+')[0];
        }
    }

    public static string Backups(int n) => n == 1 ? "1 backup" : $"{n} backups";

    public static string Snapshots(int n) => n == 1 ? "1 snapshot" : $"{n} snapshots";

    /// <summary>Writes the settings; returns what went wrong, or null.</summary>
    string? Change(AppSettings value)
    {
        try
        {
            Storage.SaveSettings(value);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"settings.json couldn't be written ({ex.Message})";
        }
    }
}
