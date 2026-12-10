using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Typewriter;

static class NoticeTests
{
    static void Pump(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var stop = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        stop.Tick += (_, _) => { stop.Stop(); frame.Continue = false; };
        stop.Start(); Dispatcher.PushFrame(frame);
    }

    public static void LayoutAndDismissal()
    {
        var toast = new NoticeToast(TimeSpan.FromMilliseconds(60));
        var root = new Grid(); root.Children.Add(toast);
        foreach (var size in new[] { new Size(320, 400), new Size(483, 720), new Size(1920, 1080) })
        foreach (var summary in new[] { "Recovery unavailable. Save your draft.", "Draft kept; undo reset. Save a copy.", "Recovery failed. Save your draft.", "Settings could not be saved.", "Save failed. Your draft is still open.", "Could not close safely. Save your draft.", "Could not open the file.", "No matching text found.", "Draft recovered. Save when ready." })
        {
            toast.Clear(); toast.SetViewport(size); toast.Show(summary, true, new string('x', 2000));
            root.Measure(size); root.Arrange(new Rect(size)); root.UpdateLayout();
            if (toast.ActualHeight > size.Height * .1 + .1) throw new Exception("Warning is more than a tenth of the viewport");
            var grid = (Grid)toast.Child;
            var text = grid.Children.OfType<TextBlock>().Single(t => t.Text == summary);
            var naturalText = new TextBlock { Text = summary, FontFamily = text.FontFamily, FontSize = text.FontSize, LineHeight = text.LineHeight, TextWrapping = TextWrapping.Wrap };
            naturalText.Measure(new Size(text.ActualWidth, double.PositiveInfinity));
            if (text.FontSize < 13 || naturalText.DesiredSize.Height > text.ActualHeight + .1) throw new Exception($"Warning text clipped at {size}: {summary}");
            if (toast.TranslatePoint(new Point(0, toast.ActualHeight), root).Y < size.Height - 13) throw new Exception("Warning is not at the bottom");
        }
        toast.Clear(); toast.Show("Recovery failed. Save your draft.", true);
        Pump(40); toast.Show("Recovery failed. Save your draft.", true); Pump(40);
        if (toast.Visibility != Visibility.Collapsed) throw new Exception("Identical warnings prolonged the timeout");
        toast.Show("Recovery failed. Save your draft.", true);
        if (toast.Visibility != Visibility.Collapsed) throw new Exception("Dismissed warning resurfaced without a new failure");
        toast.Clear(); toast.Show("Draft recovered. Save when ready.");
        var close = ((Grid)toast.Child).Children.OfType<Button>().Single();
        close.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (toast.Visibility != Visibility.Collapsed) throw new Exception("Close button did not dismiss the warning");
    }
}
