using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Rhome.App.Sprites;
using Rhome.FileSystem;

namespace Rhome.App.Views;

/// <summary>
/// Settings, over My saves (issue #54): how many backups to keep, setup again, bank export and import (issue #53), the
/// beta features (which other generations My saves lists), and About: the version, the licence, the repo, the
/// disclaimer again, and where the sprites come from (issue #48).
/// "Download sprites for my games" fills the sprite cache in one go, so rhome shows every Pokémon offline.
/// </summary>
public sealed class SettingsSheet : Border
{
    /// <summary>The Gen 3–5 games rhome supports hold species up to Genesect.</summary>
    const int MyGamesMaxSpecies = 649;

    readonly TextBlock spriteState = new() { TextWrapping = TextWrapping.Wrap, Opacity = 0.85 };
    readonly Button download = new() { Content = "Download sprites for my games", Classes = { "accent" } };
    bool busy;

    readonly StackPanel bankSection = new() { Spacing = 10, IsVisible = false };
    readonly TextBlock bankState = new() { TextWrapping = TextWrapping.Wrap, Opacity = 0.85, IsVisible = false };
    readonly Button export = new() { Content = "Export bank", Margin = new Thickness(0, 0, 8, 0) };
    readonly Button import = new() { Content = "Import bank" };
    readonly TextBlock question = new() { TextWrapping = TextWrapping.Wrap, Foreground = Palette.Amber };
    readonly Button replace = new() { Content = "Replace my bank", Margin = new Thickness(0, 0, 8, 0) };
    readonly Button keep = new() { Content = "Keep my bank" };
    readonly StackPanel confirm = new() { Spacing = 8, IsVisible = false };
    BankFiles? bankFiles;
    ImportCheck? waiting;
    bool bankBusy;

    readonly Settings? settings;
    readonly Button setUpAgain = new() { Content = "Set up again" };
    readonly TextBlock version = new() { TextWrapping = TextWrapping.Wrap, Opacity = 0.85, IsVisible = false };
    readonly TextBlock linkState = new() { TextWrapping = TextWrapping.Wrap, Opacity = 0.85, IsVisible = false };
    readonly StackPanel disclaimer = new() { Spacing = 8, IsVisible = false };
    readonly Button showDisclaimer = new() { Content = "Show the disclaimer" };
    readonly List<Action> refresh = [];

    /// <summary>Raised when the user taps Set up again; the sheet has closed.</summary>
    public event Action? SetUpAgain;

    /// <summary>Raised when a beta feature was turned on or off: My saves lists other saves now.</summary>
    public event Action? BetaChanged;

    /// <summary>Whether Set up again can be tapped (not while My saves is scanning).</summary>
    public bool CanSetUpAgain
    {
        get => setUpAgain.IsEnabled;
        set => setUpAgain.IsEnabled = value;
    }

    public SettingsSheet(Settings? settings = null)
    {
        this.settings = settings;
        IsVisible = false;
        Background = Palette.Scrim;

        var close = new Button { Content = "Close", VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(12, 0, 0, 0) };
        close.Click += (_, _) => Hide();
        DockPanel.SetDock(close, Dock.Right);
        setUpAgain.Click += (_, _) =>
        {
            Hide();
            SetUpAgain?.Invoke();
        };
        var repo = new Button { Content = "Open " + Settings.RepoUrl["https://".Length..], Margin = new Thickness(0, 0, 8, 0) };
        repo.Click += (_, _) => OpenRepo();
        showDisclaimer.Click += (_, _) => ShowDisclaimer(!disclaimer.IsVisible);
        foreach (var paragraph in Disclaimer.Paragraphs)
            disclaimer.Children.Add(Paragraph(paragraph));

        download.Click += async (_, _) => await DownloadAsync();
        export.Click += async (_, _) => await ExportAsync();
        import.Click += async (_, _) => await PickImportAsync();
        replace.Click += (_, _) => Import();
        keep.Click += (_, _) =>
        {
            AppLog.Write("bank import: cancelled, the bank wasn't changed");
            BankState("Nothing was imported; your bank wasn't changed.");
        };
        confirm.Children.Add(question);
        confirm.Children.Add(new WrapPanel { Children = { replace, keep } });
        bankSection.Children.Add(Heading("Your bank"));
        bankSection.Children.Add(Paragraph("Export saves the whole bank as one plain JSON file wherever you pick, to keep a copy " +
                                           "or to move it to another device. Import replaces this bank with an exported file, " +
                                           "after asking; the bank it replaces is kept as a snapshot first."));
        bankSection.Children.Add(new WrapPanel { Children = { export, import } });
        bankSection.Children.Add(bankState);
        bankSection.Children.Add(confirm);

        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(new DockPanel { Children = { close, new TextBlock { Text = "Settings", FontSize = 22, FontWeight = FontWeight.SemiBold } } });
        if (settings is not null)
        {
            body.Children.Add(Heading("Backups"));
            body.Children.Add(Paragraph("Before rhome writes a save it keeps a copy of it, and before each change to the bank " +
                                        "it keeps a snapshot of the bank. Older copies are deleted as new ones are made. " +
                                        "Lowering a number deletes nothing now: the extra copies go the next time that save, " +
                                        "or the bank, is backed up."));
            body.Children.Add(Stepper("Backups of each save", () => settings.Current.SaveBackups, settings.SetSaveBackups));
            body.Children.Add(Stepper("Snapshots of the bank", () => settings.Current.BankSnapshots, settings.SetBankSnapshots));
        }
        body.Children.Add(Heading("Setup"));
        body.Children.Add(Paragraph("Run first-run setup again, for example after installing another emulator or to pick a " +
                                    "folder again. The folders already set up stay."));
        body.Children.Add(new WrapPanel { Children = { setUpAgain } });
        body.Children.Add(bankSection);
        if (settings is not null)
        {
            body.Children.Add(Heading("Beta features"));
            body.Children.Add(Paragraph("Not finished yet, so they're off unless you turn them on. rhome works with the Gen 3 games " +
                                        "for now; these let it read saves from other generations too. Turning one off only hides " +
                                        "its saves: nothing in them or in your bank changes."));
            body.Children.Add(Toggle("Read Gen 4 saves", "Diamond, Pearl, Platinum, HeartGold and SoulSilver",
                () => settings.Current.ReadGen4, settings.SetReadGen4));
            body.Children.Add(Toggle("Read Gen 5 saves", "Black, White, Black 2 and White 2",
                () => settings.Current.ReadGen5, settings.SetReadGen5));
        }
        body.Children.Add(Heading("About rhome"));
        body.Children.Add(version);
        body.Children.Add(Paragraph("A Pokémon bank for emulator players: move Pokémon between your games and a collection that keeps everything they have."));
        body.Children.Add(Paragraph("Free software under the GNU GPL v3. Source code and issues: github.com/rdennings/rhome. " +
                                    "Save and Pokémon formats are handled by PKHeX.Core (github.com/kwsch/PKHeX)."));
        body.Children.Add(new WrapPanel { Children = { repo, showDisclaimer } });
        body.Children.Add(linkState);
        body.Children.Add(disclaimer);
        body.Children.Add(Heading("Sprites"));
        body.Children.Add(Paragraph("Pokémon sprites come from PokeAPI/sprites (github.com/PokeAPI/sprites), thanks to everyone who collected them. " +
                                    "rhome doesn't include them: each one is loaded the first time it's shown, then kept on this device. " +
                                    "The images are © The Pokémon Company, Nintendo and Game Freak."));
        body.Children.Add(spriteState);
        body.Children.Add(new WrapPanel { Children = { download } });

        var card = new Border
        {
            MaxWidth = 720,
            Margin = new Thickness(16),
            Padding = new Thickness(20),
            CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(1),
            BorderBrush = Palette.CardBorder,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new ScrollViewer { Content = body },
        };
        card[!BackgroundProperty] = new DynamicResourceExtension("SystemRegionBrush");
        Child = card;
    }

    /// <summary>Shows the bank's export and import (issue #53).</summary>
    public void UseBank(BankFiles files)
    {
        bankFiles = files;
        bankSection.IsVisible = true;
    }

    public void Show()
    {
        if (!bankBusy)
            BankState(null);
        if (settings is not null)
        {
            version.Text = $"Version {settings.Version}";
            version.IsVisible = true;
        }
        linkState.IsVisible = false;
        ShowDisclaimer(false);
        foreach (var update in refresh)
            update();
        IsVisible = true;
        if (!busy)
            _ = CountAsync();
    }

    public void Hide() => IsVisible = false;

    static IReadOnlyList<string> MyGames(SpriteCache cache) => cache.Table.AllPaths(MyGamesMaxSpecies);

    async Task CountAsync()
    {
        if (SpriteImages.Cache is not { } cache)
        {
            spriteState.Text = "Sprites aren't available here.";
            download.IsEnabled = false;
            return;
        }
        var paths = MyGames(cache);
        var have = await Task.Run(() => paths.Count(cache.Has));
        spriteState.Text = have == paths.Count
            ? $"All {paths.Count} sprites for your games are on this device, so rhome shows them offline."
            : $"{have} of {paths.Count} sprites for your games are on this device. Download the rest to see every Pokémon offline (a few MB).";
        download.IsEnabled = have < paths.Count;
    }

    async Task DownloadAsync()
    {
        if (busy || SpriteImages.Cache is not { } cache)
            return;
        busy = true;
        download.IsEnabled = false;
        var progress = new Progress<(int Done, int Total)>(p => spriteState.Text = $"Downloading sprites: {p.Done} of {p.Total}…");
        try
        {
            var result = await cache.DownloadAllAsync(MyGames(cache), progress);
            AppLog.Write($"sprites: downloaded {result.Downloaded}, already had {result.AlreadyHad}, {result.Failed} failed");
            busy = false;
            await CountAsync();
            if (result.Failed > 0)
                spriteState.Text += $" {result.Failed} couldn't be downloaded: check the connection and try again.";
        }
        finally
        {
            busy = false;
        }
    }

    async Task ExportAsync()
    {
        if (bankBusy || bankFiles is null)
            return;
        BankState(null);
        await RunBank(async () => Report("bank export", await bankFiles.ExportAsync(DateTimeOffset.Now)));
    }

    async Task PickImportAsync()
    {
        if (bankBusy || bankFiles is null)
            return;
        BankState(null);
        await RunBank(async () =>
        {
            var result = await bankFiles.PickImportAsync();
            Report("bank import", result);
            if (result.Import is { } file)
            {
                waiting = file;
                question.Text = file.Question;
                confirm.IsVisible = true;
            }
        });
    }

    void Import()
    {
        if (bankBusy || bankFiles is null || waiting is not { } file)
            return;
        BankState(null);
        Report("bank import", bankFiles.Import(file, DateTimeOffset.Now));
    }

    void Report(string what, BankFileResult result)
    {
        if (result.Message is null)
            return; // the user cancelled the picker
        AppLog.Write($"{what}: {result.Message}");
        if (result.Import is null)
            BankState(result.Message);
    }

    /// <summary>Shows a line under the bank buttons, and puts away an import that was waiting to be confirmed.</summary>
    void BankState(string? text)
    {
        waiting = null;
        confirm.IsVisible = false;
        bankState.Text = text;
        bankState.IsVisible = text is not null;
    }

    /// <summary>One bank step at a time, with the buttons off while a picker is open.</summary>
    async Task RunBank(Func<Task> step)
    {
        bankBusy = true;
        export.IsEnabled = import.IsEnabled = false;
        try
        {
            await step();
        }
        catch (Exception ex)
        {
            AppLog.Write($"bank export/import failed: {ex.GetType().Name}: {ex.Message}");
            BankState($"Something went wrong, so nothing was changed: {ex.Message}");
        }
        finally
        {
            bankBusy = false;
            export.IsEnabled = import.IsEnabled = true;
        }
    }

    /// <summary>A count with − and + beside it (issue #54); each tap is saved at once and logged.</summary>
    Control Stepper(string label, Func<int> get, Func<int, string> set)
    {
        var value = new TextBlock
        {
            MinWidth = 40,
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = FontWeight.SemiBold,
        };
        var less = new Button { Content = "−", Classes = { "icon" } };
        var more = new Button { Content = "+", Classes = { "icon" } };
        void Update()
        {
            var n = get();
            value.Text = n.ToString(CultureInfo.CurrentCulture);
            less.IsEnabled = n > AppSettings.MinBackups;
            more.IsEnabled = n < AppSettings.MaxBackups;
        }
        void Step(int by)
        {
            AppLog.Write(set(get() + by));
            Update();
        }
        less.Click += (_, _) => Step(-1);
        more.Click += (_, _) => Step(+1);
        refresh.Add(Update);
        Update();

        var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { less, value, more } };
        DockPanel.SetDock(buttons, Dock.Right);
        return new DockPanel { MaxWidth = 480, HorizontalAlignment = HorizontalAlignment.Left, Children = { buttons, text } };
    }

    /// <summary>A beta feature's switch; each change is saved at once and logged, and the switch shows what was saved.</summary>
    Control Toggle(string label, string detail, Func<bool> get, Func<bool, string> set)
    {
        var toggle = new ToggleSwitch { OnContent = null, OffContent = null, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        void Update() => toggle.IsChecked = get();
        toggle.IsCheckedChanged += (_, _) =>
        {
            var on = toggle.IsChecked == true;
            if (on == get())
                return; // Update, below
            AppLog.Write(set(on));
            Update();
            BetaChanged?.Invoke();
        };
        refresh.Add(Update);
        Update();

        var text = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = detail, TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.7 },
            },
        };
        AutomationProperties.SetName(toggle, label);
        DockPanel.SetDock(toggle, Dock.Left);
        return new DockPanel { Children = { toggle, text } };
    }

    void ShowDisclaimer(bool show)
    {
        disclaimer.IsVisible = show;
        showDisclaimer.Content = show ? "Hide the disclaimer" : "Show the disclaimer";
    }

    void OpenRepo()
    {
        var opened = Host.Platform?.OpenWebPage(new Uri(Settings.RepoUrl)) ?? false;
        AppLog.Write(opened ? $"opened {Settings.RepoUrl}" : $"couldn't open {Settings.RepoUrl}: no browser");
        linkState.Text = opened ? null : $"There's no browser to open it with. The address is {Settings.RepoUrl}";
        linkState.IsVisible = !opened;
    }

    static TextBlock Heading(string text) =>
        new() { Text = text, FontSize = 16, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 8, 0, 0) };

    static TextBlock Paragraph(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Opacity = 0.85 };
}
