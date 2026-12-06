using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Rhome.App.Sprites;
using Rhome.Core;

namespace Rhome.App.Views;

/// <summary>
/// The living dex (issue #52): every species a Tier 1 game can hold, owned or not, a generation at a time, over the
/// bank. Tapping a species lists every copy the bank owns; one in the bank can be shown there, picked up. Read-only.
/// </summary>
/// <remarks>
/// A page per generation keeps the grid to at most 156 cells, so it's quick to build on the Thor without a virtualizing
/// panel, and a page scrolls. Only owned species show a sprite (from the sprite cache, as the bank does): an unowned
/// one shows its number, so the dex never downloads sprites for Pokémon the user doesn't have.
/// </remarks>
public sealed class LivingDexSheet : Border
{
    const double CellWidth = 64;
    const double CellHeight = 70;

    readonly TextBlock count = new();
    readonly StackPanel tabs = new() { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(12, 0, 0, 0) };
    readonly WrapPanel grid = new();
    readonly ScrollViewer scroller;
    readonly TextBlock title = new() { FontSize = 16, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
    readonly TextBlock summary = new() { FontSize = 12, Classes = { "muted" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 8) };
    readonly StackPanel copies = new() { Spacing = 8 };
    readonly Dictionary<int, Border> rings = [];
    Bank? bank;
    Func<Guid, string> saveName = _ => "a game";
    LivingDex? dex;
    DexRange page = LivingDex.Generations[0];
    int? selected;

    public LivingDexSheet()
    {
        IsVisible = false;
        Background = Palette.Scrim;

        var close = new Button { Content = "Close", Margin = new Thickness(8, 0, 0, 0) };
        close.Click += (_, _) => Hide();
        DockPanel.SetDock(close, Dock.Right);
        var pill = new Border { Classes = { "pill" }, Child = count, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        var heading = new TextBlock { Text = "Living dex", FontSize = 18, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        header.Children.Add(close);
        foreach (var part in new Control[] { heading, pill, tabs })
        {
            DockPanel.SetDock(part, Dock.Left);
            header.Children.Add(part);
        }
        header.Children.Add(new Panel()); // fills the rest
        DockPanel.SetDock(header, Dock.Top);

        scroller = new ScrollViewer { Content = grid, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        var side = new Border
        {
            Classes = { "card" },
            Padding = new Thickness(12),
            Child = new ScrollViewer { Content = new StackPanel { Children = { title, summary, copies } } },
        };
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("*,10,220") };
        Grid.SetColumn(side, 2);
        body.Children.Add(scroller);
        body.Children.Add(side);

        var card = new Border
        {
            Classes = { "card" },
            Margin = new Thickness(8),
            Padding = new Thickness(12),
            Child = new DockPanel { Children = { header, body } },
        };
        Child = card;
    }

    /// <summary>Raised when the user asks to see a copy in the bank: open its box with it picked up.</summary>
    public event Action<Guid>? ShowInBank;

    /// <summary>
    /// Shows the living dex of <paramref name="bank"/>: the bank as the pending changes leave it. It keeps the page and
    /// species shown last time, so coming back from the bank lands where the user was.
    /// </summary>
    /// <param name="saveName">What to call a save the bank knows, by ID.</param>
    public void Show(Bank bank, Func<Guid, string> saveName)
    {
        this.bank = bank;
        this.saveName = saveName;
        dex = LivingDex.Of(bank);
        count.Text = DexText.Count(dex);
        DrawTabs();
        DrawPage();
        DrawSelected();
        IsVisible = true;
    }

    public void Hide() => IsVisible = false;

    void DrawTabs()
    {
        tabs.Children.Clear();
        foreach (var generation in LivingDex.Generations)
        {
            var tab = new Button
            {
                Padding = new Thickness(10, 2),
                Content = new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = DexText.Generation(generation), FontSize = 13, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center },
                        new TextBlock { Text = DexText.Count(dex!, generation), FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center },
                    },
                },
            };
            tab.Classes.Set("accent", generation == page);
            tab.Click += (_, _) =>
            {
                if (generation == page)
                    return;
                page = generation;
                DrawTabs();
                DrawPage();
                scroller.Offset = default;
            };
            tabs.Children.Add(tab);
        }
    }

    void DrawPage()
    {
        grid.Children.Clear();
        rings.Clear();
        for (var species = page.First; species <= page.Last; species++)
        {
            var entry = dex![species];
            var cell = entry.IsOwned ? Owned(entry) : NotOwned(species);
            cell.Width = CellWidth;
            cell.Height = CellHeight;
            cell.Margin = default;
            cell.Click += (_, _) => Select(entry.Species);

            var ring = new Border { Child = cell, Padding = new Thickness(2), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(2) };
            rings[species] = ring;
            grid.Children.Add(ring);
        }
        Ring(selected, true);
    }

    /// <summary>An owned species: its plain sprite (form, shininess and gender are later layers), faded when every copy is away.</summary>
    static Button Owned(DexEntry entry)
    {
        var sprite = new SpriteRequest(entry.Species, 0, IsShiny: false, IsFemale: false, IsEgg: false, Format: 5);
        var face = SlotFace.For(sprite, EnglishNames.Species(entry.Species), DexText.Number(entry.Species), 10);
        return SlotFace.Button(face, entry.Status == DexStatus.Away ? SlotState.Away : SlotState.Normal);
    }

    /// <summary>A species the bank has none of: an empty, dim slot with its number.</summary>
    static Button NotOwned(int species) => new()
    {
        Classes = { "slot", "hollow" },
        Opacity = 0.55,
        Content = new TextBlock
        {
            Text = DexText.Number(species),
            FontSize = 11,
            Classes = { "muted" },
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        },
    };

    void Select(int species)
    {
        Ring(selected, false);
        selected = species;
        Ring(selected, true);
        DrawSelected();
    }

    /// <summary>Marks the chosen species with an accent ring, or takes the ring off.</summary>
    void Ring(int? species, bool on)
    {
        if (species is not { } shown || !rings.TryGetValue(shown, out var ring))
            return;
        if (on)
            ring[!BorderBrushProperty] = ring.GetResourceObservable("RhomeAccent").ToBinding();
        else
            ring.ClearValue(BorderBrushProperty);
    }

    void DrawSelected()
    {
        copies.Children.Clear();
        if (selected is not { } species || dex is null || bank is null)
        {
            title.Text = "Every copy you own";
            summary.Text = "Tap a species to see every copy of it. A faded one with a dashed outline is out in a game, and " +
                           "still counts. An empty slot with only a number is one you don't have yet.";
            return;
        }

        var entry = dex[species];
        title.Text = DexText.Title(entry);
        summary.Text = DexText.Summary(entry);
        foreach (var copy in DexText.Copies(bank, entry, saveName))
        {
            var row = new StackPanel { Spacing = 2 };
            row.Children.Add(new TextBlock { Text = copy.Name, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
            row.Children.Add(new TextBlock { Text = copy.Where, FontSize = 12, Classes = { "muted" }, TextWrapping = TextWrapping.Wrap });
            if (!copy.IsAway)
            {
                var show = new Button { Content = "Show in bank", FontSize = 13, Padding = new Thickness(10, 0), Margin = new Thickness(0, 4, 0, 0) };
                show.Click += (_, _) => ShowInBank?.Invoke(copy.Id);
                row.Children.Add(show);
            }
            copies.Children.Add(row);
        }
    }
}
