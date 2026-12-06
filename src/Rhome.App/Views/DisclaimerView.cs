using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;

namespace Rhome.App.Views;

/// <summary>
/// The first-launch disclaimer (issue #54, docs/SCOPE.md "Safety and principles"): shown once, before setup, until
/// the user taps "I understand". Settings shows the same text again.
/// </summary>
public sealed class DisclaimerView : UserControl
{
    /// <summary>Raised when the user acknowledged it.</summary>
    public event Action? Accepted;

    public DisclaimerView()
    {
        var accept = new Button { Content = Disclaimer.Accept, Classes = { "accent" }, Margin = new Thickness(0, 8, 0, 0) };
        accept.Click += (_, _) => Accepted?.Invoke();

        var body = new StackPanel { Spacing = 12 };
        body.Children.Add(new TextBlock { Text = Disclaimer.Title, FontSize = 24, FontWeight = FontWeight.SemiBold });
        foreach (var paragraph in Disclaimer.Paragraphs)
            body.Children.Add(new TextBlock { Text = paragraph, TextWrapping = TextWrapping.Wrap });
        body.Children.Add(accept);

        var card = new Border
        {
            MaxWidth = 720,
            Margin = new Thickness(16),
            Padding = new Thickness(24),
            CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(1),
            BorderBrush = Palette.CardBorder,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new ScrollViewer { Content = body },
        };
        card[!Border.BackgroundProperty] = new DynamicResourceExtension("RhomeCard");
        Content = card;
    }
}
