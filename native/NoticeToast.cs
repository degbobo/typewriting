using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Typewriter;

// An unscaled overlay: notices never change the page's size or take focus.
public sealed class NoticeToast : Border
{
    readonly TextBlock message = new() { FontSize = 13, LineHeight = 16, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock icon = new() { Text = "⚠", FontFamily = new FontFamily("Segoe UI Symbol"), FontSize = 22, VerticalAlignment = VerticalAlignment.Center };
    readonly DispatcherTimer timer;
    string? lastMessage;

    public NoticeToast(TimeSpan? duration = null)
    {
        Visibility = Visibility.Collapsed;
        HorizontalAlignment = HorizontalAlignment.Center; VerticalAlignment = VerticalAlignment.Bottom;
        Margin = new Thickness(12, 0, 12, 12); Padding = new Thickness(12, 8, 10, 8);
        MaxWidth = 560; CornerRadius = new CornerRadius(4); BorderThickness = new Thickness(1);
        message.FontFamily = new FontFamily("Segoe UI");
        message.Foreground = icon.Foreground = new SolidColorBrush(Color.FromRgb(111, 40, 35));
        var content = new Grid();
        content.ColumnDefinitions.Add(new() { Width = new GridLength(32) });
        content.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        content.ColumnDefinitions.Add(new() { Width = new GridLength(28) });
        content.Children.Add(icon); Grid.SetColumn(message, 1); content.Children.Add(message);
        var close = new Button { Content = "×", FontSize = 18, Width = 22, Height = 24,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = message.Foreground,
            Padding = new Thickness(0), Margin = new Thickness(6, 0, 0, 0), Focusable = false, IsTabStop = false,
            VerticalAlignment = VerticalAlignment.Center, ToolTip = "Dismiss warning" };
        AutomationProperties.SetName(close, "Dismiss notification");
        close.Click += (_, _) => Dismiss(); Grid.SetColumn(close, 2); content.Children.Add(close); Child = content;
        AutomationProperties.SetLiveSetting(this, AutomationLiveSetting.Polite);
        timer = new DispatcherTimer { Interval = duration ?? TimeSpan.FromSeconds(3.3) };
        timer.Tick += (_, _) => Dismiss();
        MouseEnter += (_, _) => timer.Stop();
        MouseLeave += (_, _) => { if (Visibility == Visibility.Visible) timer.Start(); };
        Unloaded += (_, _) => timer.Stop();
    }

    public void SetViewport(Size size)
    {
        MaxWidth = Math.Max(1, Math.Min(560, size.Width - 24));
        MaxHeight = Math.Max(1, Math.Min(size.Height, SystemParameters.WorkArea.Height) * .1);
        double verticalPadding = MaxHeight < 52 ? 2 : 8;
        Padding = new Thickness(12, verticalPadding, 10, verticalPadding);
    }

    public void Show(string summary, bool error = false, string? details = null)
    {
        // A recurring failure must not keep extending the notification forever.
        if (lastMessage == summary) return;
        lastMessage = message.Text = summary;
        Background = new SolidColorBrush(error ? Color.FromRgb(249, 228, 223) : Color.FromRgb(238, 232, 220));
        BorderBrush = new SolidColorBrush(error ? Color.FromRgb(196, 128, 115) : Color.FromRgb(182, 165, 140));
        ToolTip = string.IsNullOrWhiteSpace(details) ? null : new TextBlock { Text = details, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 };
        AutomationProperties.SetName(this, summary);
        AutomationProperties.SetHelpText(this, details ?? summary);
        Visibility = Visibility.Visible;
        timer.Stop(); if (!IsMouseOver) timer.Start();
    }

    public void Dismiss() { timer.Stop(); Visibility = Visibility.Collapsed; }
    public void Clear(string? summary = null)
    {
        if (summary is not null && lastMessage != summary) return;
        Dismiss(); lastMessage = null;
    }
}
