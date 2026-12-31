using System.Text.Json;
using System.Text.Json.Serialization;

namespace Rhome.FileSystem;

/// <summary>
/// What <c>settings.json</c> holds (issue #54): how many backups to keep, when the user acknowledged the disclaimer,
/// and which beta features are on. A field the file doesn't have takes its default, so an older or newer file still reads.
/// </summary>
/// <param name="SaveBackups">How many backups to keep of each save.</param>
/// <param name="BankSnapshots">How many snapshots of the bank to keep.</param>
/// <param name="DisclaimerAccepted">When the user acknowledged the first-launch disclaimer; null until they have.</param>
/// <param name="ReadGen4">Beta: My saves lists Gen 4 saves.</param>
/// <param name="ReadGen5">Beta: My saves lists Gen 5 saves.</param>
public sealed record AppSettings(
    int SaveBackups = AppSettings.DefaultBackups,
    int BankSnapshots = AppSettings.DefaultBackups,
    DateTimeOffset? DisclaimerAccepted = null,
    bool ReadGen4 = false,
    bool ReadGen5 = false)
{
    /// <summary>
    /// Whether rhome lists and opens saves of this generation: Gen 3 always, Gen 4 and 5 when their beta feature is on.
    /// </summary>
    public bool Reads(byte generation) => generation switch
    {
        3 => true,
        4 => ReadGen4,
        5 => ReadGen5,
        _ => false,
    };

    /// <summary>What rhome kept before the setting existed.</summary>
    public const int DefaultBackups = 10;

    public const int MinBackups = 1;

    /// <summary>The most the settings screen offers: a few hundred MB at worst for a large bank.</summary>
    public const int MaxBackups = 50;

    public static AppSettings Default { get; } = new();

    /// <summary>
    /// What rhome uses while <c>settings.json</c> can't be read: the most backups, so a damaged file never makes
    /// rhome delete backups the user meant to keep.
    /// </summary>
    public static AppSettings Unreadable { get; } = new(MaxBackups, MaxBackups);

    /// <summary>
    /// The settings with counts rhome can use. A count below one (only a hand-edited file has one) becomes the most,
    /// for the same reason as <see cref="Unreadable"/>; a count above <see cref="MaxBackups"/> is kept as it is.
    /// </summary>
    public AppSettings Usable() => this with
    {
        SaveBackups = SaveBackups < MinBackups ? MaxBackups : SaveBackups,
        BankSnapshots = BankSnapshots < MinBackups ? MaxBackups : BankSnapshots,
    };

    /// <summary>Reads <c>settings.json</c>; a missing file is the defaults.</summary>
    /// <returns>The settings, and why the file couldn't be read if it couldn't (the settings are then <see cref="Unreadable"/>).</returns>
    public static (AppSettings Settings, string? Problem) Load(FileOnDisk file)
    {
        if (!file.Exists)
            return (Default, null);
        try
        {
            using var stream = file.OpenRead();
            var settings = JsonSerializer.Deserialize(stream, AppSettingsJsonContext.Default.AppSettings)
                           ?? throw new JsonException("The file holds no settings.");
            return (settings.Usable(), null);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return (Unreadable, $"settings.json couldn't be read, so rhome keeps up to {MaxBackups} backups of each save " +
                                $"and of the bank until the settings are changed, and shows the disclaimer again: {ex.Message}");
        }
    }

    public void Save(FileOnDisk file) =>
        file.Replace(JsonSerializer.SerializeToUtf8Bytes(this, AppSettingsJsonContext.Default.AppSettings));
}

// Source-generated, so reading needs no reflection (safe for trimmed builds).
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    RespectNullableAnnotations = true)]
[JsonSerializable(typeof(AppSettings))]
partial class AppSettingsJsonContext : JsonSerializerContext;
