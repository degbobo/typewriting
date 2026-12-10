using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Typewriter;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var startupClock = Stopwatch.StartNew();
        var application = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        try
        {
            var data = Environment.GetEnvironmentVariable("TYPEWRITER_DATA_DIR") ??
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Typewriter");
            string instanceKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(data).ToUpperInvariant())));
            using var instance = new Mutex(false, "Local\\Typewriter-" + instanceKey);
            bool ownsInstance = false;
            if (!args.Contains("--render-preview"))
            {
                try { ownsInstance = instance.WaitOne(0); } catch (AbandonedMutexException) { ownsInstance = true; }
                if (!ownsInstance) { MessageBox.Show("Typewriter is already open. Switch to its window to continue writing.", "Typewriter", MessageBoxButton.OK, MessageBoxImage.Information); return 0; }
            }
            var window = new MainWindow(data, preview: args.Contains("--render-preview"));
            if (args.Contains("--render-preview"))
            {
                int index = Array.IndexOf(args, "--render-preview");
                var output = args[index + 1];
                int Dimension(string option, int fallback)
                {
                    int at = Array.IndexOf(args, option);
                    return at >= 0 && at + 1 < args.Length && int.TryParse(args[at + 1], out int value) ? Math.Clamp(value, 500, 2400) : fallback;
                }
                int width = Dimension("--preview-width", 1120), height = Dimension("--preview-height", 820);
                if (args.Contains("--with-controls")) window.SetPageOnly(false);
                var content = (FrameworkElement)window.Content;
                content.Measure(new Size(width, height)); content.Arrange(new Rect(0, 0, width, height)); content.UpdateLayout();
                var image = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); image.Render(content);
                var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image));
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
                using var stream = File.Create(output); encoder.Save(stream);
                return 0;
            }
            window.ContentRendered += (_, _) =>
            {
                if (!args.Contains("--diagnostics")) return;
                Directory.CreateDirectory(data);
                var process = Process.GetCurrentProcess(); process.Refresh();
                File.WriteAllText(Path.Combine(data, "startup.json"), JsonSerializer.Serialize(new
                {
                    firstContentRenderedMs = startupClock.Elapsed.TotalMilliseconds,
                    workingSetMiB = process.WorkingSet64 / 1048576.0,
                    privateMemoryMiB = process.PrivateMemorySize64 / 1048576.0,
                    processId = process.Id,
                    runtime = Environment.Version.ToString(),
                    measuredAt = DateTimeOffset.Now,
                    note = "Single development-machine launch, measured from managed entry point; not a cold-boot or cross-machine guarantee."
                }, new JsonSerializerOptions { WriteIndented = true }));
            };
            try { application.Run(window); }
            finally { if (ownsInstance) instance.ReleaseMutex(); }
            return 0;
        }
        catch (Exception error)
        {
            if (args.Contains("--render-preview")) { Console.Error.WriteLine(error); return 1; }
            MessageBox.Show(error.Message, "Typewriter could not start", MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
    }
}
