using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.IO;
using System.Windows.Documents;
using System.Reflection;
using Typewriter;

static class PaginationTests
{
    static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }

    static (BookEditor editor, PagedEditorSurface pages, ScrollViewer scroll) Create(string text)
    {
        var editor = new BookEditor { Text = text, Background = Brushes.White, AcceptsReturn = true, AcceptsTab = true };
        TextOptions.SetTextFormattingMode(editor, TextFormattingMode.Ideal);
        editor.SetTypography(MainWindow.BookFont("Old Standard TT"), ReferencePage.FontSize, ReferencePage.LineHeight / ReferencePage.FontSize, true, false);
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, CanContentScroll = false };
        var pages = new PagedEditorSurface(editor) { ScrollHost = scroll, LayoutTransform = new ScaleTransform(483.0 / 727, 483.0 / 727) };
        scroll.Content = pages;
        pages.Configure(727, ReferencePage.LineHeight, false, MainWindow.BookFont("Old Standard TT"), 18.35);
        pages.SetHeading("PAGINATION CHECK", "1");
        scroll.Measure(new Size(483, 720)); scroll.Arrange(new Rect(0, 0, 483, 720)); scroll.UpdateLayout();
        editor.IsUndoEnabled = false; editor.IsUndoEnabled = true;
        return (editor, pages, scroll);
    }

    static void VisibleCaret(PagedEditorSurface pages, ScrollViewer scroll)
    {
        pages.RevealCaret();
        var bounds = pages.TransformToAncestor(scroll).TransformBounds(pages.CaretBounds());
        Assert(bounds.Top >= -.1 && bounds.Bottom <= scroll.ActualHeight + .1, $"Caret outside viewport: {bounds}; offset {scroll.VerticalOffset}");
    }

    public static void Editing()
    {
        string original = string.Join("\r\n", Enumerable.Range(1, 41).Select(i => $"Line {i} — editable text."));
        var buffer = new RawTextBuffer(original);
        var (editor, pages, scroll) = Create(buffer.Normalized);
        editor.PlainTextChanged += (action, changes) => buffer.Update(editor.Text, action, plainChanges: changes);
        Assert(pages.PageCount == 1, "41 lines must fit on one page");
        editor.Select(editor.Text.Length, 0);
        using (editor.DeclareChangeBlock()) editor.CaretPosition = editor.Selection.Start.InsertParagraphBreak();
        VisibleCaret(pages, scroll);
        Assert(pages.PageCount == 2 && pages.ActivePage == 1, "Enter at the end did not create and activate page 2");
        Assert(buffer.Raw == original + "\r\n", "Page break changed the text or line endings");
        editor.Undo(); VisibleCaret(pages, scroll);
        Assert(pages.PageCount == 1 && buffer.Raw == original, "Undo did not remove the empty page and restore the original");
        editor.Redo(); VisibleCaret(pages, scroll);
        Assert(pages.PageCount == 2 && buffer.Raw == original + "\r\n", "Redo did not restore the second page");
        editor.Select(editor.Text.Length, 0); editor.SelectedText = new string('\n', 82) + "After blank pages.";
        VisibleCaret(pages, scroll);
        Assert(pages.PageCount == 4 && pages.ActivePage == 3, "Blank lines did not flow across sheets");
        string before = buffer.Raw;
        int start = editor.GetCharacterIndexFromLineIndex(39);
        editor.Select(start, editor.Text.Length - start); VisibleCaret(pages, scroll);
        Assert(editor.SelectedText == editor.Text[start..], "Selection across page breaks changed copied text");
        editor.SelectedText = "Replacement"; VisibleCaret(pages, scroll);
        Assert(pages.PageCount == 1 && pages.ActivePage == 0, "Deleting across page breaks left stale pages");
        editor.Undo(); VisibleCaret(pages, scroll);
        Assert(buffer.Raw == before && pages.PageCount == 4, "Undo of cross-page deletion lost text or pages");
        editor.Redo(); VisibleCaret(pages, scroll);
        Assert(pages.PageCount == 1, "Redo did not remove the pages again");
        Assert(TextDocument.Decode(new TextDocument { Text = buffer.Raw }.Encode()).Text == buffer.Raw, "Saving added pagination characters");

        var prose = Create(string.Join(" ", Enumerable.Repeat("Words that wrap naturally onto the next line and continue onto the next page.", 120)));
        int initialPages = prose.pages.PageCount;
        Assert(initialPages > 1, "A long paragraph did not wrap across pages");
        string unchanged = prose.editor.Text;
        prose.editor.Select(unchanged.Length, 0); VisibleCaret(prose.pages, prose.scroll);
        prose.editor.SetTypography(MainWindow.BookFont("Georgia"), 26, 1.6, true, false);
        prose.pages.Configure(727, 26 * 1.6, false, MainWindow.BookFont("Georgia"), 20);
        VisibleCaret(prose.pages, prose.scroll);
        Assert(prose.pages.PageCount > initialPages && prose.editor.Text == unchanged, "Typography did not reflow the pages without changing text");
    }

    public static void Navigation()
    {
        var (editor, pages, scroll) = Create(string.Join("\n", Enumerable.Range(1, 100).Select(i => $"Line {i} with gyp descenders.")));
        var hitTest = typeof(PagedEditorSurface).GetMethod("PositionAt", BindingFlags.Instance | BindingFlags.NonPublic)!;
        foreach (int line in new[] { 0, 40, 41, 81, 82, 99, 41, 0 })
        {
            int index = editor.GetCharacterIndexFromLineIndex(line);
            var rect = editor.GetRectFromCharacterIndex(index);
            int page = line / 41;
            var point = new Point(pages.BodyLeft + rect.Left + .1, pages.PageTop(page) + pages.BodyTop + rect.Top - page * pages.TextPageHeight + rect.Height / 2);
            var position = (TextPointer)hitTest.Invoke(pages, [point])!;
            editor.CaretPosition = position;
            Assert(editor.CaretIndex == index, $"Click on line {line + 1} selected offset {editor.CaretIndex}, expected {index}");
            VisibleCaret(pages, scroll);
            Assert(pages.ActivePage == page, "Click activated the wrong page");
        }
        editor.SetTypography(new FontFamily("Consolas"), 15, 1.35, false, true);
        pages.Configure(1040, 20.25, true, new FontFamily("Georgia"), 18.35);
        editor.Select(editor.Text.Length, 0); editor.SelectedText = new string('x', 250);
        VisibleCaret(pages, scroll);
        Assert(editor.HorizontalOffset > 0, "Source caret did not scroll horizontally");
        Assert(editor.CaretPosition.GetCharacterRect(LogicalDirection.Forward).Right < pages.BodyWidth, "Source caret remains beyond the right edge");
        editor.Select(0, 0); VisibleCaret(pages, scroll);
        Assert(pages.ActivePage == 0 && scroll.VerticalOffset == 0 && editor.HorizontalOffset == 0, $"Returning to the start did not reset scrolling: page {pages.ActivePage}, vertical {scroll.VerticalOffset}, horizontal {editor.HorizontalOffset}");
    }

    static void Layout(PagedEditorSurface pages)
    {
        pages.Measure(new Size(pages.PaperWidth, double.PositiveInfinity));
        pages.Arrange(new Rect(new Point(), pages.DesiredSize)); pages.UpdateLayout();
    }

    static void SavePreview(PagedEditorSurface pages, string name, int height)
    {
        var bitmap = new RenderTargetBitmap(727, height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(pages);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory("output/pagination"); using var stream = File.Create("output/pagination/" + name); encoder.Save(stream);
    }

    public static void Measurements()
    {
        foreach (int lines in new[] { 1, 41, 42, 82, 100 })
        {
            var editor = new BookEditor { Text = string.Join("\n", Enumerable.Range(1, lines).Select(i => $"Line {i}")), Background = Brushes.White };
            editor.SetTypography(MainWindow.BookFont("Old Standard TT"), ReferencePage.FontSize, ReferencePage.LineHeight / ReferencePage.FontSize, true, false);
            var pages = new PagedEditorSurface(editor);
            pages.Configure(ReferencePage.Width, ReferencePage.LineHeight, false, MainWindow.BookFont("Old Standard TT"), 18.35);
            pages.SetHeading("PAGINATION CHECK", "1"); Layout(pages);
            int expected = (int)Math.Ceiling(lines / 41.0);
            if (pages.PageCount != expected) throw new Exception($"{lines} lines should have {expected} pages, got {pages.PageCount}; extent {editor.ExtentHeight}, desired {editor.DesiredSize}, actual {editor.RenderSize}");
            string original = editor.Text;
            editor.Select(editor.Text.Length, 0); pages.RevealCaret();
            if (pages.ActivePage != expected - 1) throw new Exception("Caret did not move to the last page");
            if (editor.Text != original) throw new Exception("Pagination inserted text");
            if (lines == 82)
                SavePreview(pages, "two-pages.png", 2190);
        }
        // Render wrapped prose with the caret on a later sheet, exercising the
        // visual slices that precede the sheet containing the native editor.
        var prose = new BookEditor { Text = string.Join(" ", Enumerable.Repeat("Words that wrap naturally onto the next line and continue onto the next page.", 120)), Background = Brushes.White };
        prose.SetTypography(MainWindow.BookFont("Old Standard TT"), ReferencePage.FontSize, ReferencePage.LineHeight / ReferencePage.FontSize, true, false);
        var stack = new PagedEditorSurface(prose);
        stack.Configure(727, ReferencePage.LineHeight, false, MainWindow.BookFont("Old Standard TT"), 18.35);
        stack.SetHeading("CONTINUOUS TEXT", "1"); Layout(stack);
        prose.Select(prose.Text.Length, 0); stack.RevealCaret();
        SavePreview(stack, "wrapped-pages.png", 2190);
    }
}
