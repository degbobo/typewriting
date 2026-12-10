using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace Typewriter;

// A single text surface keeps ordinary caret navigation while guarding the labels.
public sealed class SettingsWindow : Window
{
    readonly RichTextBox sheet = new();
    readonly Dictionary<string, (Paragraph paragraph, Run label)> fields = new();
    readonly Run fontName = new();
    readonly Paragraph fontLine = new() { Margin = new Thickness(0, 0, 0, 8) };
    int fontIndex;
    readonly Action<Dictionary<string, string>, string> save;
    static readonly Brush Paper = new SolidColorBrush(Color.FromRgb(239, 229, 215));

    public SettingsWindow(Window owner, Dictionary<string, string> values, string font, Action<Dictionary<string, string>, string> save)
    {
        this.save = save; Owner = owner; Title = "Settings"; WindowStyle = WindowStyle.None;
        ShowInTaskbar = false; ResizeMode = ResizeMode.NoResize; Width = 600; Height = Math.Min(690, SystemParameters.WorkArea.Height * .85);
        WindowStartupLocation = WindowStartupLocation.CenterOwner; Background = Paper;
        FontFamily = MainWindow.BookFont(font); FontSize = 15;
        var frame = new Border { Background = Paper, BorderBrush = new SolidColorBrush(Color.FromRgb(174, 151, 127)), BorderThickness = new Thickness(1) };
        Content = frame;
        var layout = new DockPanel(); frame.Child = layout;
        var title = new TextBlock { Text = "SETTINGS", FontWeight = FontWeights.Bold, FontSize = 20, Margin = new Thickness(34, 25, 34, 12), Cursor = Cursors.SizeAll };
        title.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        DockPanel.SetDock(title, Dock.Top); layout.Children.Add(title);
        sheet.Background = Paper; sheet.Foreground = new SolidColorBrush(Color.FromRgb(56, 43, 34)); sheet.BorderThickness = new Thickness(0);
        sheet.Padding = new Thickness(34, 0, 34, 0); sheet.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        sheet.AcceptsReturn = false; sheet.AcceptsTab = false; sheet.AllowDrop = false; sheet.Document.PagePadding = new Thickness(0);
        sheet.Document.Blocks.Clear(); layout.Children.Add(sheet);
        Section("FILE SETTINGS"); Field("File name", values["File name"]);
        Section("PAGE SETTINGS"); Field("Page header", values["Page header"]); Field("Display page number", values["Display page number"]);
        Section("GLOBAL SETTINGS");
        Field("Source text", values["Source text"]); Field("Show text cursor", values["Show text cursor"]);
        fontLine.Inlines.Add(new Run("Typeface: ") { FontWeight = FontWeights.Bold });
        fontIndex = Math.Max(0, Array.IndexOf(Appearance.Typefaces, font));
        UpdateFontPreview();
        fontLine.Inlines.Add(fontName); sheet.Document.Blocks.Add(fontLine);
        foreach (string key in new[] { "Text size", "Line spacing", "Text width", "Tab size (spaces)", "Typewriter sound", "Justify paragraphs" }) Field(key, values[key]);
        sheet.PreviewTextInput += (_, e) => { if (!CanEditSelection()) e.Handled = true; };
        sheet.PreviewKeyDown += GuardKeys;
        DataObject.AddPastingHandler(sheet, (_, e) => {
            if (!CanEditSelection() || !e.DataObject.GetDataPresent(DataFormats.UnicodeText) || ((string)e.DataObject.GetData(DataFormats.UnicodeText)!).IndexOfAny(['\r', '\n']) >= 0) e.CancelCommand();
        });
        sheet.CommandBindings.Add(new CommandBinding(ApplicationCommands.Cut, (_, e) => { if (!CanEditSelection()) e.Handled = true; }, (_, e) => { if (!CanEditSelection()) { e.CanExecute = false; e.Handled = true; } }));
        PreviewKeyDown += (_, e) => {
            if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.S) { SaveValues(); e.Handled = true; }
            else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.D) { Close(); e.Handled = true; }
            else if (HandleFontKey(e.Key, Keyboard.Modifiers)) e.Handled = true;
        };
        Loaded += (_, _) => { sheet.Focus(); sheet.CaretPosition = fields["File name"].label.ElementEnd; };
    }
    bool HandleFontKey(Key key, ModifierKeys modifiers)
    {
        if (modifiers != ModifierKeys.None || key is not (Key.W or Key.S) || !sheet.Selection.IsEmpty) return false;
        var caret = sheet.CaretPosition;
        if (caret.CompareTo(fontLine.ContentStart) < 0 || caret.CompareTo(fontLine.ContentEnd) > 0) return false;
        int offset = Offset(fontLine, caret) - "Typeface: ".Length;
        if (offset < 0 || offset > fontName.Text.Length) return false;
        CycleFont(key == Key.S ? 1 : -1);
        sheet.CaretPosition = fontName.ContentStart.GetPositionAtOffset(Math.Min(offset, fontName.Text.Length)) ?? fontName.ContentEnd;
        return true;
    }
    void UpdateFontPreview()
    {
        fontName.Text = Appearance.Typefaces[fontIndex];
        fontName.FontFamily = MainWindow.BookFont(fontName.Text);
    }
    void CycleFont(int direction)
    {
        fontIndex = (fontIndex + direction + Appearance.Typefaces.Length) % Appearance.Typefaces.Length;
        UpdateFontPreview();
    }
    void Section(string name) => sheet.Document.Blocks.Add(new Paragraph(new Run(name) { FontWeight = FontWeights.Bold, FontStyle = FontStyles.Italic }) { Margin = new Thickness(0, 18, 0, 10) });
    void Field(string name, string value)
    {
        var label = new Run(name + ":") { FontWeight = FontWeights.Bold };
        var paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, 8) };
        paragraph.Inlines.Add(label); paragraph.Inlines.Add(new Run(" " + value)); sheet.Document.Blocks.Add(paragraph); fields.Add(name, (paragraph, label));
    }
    // Text positions at inline boundaries can be represented on either side of
    // the Run's formatting tags. Compare visible character offsets instead.
    static int Offset(Paragraph paragraph, TextPointer position) => new TextRange(paragraph.ContentStart, position).Text.Length;
    bool CanEditSelection()
    {
        foreach (var (name, (paragraph, _)) in fields)
            if (sheet.Selection.Start.CompareTo(paragraph.ContentStart) >= 0 && sheet.Selection.End.CompareTo(paragraph.ContentEnd) <= 0
                && Offset(paragraph, sheet.Selection.Start) >= name.Length + 1) return true;
        return false;
    }
    void GuardKeys(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Tab) { e.Handled = true; return; }
        if (e.Key is not (Key.Back or Key.Delete)) return;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) { e.Handled = true; return; }
        if (!CanEditSelection()) { e.Handled = true; return; }
        if (!sheet.Selection.IsEmpty) return;
        foreach (var (name, (paragraph, _)) in fields)
        {
            var caret = sheet.CaretPosition;
            if (caret.CompareTo(paragraph.ContentStart) < 0 || caret.CompareTo(paragraph.ContentEnd) > 0) continue;
            if (e.Key == Key.Back && Offset(paragraph, caret) <= name.Length + 1) e.Handled = true;
            if (e.Key == Key.Delete && new TextRange(caret, paragraph.ContentEnd).Text.Length == 0) e.Handled = true;
            return;
        }
        e.Handled = true;
    }
    void SaveValues()
    {
        var result = fields.ToDictionary(x => x.Key, x => {
            string text = new TextRange(x.Value.paragraph.ContentStart, x.Value.paragraph.ContentEnd).Text;
            string value = text[(x.Key.Length + 1)..];
            return value.StartsWith(' ') ? value[1..] : value;
        });
        string selectedFont = Appearance.Typefaces[fontIndex];
        save(result, selectedFont);
        FontFamily = MainWindow.BookFont(selectedFont);
    }
}
