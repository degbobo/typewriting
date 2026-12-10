using System.IO;

namespace Typewriter;

public static class FirstLaunch
{
    // Existing installations keep their settings and recovery instead of seeing onboarding.
    public static bool ShowSample(string directory)
    {
        try
        {
            var marker = Path.Combine(directory, "first-launch-complete");
            if (File.Exists(marker)) return false;
            bool existing = new[] { "recovery.json", "appearance.json", "pages.json" }
                .Any(name => File.Exists(Path.Combine(directory, name)));
            Directory.CreateDirectory(directory);
            using (File.Create(marker)) { }
            return !existing;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }
}
