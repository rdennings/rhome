using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Rhome.Core;

namespace Rhome.App.Views;

/// <summary>
/// My saves (issue #43): shows the known saves at once, then checks them (the launch check: only the known files, no
/// folder listing). Scan now finds new saves. One tap opens a save, reading it again first if it changed.
/// </summary>
public partial class SavesView : UserControl, IDualScreen
{
    /// <summary>Nothing of its own for the bottom screen: the log goes there.</summary>
    public Control? Bottom => null;

    /// <summary>With a second screen the log is on the bottom screen, so this one gets the whole top screen.</summary>
    public void SetDual(bool dual)
    {
        LogCard.IsVisible = !dual;
        Columns.ColumnDefinitions[1].Width = new GridLength(dual ? 0 : 10);
        Columns.ColumnDefinitions[2].Width = dual ? new GridLength(0) : new GridLength(2, GridUnitType.Star);
    }

    readonly MySaves? saves;
    readonly SettingsSheet sheet;
    bool busy;
    string? notice;
    readonly string? nothingFound;

    /// <summary>Raised when the user taps Set up again in Settings.</summary>
    public event Action? SetUpAgain;

    /// <summary>Raised when the user taps Bank.</summary>
    public event Action? OpenBank;

    /// <summary>Raised when a save was opened.</summary>
    public event Action<OpenedSave>? Opened;

    public SavesView() : this((Settings?)null) { }

    SavesView(Settings? settings)
    {
        InitializeComponent();
        sheet = new SettingsSheet(settings);
        nothingFound = EmptyText.Text;
        sheet.SetUpAgain += () => SetUpAgain?.Invoke();
        sheet.BetaChanged += () => ShowGames();
        ScanButton.Click += (_, _) => _ = Run(ScanAsync);
        BankButton.Click += (_, _) => OpenBank?.Invoke();
        SettingsButton.Click += (_, _) => sheet.Show();
        Root.Children.Add(sheet);
        SavesList.SelectionChanged += (_, _) =>
        {
            var tapped = (SavesList.SelectedItem as Control)?.Tag;
            if (tapped is null)
                return;
            SavesList.SelectedItem = null;
            if (tapped is FoundGame game)
                _ = OpenAsync(game);
            else if (tapped is ScannedFile file)
                ShowGames(null, [SaveText.Refused(file)]);
        };
    }

    public SavesView(MySaves saves, BankFiles? bankFiles = null, Settings? settings = null) : this(settings)
    {
        this.saves = saves;
        if (bankFiles is not null)
            sheet.UseBank(bankFiles);
        ShowGames(); // what was known last time, before the check: no I/O
    }

    /// <summary>Closes Settings if it's open; false when it wasn't, so the system back button leaves the app as usual.</summary>
    public bool CloseSheet()
    {
        if (!sheet.IsVisible)
            return false;
        sheet.Hide();
        return true;
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        _ = RefreshAsync();
    }

    /// <summary>The launch check; or a full scan when none has run yet (e.g. setup was done before saves.json existed).</summary>
    public Task RefreshAsync() => Run(saves?.ScannedAt is null ? ScanAsync : CheckAsync);

    async Task CheckAsync()
    {
        var result = await Task.Run(saves!.Check);
        int changed = result.In(SaveChange.Changed).Count(), gone = result.In(SaveChange.Gone).Count();
        var unreachable = result.In(SaveChange.Unreachable).Select(f => f.Where).Distinct().ToList();
        AppLog.Write($"launch check: {Plural(result.Files.Count, "file")} in {result.Took.TotalMilliseconds:0} ms, " +
                     $"{changed} changed, {gone} gone, {unreachable.Count} folders not reached");
        foreach (var file in result.In(SaveChange.Changed))
            AppLog.Write($"read again: {file.Entry.RelativePath} in {file.Where.Name}");
        foreach (var file in result.In(SaveChange.CheckedForDamage))
            AppLog.Write($"read once to check for damage: {file.Entry.RelativePath} in {file.Where.Name}");
        var read = result.In(SaveChange.Changed).Concat(result.In(SaveChange.CheckedForDamage));
        foreach (var trouble in read.Select(SaveText.Trouble).OfType<string>())
            AppLog.Write(trouble);
        foreach (var problem in result.Problems)
            AppLog.Write(problem);

        var notices = result.In(SaveChange.Gone).Where(saves.IsListed).Select(SaveText.Gone).ToList();
        if (unreachable.Count > 0)
            notices.Add(SaveText.CantReach(unreachable.Select(f => f.Name)));
        ShowGames($"Checked in {result.Took.TotalMilliseconds:0} ms", notices);
    }

    async Task ScanAsync()
    {
        var result = await Task.Run(() => saves!.Scan(DateTimeOffset.Now));
        foreach (var folder in result.Folders)
            AppLog.Write($"scanned {folder.Folder.Access.DisplayName}: {folder.State}, {folder.Files} files, " +
                         $"{folder.Saves} saves, {folder.Took.TotalMilliseconds:0} ms{(folder.Error is null ? "" : ": " + folder.Error)}");
        foreach (var trouble in result.Games.SelectMany(g => g.Copies).Concat(result.Unreadable).Select(SaveText.Trouble).OfType<string>())
            AppLog.Write(trouble);
        foreach (var problem in result.Problems)
            AppLog.Write(problem);

        var missed = result.Folders.Where(f => f.State != FolderScanState.Scanned).Select(f => f.Folder.Name).ToList();
        var took = result.Folders.Sum(f => f.Took.TotalMilliseconds);
        ShowGames($"Scanned in {took:0} ms", missed.Count > 0 ? [SaveText.CantReach(missed)] : []);
    }

    /// <summary>Opens a save, reading it again first if it changed; raises <see cref="Opened"/> when it worked.</summary>
    public Task OpenAsync(FoundGame game) => Run(() => Open(game));

    async Task Open(FoundGame game)
    {
        try
        {
            var opened = await Task.Run(() => saves!.Open(game));
            if (opened.ReadAgain)
                AppLog.Write($"{SaveText.Title(opened.Game)} changed since rhome last read it, so it was read again");
            AppLog.Write($"opened {SaveText.Title(opened.Game)}: {opened.Game.Loaded.Entry.RelativePath} in {opened.Game.Loaded.Where.Name}");
            ShowGames();
            Opened?.Invoke(opened);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            AppLog.Write($"couldn't open {SaveText.Title(game)}: {ex.Message}");
            ShowGames(null, [ex.Message]);
        }
    }

    /// <summary>One row: the title, where it is, and an amber line when rhome won't open it (tapping it says why).</summary>
    static Control Row(object tag, string title, string detail, string? warning)
    {
        var item = new StackPanel { Tag = tag };
        item.Children.Add(new TextBlock { Text = title, FontWeight = FontWeight.SemiBold });
        item.Children.Add(new TextBlock { Text = detail, TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.75 });
        if (warning is not null)
        {
            var line = new TextBlock { Text = warning, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
            line.Classes.Add("problem");
            item.Children.Add(line);
        }
        return item;
    }

    /// <summary>Redraws the list from <see cref="MySaves.Games"/> and <see cref="MySaves.Unreadable"/>.</summary>
    void ShowGames(string? status = null, IReadOnlyList<string>? notices = null)
    {
        if (saves is null)
            return;
        var rows = saves.Games.Select(g => Row(g, SaveText.Title(g), SaveText.Detail(g), SaveText.Warning(g)))
            .Concat(saves.Unreadable.Select(f => Row(f, SaveText.Title(f), SaveText.Detail(f), SaveText.Warning(f))))
            .ToList();
        SavesList.ItemsSource = rows;
        SavesHeader.Text = $"My saves ({rows.Count})";
        EmptyText.IsVisible = rows.Count == 0 && saves.ScannedAt is not null;
        EmptyText.Text = saves.AllGames.Count > 0 ? SaveText.Hidden(saves.AllGames.Count) : nothingFound;

        if (status is not null || StatusText.Text is null)
            StatusText.Text = string.Join(" · ", new[]
            {
                status,
                saves.ScannedAt is { } at ? $"last scan {at.ToLocalTime():g}" : "not scanned yet",
            }.OfType<string>());
        if (notices is not null)
        {
            if (notice is not null && !notices.Contains(notice))
                notices = [notice, .. notices];
            notice = null;
            Notices.Text = string.Join("\n", notices);
            Notices.IsVisible = notices.Count > 0;
        }
    }

    /// <summary>Shows a line above the list, e.g. why a save couldn't be opened.</summary>
    public void ShowNotice(string text)
    {
        ShowGames(null, [text]);
        notice = text; // kept for the check that runs when the list is shown again
    }

    static string Plural(int n, string what) => n == 1 ? $"1 {what}" : $"{n} {what}s";

    /// <summary>Runs one thing at a time, logs what goes wrong, and re-enables the buttons after.</summary>
    async Task Run(Func<Task> step)
    {
        if (saves is null || busy)
            return;
        busy = true;
        ScanButton.IsEnabled = sheet.CanSetUpAgain = SavesList.IsEnabled = false;
        try
        {
            await step();
        }
        catch (Exception ex)
        {
            AppLog.Write($"failed: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            busy = false;
            ScanButton.IsEnabled = sheet.CanSetUpAgain = SavesList.IsEnabled = true;
        }
    }
}
