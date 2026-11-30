using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BearDoIP.Core;

namespace BearDoIP.Views;

/// <summary>Called by the main window every time a screen becomes visible or the connection changes.</summary>
public interface IFeatureView
{
    void OnShown();
}

/// <summary>Screen for levels not implemented yet: shows what the function will do and what it needs.</summary>
public sealed class PlaceholderView : UserControl
{
    public PlaceholderView(Feature f)
    {
        var mid = (Brush)Application.Current.FindResource("TextMid");
        var accent = (Brush)Application.Current.FindResource(f.Level == AccessLevel.Nivel3 ? "Danger" : "Amber");

        var stack = new StackPanel { MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left };
        stack.Children.Add(new TextBlock { Text = f.Glyph + "  " + f.Title, Style = (Style)Application.Current.FindResource("H1") });

        var badge = new Border
        {
            Background = accent,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 4, 10, 4),
            Margin = new Thickness(0, 10, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = new TextBlock
            {
                Text = f.Level == AccessLevel.Nivel3
                    ? "NIVEL 3 · blocat — necesită autorizare OEM"
                    : $"NIVEL {(int)f.Level} · în pregătire",
                Foreground = new SolidColorBrush(Color.FromRgb(0x0E, 0x11, 0x16)),
                FontWeight = FontWeights.SemiBold,
            },
        };
        stack.Children.Add(badge);

        stack.Children.Add(new TextBlock
        {
            Text = f.Description,
            FontSize = 15,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 18, 0, 0),
        });

        if (f.Requirements.Length > 0)
        {
            stack.Children.Add(new TextBlock
            {
                Text = "CE TREBUIE PENTRU ACTIVARE",
                Style = (Style)Application.Current.FindResource("Caption"),
                Margin = new Thickness(0, 24, 0, 8),
            });
            foreach (var r in f.Requirements)
                stack.Children.Add(new TextBlock
                {
                    Text = "•  " + r,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 6),
                    FontSize = 13.5,
                });
        }

        stack.Children.Add(new TextBlock
        {
            Text = "Structura aplicației (meniu, sesiune, motor de proceduri, interfața de securitate) este deja " +
                   "pregătită pentru această funcție; ecranul se activează când nivelul respectiv este implementat.",
            Foreground = mid,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 22, 0, 0),
        });

        Content = new Border { Style = (Style)Application.Current.FindResource("Card"), Child = stack, VerticalAlignment = VerticalAlignment.Top };
    }
}
