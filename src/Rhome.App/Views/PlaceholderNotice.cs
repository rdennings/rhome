using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Rhome.Core;

namespace Rhome.App.Views;

/// <summary>
/// What rhome can tell about the picked-up placeholder (issue #51), when there's news: the Pokémon was moved in its
/// game, or the placeholder has gone stale (<see cref="PlaceholderStatus"/>). A stale one offers to clear it, and only
/// stages the clear after the user has read what it does and confirmed. Hidden otherwise.
/// </summary>
public sealed class PlaceholderNotice : Border
{
    readonly StackPanel panel = new() { Spacing = 6 };
    BankPokemon? record;
    PlaceholderStatus? status;
    string question = "";
    bool confirming;

    public PlaceholderNotice()
    {
        Classes.Add("card");
        Padding = new Thickness(12);
        Margin = new Thickness(0, 0, 0, 10);
        IsVisible = false;
        Child = panel;
    }

    /// <summary>Raised when the user confirmed clearing this placeholder: stage a <see cref="ClearPlaceholderChange"/>.</summary>
    public event Action<Guid>? Clear;

    /// <summary>Shows the placeholder's news, or hides when there's none (no placeholder picked, or nothing to say).</summary>
    /// <param name="question">What clearing it does (<see cref="Placeholders.ClearQuestion"/>), asked before it's staged.</param>
    public void Show(BankPokemon? record, PlaceholderStatus? status, string question)
    {
        if (record?.Id != this.record?.Id)
            confirming = false;
        this.record = record;
        this.status = status;
        this.question = question;
        Draw();
    }

    void Draw()
    {
        panel.Children.Clear();
        if (record is null || status is null || status.State == PlaceholderState.Out)
        {
            IsVisible = false;
            confirming = false;
            return;
        }

        var text = new TextBlock { Text = status.Text, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold };
        if (status.IsStale)
            text.Foreground = Palette.Amber;
        panel.Children.Add(text);

        if (status.IsStale && !confirming)
        {
            var clear = new Button { Content = "Clear its placeholder…" };
            clear.Click += (_, _) => { confirming = true; Draw(); };
            panel.Children.Add(clear);
        }
        else if (status.IsStale)
        {
            panel.Children.Add(new TextBlock { Text = question, TextWrapping = TextWrapping.Wrap });
            var yes = new Button { Content = "Clear it", Classes = { "accent" }, Margin = new Thickness(0, 0, 8, 0) };
            var id = record.Id;
            yes.Click += (_, _) => { confirming = false; Clear?.Invoke(id); };
            var no = new Button { Content = "Keep it" };
            no.Click += (_, _) => { confirming = false; Draw(); };
            panel.Children.Add(new WrapPanel { Children = { yes, no } });
        }
        IsVisible = true;
    }
}
