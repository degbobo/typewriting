using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Typewriter;

static class BookPaper
{
    // Soft vintage brown with a quiet, fixed paper grain, used only around
    // the white writing page. Created once; no per-keystroke texture work.
    public static Brush CreateSurround()
    {
        const int size = 192;
        var pixels = new byte[size * size * 4]; var random = new Random(1929);
        for (int i = 0; i < pixels.Length; i += 4)
        {
            int grain = random.Next(-2, 3);
            pixels[i] = (byte)(150 + grain); pixels[i + 1] = (byte)(178 + grain);
            pixels[i + 2] = (byte)(200 + grain); pixels[i + 3] = 255;
        }
        var bitmap = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, pixels, size * 4); bitmap.Freeze();
        var brush = new ImageBrush(bitmap) { TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, size, size), Stretch = Stretch.None };
        brush.Freeze(); return brush;
    }
}
