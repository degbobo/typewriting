using Typewriter;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

static class Tests
{
    static int passed, failed;
    static readonly string Root = Path.GetFullPath("test-results/native");
    public sealed class KeyboardTestSource : PresentationSource
    {
        public override Visual RootVisual { get; set; } = new DrawingVisual();
        public override bool IsDisposed => false;
        protected override CompositionTarget GetCompositionTargetCore() => null!;
    }
    static void Equal<T>(T actual, T expected) { if (!Equals(actual, expected)) throw new Exception($"Expected {System.Text.Json.JsonSerializer.Serialize(expected)}, got {System.Text.Json.JsonSerializer.Serialize(actual)}"); }
    static void Assert(bool value, string message) { if (!value) throw new Exception(message); }
    static void Test(string name, Action action) { if (Environment.GetEnvironmentVariable("TYPEWRITER_TEST_FILTER") is string filter && !name.Contains(filter, StringComparison.OrdinalIgnoreCase)) return; try { action(); passed++; Console.WriteLine("PASS " + name); } catch (Exception error) { failed++; Console.WriteLine("FAIL " + name + ": " + error); } }
    static string DirectoryForTest() { var path = Path.Combine(Root, Guid.NewGuid().ToString("N")); Directory.CreateDirectory(path); return path; }
    static void Layout(Control box)
    {
        box.BeginInit(); box.EndInit(); box.ApplyTemplate();
        box.Measure(new Size(570, 600)); box.Arrange(new Rect(0, 0, 570, 600)); box.UpdateLayout();
    }
    static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++) {
            var child = VisualTreeHelper.GetChild(parent, i); if (child is T item) yield return item;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }
    static void Render(FrameworkElement content, string name, int width, int height)
    {
        content.Measure(new Size(width, height)); content.Arrange(new Rect(0, 0, width, height)); content.UpdateLayout();
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(content);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory("output/textbook-revision");
        using var stream = File.Create("output/textbook-revision/" + name + ".png"); encoder.Save(stream);
    }

    [STAThread]
    static int Main()
    {
        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Test("First launch shows the sample once and later launches are blank", () => {
            var directory = DirectoryForTest();
            var first = new MainWindow(directory);
            Render((FrameworkElement)first.Content, "first-startup", 483, 720);
            Equal(Descendants<BookEditor>((DependencyObject)first.Content).Single().Text.Replace("\r\n", "\n"), MainWindow.SampleText.Replace("\r\n", "\n"));
            var second = new MainWindow(directory);
            Render((FrameworkElement)second.Content, "blank-startup", 483, 720);
            Equal(Descendants<BookEditor>((DependencyObject)second.Content).Single().Text, "");
        });
        Test("Existing recovery takes priority on first launch", () => {
            var directory = DirectoryForTest();
            new RecoveryStore(directory).Write(new TextDocument { Text = "Unsaved draft" }).GetAwaiter().GetResult();
            var window = new MainWindow(directory);
            Render((FrameworkElement)window.Content, "recovery-startup", 483, 720);
            Equal(Descendants<BookEditor>((DependencyObject)window.Content).Single().Text, "Unsaved draft");
            Assert(!FirstLaunch.ShowSample(directory), "Existing installations should not show the sample later");
        });
        Test("Typewriter recordings load with attacks and full tails", () => {
            var soundType = typeof(MainWindow).Assembly.GetType("Typewriter.TypewriterSound")!;
            var read = soundType.GetMethod("ReadWave", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
            foreach (var name in Enumerable.Range(1, 20).Select(i => $"hermes_key_{i:00}.wav").Concat(["hermes_space.wav", "hermes_mechanism.wav", "carriage.wav"]))
            {
                var samples = (float[])read.Invoke(null, [name, name != "return.wav"])!;
                Assert(samples.Length > 4800, name + " lost its natural tail");
                Assert(samples.Take(2400).Any(s => Math.Abs(s) > .01), name + " has no audible attack");
                Assert(samples.All(float.IsFinite), name + " contains invalid samples");
            }
        });
        Test("Typewriter strikes vary without immediate repeats", () => {
            var type = typeof(MainWindow).Assembly.GetType("Typewriter.TypewriterSound")!;
            using var sound = (IDisposable)Activator.CreateInstance(type, nonPublic: true)!;
            var play = type.GetMethod("PlayKey")!;
            var last = type.GetField("lastKey", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            var heard = new HashSet<int>();
            int previous = -1;
            for (int i = 0; i < 100; i++) {
                play.Invoke(sound, [0.5]);
                int chosen = (int)last.GetValue(sound)!;
                Assert(chosen != previous, "Consecutive strikes repeated the same recording");
                heard.Add(chosen); previous = chosen;
            }
            Assert(heard.Count >= 10, "The selection did not use enough distinct strikes");
        });
        Test("Ctrl+D is available and Escape leaves controls unchanged", () => {
            var window = new MainWindow(DirectoryForTest(), preview: true);
            // Keep the normal Closing handler in its busy state so attempted
            // closes can be observed without closing the test window or dialogs.
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            typeof(MainWindow).GetField("busy", flags)!.SetValue(window, true);
            int closeRequests = 0;
            window.Closing += (_, args) => { Assert(args.Cancel, "Close bypassed the normal closing guard"); closeRequests++; };
            void Escape(int time) => window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, new KeyboardTestSource(), time, Key.Escape)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            bool ControlsVisible() => ((Grid)window.Content).RowDefinitions[0].Height.Value > 0;
            Assert(!ControlsVisible(), "Controls should start hidden");
            Escape(1000); Escape(1100); Equal(closeRequests, 0); Assert(!ControlsVisible(), "Escape changed control visibility");
            var binding = window.InputBindings.OfType<KeyBinding>().Single(b => b.Key == Key.D && b.Modifiers == ModifierKeys.Control);
            var command = (RoutedCommand)binding.Command;
            Render((FrameworkElement)window.Content, "close-shortcut", 483, 720);
            var editor = Descendants<BookEditor>((DependencyObject)window.Content).Single();
            Assert(command.CanExecute(null, editor), "Ctrl+D is unavailable from the editor");
            command.Execute(null, editor); Equal(closeRequests, 0);
            Escape(1300); Equal(closeRequests, 0); Assert(!ControlsVisible(), "Escape changed control visibility after a busy close");
        });
        Test("Untitled documents begin with a blank page header", () => {
            var directory = DirectoryForTest();
            FirstLaunch.ShowSample(directory);
            var window = new MainWindow(directory);
            var pages = (PagedEditorSurface)typeof(MainWindow).GetField("pages", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(window)!;
            var title = typeof(PagedEditorSurface).GetField("title", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            Equal((string)title.GetValue(pages)!, "");
            Equal(new TextDocument().PageHeader, "");
            var documentField = typeof(MainWindow).GetField("document", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            documentField.SetValue(window, new TextDocument { PageHeader = null });
            typeof(MainWindow).GetMethod("UpdateTitle", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly)!.Invoke(window, null);
            Equal((string)title.GetValue(pages)!, "");
        });
        Test("Pagination measurements", PaginationTests.Measurements);
        Test("Pagination editing, selection, reflow and undo preserve plain text", PaginationTests.Editing);
        Test("Pagination hit testing and source scrolling follow the native caret", PaginationTests.Navigation);
        Test("Native paragraph commands preserve text and line endings", EditorRegressionTests.ParagraphCommands);
        Test("Repeated Enter, typing, Backspace, undo and redo retain the draft", EditorRegressionTests.NewlineBurst);
        Test("Mixed native editing, multiline paste, undo, redo and saving retain the draft", EditorRegressionTests.MixedEditing);
        Test("Warnings fit compact windows and dismiss without recurring", NoticeTests.LayoutAndDismissal);
        Test("Indentation is editable text and Enter never adds an indent", EditorRegressionTests.ManualIndentation);
        Test("Tab inserts configurable spaces on new lines and preserves undo and line endings", TabTests.Editing);
        Test("Settings window saves typed values and keeps its labels", () => {
            var owner = new Window(); owner.Show(); var values = new Dictionary<string, string> {
                ["File name"] = "Draft.txt", ["Page header"] = "A HEADER", ["Display page number"] = "true", ["Source text"] = "false", ["Show text cursor"] = "true",
                ["Text size"] = "18", ["Line spacing"] = "1.3", ["Text width"] = "550", ["Tab size (spaces)"] = "8", ["Typewriter sound"] = "0.45", ["Justify paragraphs"] = "true" };
            Dictionary<string, string>? saved = null;
            var settings = new SettingsWindow(owner, values, "Georgia", (result, font) => { saved = result; Equal(font, "Georgia"); });
            Render((FrameworkElement)settings.Content, "settings-window", 600, 690);
            typeof(SettingsWindow).GetMethod("SaveValues", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(settings, null);
            Assert(saved is not null, "Settings were not saved");
            foreach (var pair in values) Equal(saved![pair.Key], pair.Value);
            owner.Close();
        });
        Test("Settings values stay editable after complete deletion", () => {
            var owner = new Window(); owner.Show();
            var values = new Dictionary<string, string> {
                ["File name"] = "Draft.txt", ["Page header"] = "HEADER", ["Display page number"] = "true", ["Source text"] = "false", ["Show text cursor"] = "true",
                ["Text size"] = "18", ["Line spacing"] = "1.3", ["Text width"] = "550", ["Tab size (spaces)"] = "8", ["Typewriter sound"] = "0.45", ["Justify paragraphs"] = "true" };
            Dictionary<string, string>? saved = null;
            var settings = new SettingsWindow(owner, values, "Georgia", (result, _) => saved = result);
            settings.Show(); settings.UpdateLayout();
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var sheet = (RichTextBox)typeof(SettingsWindow).GetField("sheet", flags)!.GetValue(settings)!;
            var paragraph = sheet.Document.Blocks.OfType<System.Windows.Documents.Paragraph>().First(p => new System.Windows.Documents.TextRange(p.ContentStart, p.ContentEnd).Text.StartsWith("Page header:"));
            var label = (System.Windows.Documents.Run)paragraph.Inlines.FirstInline;
            var canEdit = typeof(SettingsWindow).GetMethod("CanEditSelection", flags)!;
            sheet.Selection.Select(label.ContentEnd, paragraph.ContentEnd);
            Assert((bool)canEdit.Invoke(settings, null)!, "Value including the space after the colon should be editable");
            sheet.Selection.Text = "";
            Assert((bool)canEdit.Invoke(settings, null)!, "Empty value became locked");
            sheet.Selection.Text = "New heading";
            Equal(new System.Windows.Documents.TextRange(paragraph.ContentStart, paragraph.ContentEnd).Text, "Page header:New heading");
            typeof(SettingsWindow).GetMethod("SaveValues", flags)!.Invoke(settings, null);
            Equal(saved!["Page header"], "New heading");
            sheet.CaretPosition = paragraph.ContentStart.GetPositionAtOffset(2)!;
            Assert(!(bool)canEdit.Invoke(settings, null)!, "Label became editable");
            settings.Close(); owner.Close();
        });
        Test("Typeface previews wrap and apply only when saved", () => {
            var owner = new Window(); owner.Show();
            var values = new Dictionary<string, string> {
                ["File name"] = "Draft.txt", ["Page header"] = "", ["Display page number"] = "true", ["Source text"] = "false", ["Show text cursor"] = "true",
                ["Text size"] = "18", ["Line spacing"] = "1.3", ["Text width"] = "550", ["Tab size (spaces)"] = "8", ["Typewriter sound"] = "0.45", ["Justify paragraphs"] = "true" };
            string? savedFont = null;
            var settings = new SettingsWindow(owner, values, Appearance.Typefaces[0], (_, font) => savedFont = font);
            settings.Show(); settings.UpdateLayout();
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var preview = (System.Windows.Documents.Run)typeof(SettingsWindow).GetField("fontName", flags)!.GetValue(settings)!;
            var sheet = (RichTextBox)typeof(SettingsWindow).GetField("sheet", flags)!.GetValue(settings)!;
            sheet.CaretPosition = preview.ContentStart.GetPositionAtOffset(1)!;
            var handle = typeof(SettingsWindow).GetMethod("HandleFontKey", flags)!;
            Assert((bool)handle.Invoke(settings, [Key.S, ModifierKeys.None])!, "S in the font did not cycle");
            Equal(preview.Text, Appearance.Typefaces[1]);
            Assert((bool)handle.Invoke(settings, [Key.W, ModifierKeys.None])!, "W in the font did not cycle");
            Equal(preview.Text, Appearance.Typefaces[0]);
            Assert(!(bool)handle.Invoke(settings, [Key.S, ModifierKeys.Control])!, "Ctrl+S must remain the save shortcut");
            sheet.CaretPosition = sheet.Document.ContentStart;
            Assert(!(bool)handle.Invoke(settings, [Key.S, ModifierKeys.None])!, "Typing outside the font must remain editable");
            var cycle = typeof(SettingsWindow).GetMethod("CycleFont", flags)!;
            cycle.Invoke(settings, [-1]);
            Equal(preview.Text, Appearance.Typefaces[^1]);
            Equal(preview.FontFamily.Source, MainWindow.BookFont(preview.Text).Source);
            Assert(savedFont is null, "Preview applied before saving");
            cycle.Invoke(settings, [1]); Equal(preview.Text, Appearance.Typefaces[0]);
            cycle.Invoke(settings, [1]);
            typeof(SettingsWindow).GetMethod("SaveValues", flags)!.Invoke(settings, null);
            Equal(savedFont!, Appearance.Typefaces[1]);
            Equal(settings.FontFamily.Source, MainWindow.BookFont(savedFont!).Source);
            owner.Close();
        });
        Test("Tab size settings persist and remain available in source mode", () => {
            var directory = DirectoryForTest();
            var window = new MainWindow(directory, preview: true); var content = (FrameworkElement)window.Content;
            window.SetPageOnly(false);
            typeof(MainWindow).GetMethod("ToggleAppearance", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(window, null);
            Render(content, "tab-settings-initial", 1120, 820);
            Render(content, "tab-settings", 1120, 820);
            var slider = Descendants<Slider>(content).Single(s => s.Name == "TabSize");
            var editor = Descendants<BookEditor>(content).Single();
            Equal(slider.Value, 8.0); Equal(editor.TabSize, 8);
            string original = editor.Text;
            editor.Select(0, 0); TabTests.PressTab(editor);
            Equal(editor.Text, new string(' ', 8) + original);
            slider.Value = 4; Equal(editor.TabSize, 4);
            editor.Undo(); Equal(editor.Text, original);
            var source = Descendants<CheckBox>(content).Single(c => Equals(c.Content, "Source text"));
            source.IsChecked = true;
            Assert(slider.IsEnabled, "Tab size became disabled in source mode");
            editor.Select(0, 0); TabTests.PressTab(editor); Equal(editor.Text, new string(' ', 4) + original);
            editor.Undo(); Equal(editor.Text, original);
            var save = (Task)typeof(MainWindow).GetMethod("SaveAppearance", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(window, null)!;
            save.GetAwaiter().GetResult();
            Equal(Appearance.Read(File.ReadAllText(Path.Combine(directory, "appearance.json"))).TabSize, 4);
            var reopened = new MainWindow(directory); var reopenedContent = (FrameworkElement)reopened.Content;
            Render(reopenedContent, "tab-settings-reopened", 483, 720);
            Equal(Descendants<BookEditor>(reopenedContent).Single().TabSize, 4);
            Equal(Appearance.Read("{\"Version\":3,\"Font\":\"Georgia\"}").TabSize, 8);
            Equal(Appearance.Read("{\"Version\":3,\"TabSize\":0}").TabSize, 1);
            Equal(Appearance.Read("{\"Version\":3,\"TabSize\":100}").TabSize, 16);
        });
        foreach (var encoding in new[] { "utf-8", "utf-16le", "utf-16be" })
        foreach (var bom in encoding == "utf-8" ? new[] { false, true } : new[] { true })
            Test($"Exact {encoding} round-trip, BOM {bom}", () => {
                var document = new TextDocument { Text = "\tα🌿  \r\nbeta\rgamma\n", EncodingName = encoding, Bom = bom };
                var bytes = document.Encode(); var decoded = TextDocument.Decode(bytes);
                Equal(decoded.Text, document.Text); Assert(decoded.Encode().SequenceEqual(bytes), "Bytes changed");
            });
        Test("Invalid encoding and binary files are rejected", () => {
            foreach (var bytes in new[] { new byte[] { 0xff, 0x81 }, new byte[] { 65, 0, 66 } }) {
                try { TextDocument.Decode(bytes); throw new Exception("Accepted invalid bytes"); } catch (IOException) { }
            }
        });
        Test("Untouched source saves byte for byte", () => {
            var path = Path.Combine(DirectoryForTest(), "example.py"); var bytes = Encoding.UTF8.GetBytes("def f():\r\n\treturn 'α'  \n"); File.WriteAllBytes(path, bytes);
            var document = TextDocument.Open(path).GetAwaiter().GetResult(); document.Save(path).GetAwaiter().GetResult(); Assert(File.ReadAllBytes(path).SequenceEqual(bytes), "Bytes changed");
        });
        Test("Outside changes and deletion cause a conflict", () => {
            var path = Path.Combine(DirectoryForTest(), "note.txt"); File.WriteAllText(path, "one"); var document = TextDocument.Open(path).GetAwaiter().GetResult();
            File.WriteAllText(path, "outside");
            try { (document with { Text = "draft" }).Save(path).GetAwaiter().GetResult(); throw new Exception("Conflict missing"); } catch (FileConflictException) { }
            Equal(File.ReadAllText(path), "outside"); File.Delete(path);
            try { document.Save(path).GetAwaiter().GetResult(); throw new Exception("Deletion conflict missing"); } catch (FileConflictException) { }
        });
        Test("Explicit overwrite and save-copy update the baseline", () => {
            var directory = DirectoryForTest(); var path = Path.Combine(directory, "note.txt"); File.WriteAllText(path, "one"); var document = TextDocument.Open(path).GetAwaiter().GetResult();
            File.WriteAllText(path, "outside"); var saved = (document with { Text = "draft" }).Save(path, true).GetAwaiter().GetResult(); Equal(saved.SavedText, "draft");
            var copy = saved.Save(Path.Combine(directory, "copy.txt")).GetAwaiter().GetResult(); Equal(File.ReadAllText(copy.Path!), "draft");
            Assert(!Directory.EnumerateFiles(directory, "*.tmp").Any(), "Temporary files left over");
        });
        Test("Recovery retains raw text and saved baseline", () => {
            var store = new RecoveryStore(DirectoryForTest()); var original = new TextDocument { Text = "one\r\ntwo\n", SavedText = "one\r\n" };
            store.Write(original).GetAwaiter().GetResult(); var restored = store.Read()!; Equal(restored.Text, original.Text); Equal(restored.SavedText, original.SavedText);
            store.Write(original with { SavedText = original.Text }).GetAwaiter().GetResult(); Equal(store.Read(), null);
        });
        Test("Corrupt recovery is retained", () => {
            var store = new RecoveryStore(DirectoryForTest()); File.WriteAllText(store.FileName, "{invalid");
            try { store.Read(); throw new Exception("Expected rejection"); } catch (System.Text.Json.JsonException) { }
            Equal(File.ReadAllText(store.FileName), "{invalid");
        });
        Test("Native text control round-trips mixed endings through edit / undo / redo", () => {
            var original = "one\r\ntwo\rthree\nfour"; var buffer = new RawTextBuffer(original); var box = new TextBox { AcceptsReturn = true, Text = buffer.Normalized };
            Layout(box); box.IsUndoEnabled = false; box.IsUndoEnabled = true; buffer.AttachDisplay(box.Text);
            box.TextChanged += (_, args) => buffer.Update(box.Text, args.UndoAction, args.Changes);
            box.BeginChange(); box.Select(2, 8); box.SelectedText = "replacement\n"; box.EndChange(); var edited = buffer.Raw;
            Assert(box.CanUndo, "Native undo was not initialized");
            Equal(RawTextBuffer.Normalize(edited), RawTextBuffer.Normalize(box.Text)); box.Undo(); Equal(buffer.Raw, original); box.Redo(); Equal(buffer.Raw, edited); box.Undo(); Equal(buffer.Raw, original);
        });
        Test("Repeated equal lines retain the surviving line's ending", () => {
            var buffer = new RawTextBuffer("A\r\nA\n"); var box = new TextBox { AcceptsReturn = true, Text = buffer.Normalized };
            Layout(box); box.IsUndoEnabled = false; box.IsUndoEnabled = true; buffer.AttachDisplay(box.Text); box.TextChanged += (_, args) => {
                buffer.Update(box.Text, args.UndoAction, args.Changes);
            };
            box.BeginChange(); box.Select(0, 2); box.SelectedText = ""; box.EndChange(); Equal(buffer.Raw, "A\n"); box.Undo(); Equal(buffer.Raw, "A\r\nA\n");
        });
        Test("Grouped edits and native undo limit preserve line endings", () => {
            var original = "A\r\nB\nC\rD"; var buffer = new RawTextBuffer(original);
            var box = new TextBox { AcceptsReturn = true, Text = buffer.Normalized, UndoLimit = 100 }; Layout(box); buffer.AttachDisplay(box.Text);
            box.TextChanged += (_, args) => buffer.Update(box.Text, args.UndoAction, args.Changes);
            box.BeginChange(); box.Select(0, 1); box.SelectedText = "Alpha"; box.Select(10, 1); box.SelectedText = "Delta\n"; box.EndChange();
            var edited = buffer.Raw; Equal(edited, "Alpha\r\nB\nC\rDelta\r\n"); box.Undo(); Equal(buffer.Raw, original); box.Redo(); Equal(buffer.Raw, edited);
            for (int i = 0; i < 120; i++) { box.Select(0, 0); box.SelectedText = "x"; box.LockCurrentUndoUnit(); }
            for (int i = 0; i < 100; i++) Assert(box.Undo(), "Missing undo entry");
            Assert(!box.CanUndo, "Undo limit exceeded"); Equal(buffer.Raw, new string('x', 20) + edited);
            for (int i = 0; i < 100; i++) Assert(box.Redo(), "Missing redo entry");
            Equal(buffer.Raw, new string('x', 120) + edited);
        });
        Test("Actual bundled regular and italic typefaces resolve", () => {
            var family = MainWindow.BookFont("TeX Gyre Schola");
            Assert(new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal).TryGetGlyphTypeface(out var regular), "Regular font unavailable");
            Assert(new Typeface(family, FontStyles.Italic, FontWeights.Normal, FontStretches.Normal).TryGetGlyphTypeface(out var italic), "Italic font unavailable");
            Assert(regular.FontUri.ToString().Contains("texgyreschola", StringComparison.OrdinalIgnoreCase), "Unexpected regular fallback: " + regular.FontUri);
            Assert(italic.FontUri.ToString().Contains("italic", StringComparison.OrdinalIgnoreCase), "Italic was synthesized or substituted: " + italic.FontUri);
        });
        Test("Typewriter specimen face resolves after restoring settings", () => {
            var saved = new Appearance(Font: "Typewriter");
            var restored = Appearance.Read(System.Text.Json.JsonSerializer.Serialize(saved));
            Equal(restored.Font, saved.Font);
            var face = new Typeface(MainWindow.BookFont(restored.Font), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            Assert(face.TryGetGlyphTypeface(out var glyphs), "Specimen font unavailable");
            Assert(string.Equals(Path.GetFileName(glyphs.FontUri.LocalPath), "Typewriter-Regular.ttf", StringComparison.OrdinalIgnoreCase),
                "Unexpected specimen font file: " + glyphs.FontUri);
            foreach (char c in "Typewriter 0123456789 !?;:—“”£€é")
                Assert(glyphs.CharacterToGlyphMap.ContainsKey(c), $"Missing specimen glyph for {c}");
        });
        foreach (var (name, file) in new[] { ("TT2020 Style B", "TT2020StyleB-Regular.ttf"), ("base", "base-Regular.ttf") })
        Test($"{name} renders alternate ribbon impressions in the editor", () => {
            Equal(Appearance.Read(System.Text.Json.JsonSerializer.Serialize(new Appearance(Font: name))).Font, name);
            var box = new BookEditor { Text = "eeeeeeeeeeeeeeee" };
            box.SetTypography(MainWindow.BookFont(name), 21, 1.22, false, false);
            Layout(box);
            static IEnumerable<GlyphRun> GlyphRuns(Drawing? drawing)
            {
                if (drawing is GlyphRunDrawing text) yield return text.GlyphRun;
                if (drawing is DrawingGroup group)
                    foreach (var run in group.Children.SelectMany(GlyphRuns)) yield return run;
            }
            var impressions = Descendants<Visual>(box)
                .SelectMany(v => GlyphRuns(VisualTreeHelper.GetDrawing(v)))
                .Where(run => string.Equals(Path.GetFileName(run.GlyphTypeface.FontUri.LocalPath), file, StringComparison.OrdinalIgnoreCase))
                .SelectMany(run => run.GlyphIndices).Distinct().Count();
            Assert(impressions > 1, $"Repeated letters did not draw distinct glyphs from the bundled {name} font");
        });
        Test("Appearance line spacing changes actual native line pitch", () => {
            double TextWidth(FontFamily family) => new FormattedText("The quick brown fox. A paragraph of ordinary text.", System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 19, Brushes.Black, 1).WidthIncludingTrailingWhitespace;
            Assert(Math.Abs(TextWidth(MainWindow.BookFont("TeX Gyre Schola")) - TextWidth(MainWindow.SpacedFont("TeX Gyre Schola", 1.3))) < .01,
                "The spacing font silently substituted a different typeface");
            double Pitch(double spacing) {
                var box = new TextBox { AcceptsReturn = true, FontFamily = MainWindow.SpacedFont("TeX Gyre Schola", spacing), FontSize = 19, Text = "Abc\nDef" };
                Layout(box); return box.GetRectFromCharacterIndex(4).Top - box.GetRectFromCharacterIndex(0).Top;
            }
            var tight = Pitch(1.2); var loose = Pitch(1.6);
            Console.WriteLine($"  native line pitch: {tight:0.00}px / {loose:0.00}px");
            Assert(Math.Abs(tight - 22.8) < 1 && Math.Abs(loose - 30.4) < 1, "The spacing control did not affect text layout");
        });
        Test("Book editor preserves text, repeated lines, and mixed endings through undo", () => {
            foreach (string original in new[] { "A\r\nA\n", "one\r\ntwo\rthree\nfour", "\tα🌿  \r\n\r\nlast\n", "", "\r\n\n\r" })
            {
                var buffer = new RawTextBuffer(original); var box = new BookEditor { Text = buffer.Normalized, AcceptsReturn = true };
                box.SetTypography(MainWindow.BookFont("Old Standard TT"), 21, 1.22, true, false);
                Layout(box); Equal(box.Text, buffer.Normalized); box.IsUndoEnabled = false; box.IsUndoEnabled = true;
                box.PlainTextChanged += (action, edits) => buffer.Update(box.Text, action, plainChanges: edits);
                box.BeginChange(); box.Select(0, Math.Min(2, box.Text.Length)); box.SelectedText = "Replacement\n"; box.EndChange();
                var edited = buffer.Raw; Equal(RawTextBuffer.Normalize(edited), box.Text);
                box.Undo(); Equal(buffer.Raw, original); box.Redo(); Equal(buffer.Raw, edited); box.Undo(); Equal(buffer.Raw, original);
                if (original == "A\r\nA\n") { box.Select(0, 2); box.SelectedText = ""; Equal(buffer.Raw, "A\n"); box.Undo(); Equal(buffer.Raw, original); }
            }
        });
        Test("Book editor supports grouped edits, selection, and the native undo limit", () => {
            var original = "A\r\nB\nC\rD"; var buffer = new RawTextBuffer(original);
            var box = new BookEditor { Text = buffer.Normalized, AcceptsReturn = true, UndoLimit = 100 }; Layout(box);
            box.IsUndoEnabled = false; box.IsUndoEnabled = true;
            box.PlainTextChanged += (action, edits) => buffer.Update(box.Text, action, plainChanges: edits);
            for (int i = 0; i <= box.Text.Length; i++) { box.Select(i, 0); Equal(box.SelectionStart, i); }
            box.BeginChange(); box.Select(0, 1); box.SelectedText = "Alpha"; box.Select(10, 1); box.SelectedText = "Delta\n"; box.EndChange();
            var edited = buffer.Raw; Equal(edited, "Alpha\r\nB\nC\rDelta\r\n"); box.Undo(); Equal(buffer.Raw, original); box.Redo(); Equal(buffer.Raw, edited);
            for (int i = 0; i < 120; i++) { box.Select(0, 0); box.SelectedText = "x"; box.LockCurrentUndoUnit(); }
            for (int i = 0; i < 100; i++) box.Undo();
            Equal(buffer.Raw, new string('x', 20) + edited);
            for (int i = 0; i < 100; i++) box.Redo();
            Equal(buffer.Raw, new string('x', 120) + edited);
        });
        Test("Book paragraph layout is visual and mode changes keep undo", () => {
            const string original = "First paragraph.\nSecond paragraph.\n\n\tIndented source  ";
            var box = new BookEditor { Text = original }; Layout(box); box.IsUndoEnabled = false; box.IsUndoEnabled = true;
            var font = MainWindow.BookFont("Old Standard TT");
            box.SetTypography(font, 21, 1.22, true, false); Layout(box);
            var firstLineLeft = box.GetRectFromCharacterIndex(0).Left;
            double tight = box.GetRectFromCharacterIndex(17).Top - box.GetRectFromCharacterIndex(0).Top;
            box.SetTypography(font, 21, 1.6, true, false); Layout(box);
            Assert(Math.Abs(firstLineLeft - box.GetRectFromCharacterIndex(0).Left) < .1, "Typography introduced indentation");
            double loose = box.GetRectFromCharacterIndex(17).Top - box.GetRectFromCharacterIndex(0).Top;
            Assert(loose > tight + 6, "Leading did not change paragraph pitch"); Equal(box.Text, original);
            Assert(!box.CanUndo, "Presentation created an undo entry");
            box.Select(0, 0); box.SelectedText = "X";
            box.SetTypography(new FontFamily("Consolas"), 15, 1.35, false, true); Layout(box);
            box.Undo(); Equal(box.Text, original);
            box.Text = new string('a', 300) + "\n  last"; Layout(box);
            Assert(Math.Abs(box.GetRectFromCharacterIndex(0).Top - box.GetRectFromCharacterIndex(299).Top) < 1, "Source text wrapped");
        });
        Test("Old Standard resolves to bundled real regular and italic fonts", () => {
            foreach (var style in new[] { FontStyles.Normal, FontStyles.Italic }) {
                Assert(new Typeface(MainWindow.BookFont("Old Standard TT"), style, FontWeights.Normal, FontStretches.Normal).TryGetGlyphTypeface(out var face), "Missing font");
                Assert(face.FontUri.ToString().Contains(style == FontStyles.Italic ? "OldStandard-Italic" : "OldStandard-Regular", StringComparison.OrdinalIgnoreCase), "Wrong face: " + face.FontUri);
            }
            var migrated = Appearance.Read("{\"Font\":\"Times New Roman\",\"ShowCursor\":false}");
            Equal(migrated.Font, "Old Standard TT"); Equal(migrated.ShowCursor, false);
            var custom = new Appearance(Font: "Georgia");
            Equal(Appearance.Read(System.Text.Json.JsonSerializer.Serialize(custom)), custom);
            Equal(Appearance.Read("{\"Version\":3,\"Font\":\"Georgia\",\"Indent\":true}"), custom);
            var v2 = Appearance.Read("{\"Version\":2,\"Font\":\"Georgia\",\"Size\":24,\"ShowCursor\":false}");
            Equal(v2, new Appearance(ShowCursor: false));
        });
        Test("Native window controls retain the draft in narrow, source, and page-only views", () => {
            var window = new MainWindow(DirectoryForTest(), preview: true); var content = (FrameworkElement)window.Content;
            Render(content, "preview", 1120, 820);
            var editor = Descendants<BookEditor>(content).Single(); Equal(editor.Text, RawTextBuffer.Normalize(MainWindow.SampleText));
            Assert(!Descendants<CheckBox>(content).Any(c => (c.Content as string)?.Contains("Indent") == true), "Automatic indentation option is still present");
            Render(content, "compact-page", 483, 720);
            var originalEditorSize = editor.RenderSize;
            var toast = Descendants<NoticeToast>(content).Single();
            toast.Show("Recovery failed. Save your draft.", true, "Example recovery warning for layout verification.");
            Render(content, "warning-compact", 483, 720);
            Equal(editor.RenderSize, originalEditorSize);
            toast.Clear();
            window.SetPageOnly(false);
            typeof(MainWindow).GetMethod("ToggleAppearance", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(window, null);
            Render(content, "appearance-narrow", 720, 820);
            var source = Descendants<CheckBox>(content).Single(b => Equals(b.Content, "Source text"));
            source.IsChecked = true;
            editor.Text = "def energy(mass, speed):\n\t# Literal tabs and spaces remain part of the file.\n\treturn mass * speed ** 2\n\n" + new string('x', 180);
            Render(content, "source-narrow", 720, 820);
            Assert(editor.Document.PageWidth > editor.ActualWidth, "Source view was not unwrapped");
            source.IsChecked = false; editor.Text = RawTextBuffer.Normalize(MainWindow.SampleText);
            window.SetPageOnly(true); Render(content, "page-only", 820, 1000);
            Equal(editor.Text, RawTextBuffer.Normalize(MainWindow.SampleText));
            window.SetPageOnly(false); Render(content, "wide", 1600, 1000);
            Assert(editor.ActualWidth < 580, "Prose measure stretched with the window");
            Assert(!Descendants<TextBlock>(content).Any(t => t.Text.Contains("line-ending history")), "Native UI lost the text buffer");
            editor.Text = string.Join(" ", Enumerable.Repeat("A single long paragraph whose search result must scroll into view.", 100));
            content.UpdateLayout(); editor.Select(editor.Text.Length - 15, 6); editor.RevealSelection(); content.UpdateLayout();
            var pages = Descendants<PagedEditorSurface>(content).Single();
            var match = pages.CaretBounds();
            var visible = pages.TransformToAncestor(pages.ScrollHost!).TransformBounds(match);
            Assert(visible.Top >= -.1 && visible.Bottom <= pages.ScrollHost!.ActualHeight + .1, $"Search selection remained outside the visible page: {visible}");
        });
        Test("Reference page retains all 41 line positions and editable italic text", () => {
            var window = new MainWindow(DirectoryForTest(), preview: true); var content = (FrameworkElement)window.Content;
            Render(content, "reference-page", 727, 987);
            var editor = Descendants<BookEditor>(content).Single();
            Assert(!editor.IsReadOnly, "Reference page is read-only");
            Equal(editor.Document.Blocks.Count, 41);
            var pages = Descendants<PagedEditorSurface>(content).Single();
            Equal(pages.PageCount, 1);
            var paragraphs = editor.Document.Blocks.Cast<System.Windows.Documents.Paragraph>().ToArray();
            double previous = double.NaN;
            foreach (var paragraph in paragraphs) {
                var first = paragraph.ContentStart.GetCharacterRect(System.Windows.Documents.LogicalDirection.Forward);
                var last = paragraph.ContentEnd.GetCharacterRect(System.Windows.Documents.LogicalDirection.Backward);
                Assert(Math.Abs(first.Top - last.Top) < .2, "A printed line wrapped");
                if (!double.IsNaN(previous)) Assert(Math.Abs(first.Top - previous - ReferencePage.LineHeight) < .2, "Line pitch changed");
                Assert(last.Right <= editor.ActualWidth - 4, "Line exceeds the text column"); previous = first.Top;
            }
            var lastRect = paragraphs[^1].ContentEnd.GetCharacterRect(System.Windows.Documents.LogicalDirection.Backward);
            // WPF's font-metric caret rectangle extends .64 DIP below this
            // font's last line box. The fixed line itself must fit the sheet.
            Assert(lastRect.Top + ReferencePage.LineHeight <= pages.TextPageHeight && lastRect.Bottom <= pages.TextPageHeight + 1,
                $"Last reference line exceeds the page body: {lastRect}");
            var italics = paragraphs.SelectMany(p => p.Inlines.OfType<System.Windows.Documents.Run>()).Where(r => r.FontStyle == FontStyles.Italic).Select(r => r.Text).ToArray();
            Assert(italics.Contains("frequencies") && italics.Contains("intensities") && italics.Contains("s"), "Missing original italic terms");
            editor.Select(0, editor.Text.Length); Equal(editor.SelectedText, RawTextBuffer.Normalize(ReferencePage.Text));
            string original = editor.Text; editor.Select(original.IndexOf("Bohr", StringComparison.Ordinal), 4); editor.SelectedText = "Planck";
            string edited = editor.Text; Assert(edited.Contains("Planck"), "Typing did not change native text");
            editor.Undo(); Equal(editor.Text, original); editor.Redo(); Equal(editor.Text, edited); editor.Undo();
            int italicIndex = original.LastIndexOf("intensities", StringComparison.Ordinal);
            editor.Select(italicIndex, 11); editor.SelectedText = "strengths"; editor.Undo(); Equal(editor.Text, original);
            var doc = new TextDocument { Text = ReferencePage.Text }; string path = Path.Combine(DirectoryForTest(), "Quantum mechanics.txt");
            doc.Save(path).GetAwaiter().GetResult(); Equal(TextDocument.Open(path).GetAwaiter().GetResult().Text, ReferencePage.Text);
            Assert(!Descendants<TextBlock>(content).Any(t => t.Text.Contains("line-ending history")), "Styled reference edits lost the raw buffer");
        });
        Test("Representative document editing performance", () => {
            var text = string.Join("\r\n", Enumerable.Repeat("A representative paragraph of ordinary text, with enough words to wrap onto several lines in a narrow book column.", 800));
            var buffer = new RawTextBuffer(text); var box = new BookEditor { AcceptsReturn = true, Text = buffer.Normalized };
            box.SetTypography(MainWindow.BookFont("Old Standard TT"), 21, 1.22, true, false);
            var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            var pages = new PagedEditorSurface(box) { ScrollHost = scroll, LayoutTransform = new ScaleTransform(.55, .55) };
            pages.Configure(727, 21 * 1.22, false, MainWindow.BookFont("Old Standard TT"), 18.35);
            scroll.Content = pages; scroll.Measure(new Size(530, 600)); scroll.Arrange(new Rect(0, 0, 530, 600)); scroll.UpdateLayout();
            box.IsUndoEnabled = false; box.IsUndoEnabled = true; buffer.AttachDisplay(box.Text); box.PlainTextChanged += (action, edits) => buffer.Update(box.Text, action, plainChanges: edits);
            var timings = new List<double>();
            var navigation = Stopwatch.StartNew(); box.Select(box.Text.Length / 2, 0); pages.RevealCaret(); navigation.Stop();
            for (int i = 0; i < 60; i++) { var clock = Stopwatch.StartNew(); box.SelectedText = "x"; box.Select(box.SelectionStart + 1, 0); pages.RevealCaret(); timings.Add(clock.Elapsed.TotalMilliseconds); }
            var firstEdit = timings[0]; timings.Sort(); var report = new { characters = text.Length, pages = pages.PageCount, samples = timings.Count, initialNavigationMs = navigation.Elapsed.TotalMilliseconds, firstEditMs = firstEdit, medianMs = timings[timings.Count / 2], p95Ms = timings[(int)(timings.Count * .95)], maximumMs = timings[^1], note = "Native BookEditor edits, raw-text tracking, page reflow and caret scrolling with the app font; excludes compositor and physical input latency. Includes first edit. Initial navigation is reported separately." };
            Directory.CreateDirectory(Root); File.WriteAllText(Path.Combine(Root, "editing-performance.json"), System.Text.Json.JsonSerializer.Serialize(report, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine("  " + System.Text.Json.JsonSerializer.Serialize(report)); Assert(report.p95Ms < 50, "Editing exceeds the first-checkpoint performance guardrail");
        });
        Console.WriteLine($"{passed} passed; {failed} failed.");
        return failed == 0 ? 0 : 1;
    }
}


