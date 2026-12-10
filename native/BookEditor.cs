using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace Typewriter;

// A plain-text editing surface with paragraph layout. Leading is visual;
// indentation is exclusively the spaces and tabs present in the text.
public sealed class BookEditor : RichTextBox
{
    public const int DefaultTabSize = 8, MinimumTabSize = 1, MaximumTabSize = 16;
    Snapshot snapshot = new("", [], 0);
    bool replacing, sourceMode, referenceLayout, justifyText;
    int changeDepth;
    int tabSize = DefaultTabSize;
    Style? paragraphStyle;
    public event Action<UndoAction, IReadOnlyList<PlainTextEdit>>? PlainTextChanged;
    public event Action? SelectionRevealRequested;
    public int TabSize { get => tabSize; set => tabSize = Math.Clamp(value, MinimumTabSize, MaximumTabSize); }

    public BookEditor()
    {
        Document = new FlowDocument(new Paragraph()) { PagePadding = new Thickness(0) };
        IsDocumentEnabled = false;
        AllowDrop = false;
        DataObject.AddPastingHandler(this, (_, args) => {
            if (args.DataObject.GetData(DataFormats.UnicodeText) is string text)
            {
                args.DataObject = new DataObject(DataFormats.UnicodeText, text);
                args.FormatToApply = DataFormats.UnicodeText;
            }
            else args.CancelCommand();
        });
        foreach (var command in new[] { ApplicationCommands.Copy, ApplicationCommands.Cut })
            CommandBindings.Add(new CommandBinding(command, (_, args) => {
                if (SelectionLength > 0)
                {
                    Clipboard.SetText(SelectedText);
                    if (args.Command == ApplicationCommands.Cut && !IsReadOnly) Selection.Text = "";
                }
                args.Handled = true;
            }, (_, args) => { args.CanExecute = SelectionLength > 0 && (args.Command != ApplicationCommands.Cut || !IsReadOnly); args.Handled = true; }));
        // A plain editor cannot acquire rich formatting through keyboard commands.
        foreach (var command in new[] { EditingCommands.ToggleBold, EditingCommands.ToggleItalic,
            EditingCommands.ToggleUnderline, EditingCommands.ToggleBullets, EditingCommands.ToggleNumbering,
            EditingCommands.IncreaseFontSize, EditingCommands.DecreaseFontSize,
            EditingCommands.AlignCenter, EditingCommands.AlignLeft, EditingCommands.AlignRight,
            EditingCommands.AlignJustify, EditingCommands.IncreaseIndentation, EditingCommands.DecreaseIndentation,
            EditingCommands.ToggleSubscript, EditingCommands.ToggleSuperscript })
            CommandBindings.Add(new CommandBinding(command, (_, e) => e.Handled = true));
        snapshot = ReadSnapshot();
        TextChanged += (_, args) => {
            var before = snapshot;
            snapshot = ReadSnapshot();
            if (replacing || before.Text == snapshot.Text) return;
            var edits = new List<PlainTextEdit>();
            int delta = 0;
            foreach (var change in args.Changes.OrderBy(c => c.Offset))
            {
                int oldOffset = change.Offset - delta;
                int start = before.TextOffset(oldOffset);
                int end = before.TextOffset(oldOffset + change.RemovedLength);
                int newStart = snapshot.TextOffset(change.Offset);
                int newEnd = snapshot.TextOffset(change.Offset + change.AddedLength);
                edits.Add(new(start, end - start, snapshot.Text[newStart..newEnd]));
                delta += change.AddedLength - change.RemovedLength;
            }
            UpdateSourceWidth();
            PlainTextChanged?.Invoke(args.UndoAction, PlainTextEdit.Reconcile(before.Text, snapshot.Text, edits));
        };
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Tab && AcceptsTab && Keyboard.Modifiers == ModifierKeys.None)
        {
            // RichTextBox treats Tab at a paragraph start as a formatting
            // command. Insert plain spaces before that command can consume it.
            e.Handled = true;
            if (!IsReadOnly)
            {
                int start = SelectionStart;
                int lineStart = Text.AsSpan(0, start).LastIndexOf('\n') + 1;
                int column = 0;
                foreach (var rune in Text.AsSpan(lineStart, start - lineStart).EnumerateRunes())
                    column += rune.Value == '\t' ? TabSize - column % TabSize : 1;
                using (DeclareChangeBlock())
                {
                    Selection.Text = new string(' ', TabSize - column % TabSize);
                    CaretPosition = Selection.End;
                }
                RevealSelection();
            }
            return;
        }
        base.OnPreviewKeyDown(e);
    }

    public string Text
    {
        get => snapshot.Text;
        set
        {
            replacing = true;
            try
            {
                Document.Blocks.Clear();
                referenceLayout = RawTextBuffer.Normalize(value) == RawTextBuffer.Normalize(ReferencePage.Text);
                if (referenceLayout)
                {
                    if (paragraphStyle is not null) ReferencePage.SetStyles(Document, paragraphStyle, FontFamily, sourceMode, justifyText);
                    ReferencePage.Populate(Document);
                }
                else
                    foreach (string line in RawTextBuffer.Normalize(value).Split('\n'))
                        Document.Blocks.Add(new Paragraph(new Run(line)));
                snapshot = ReadSnapshot();
                UpdateSourceWidth();
            }
            finally { replacing = false; }
        }
    }
    public int SelectionStart => snapshot.TextOffset(Document.ContentStart.GetOffsetToPosition(Selection.Start));
    public int SelectionLength => snapshot.TextOffset(Document.ContentStart.GetOffsetToPosition(Selection.End)) - SelectionStart;
    public int CaretIndex { get => snapshot.TextOffset(Document.ContentStart.GetOffsetToPosition(CaretPosition)); set => CaretPosition = PointerAt(value); }
    public string SelectedText { get => Text.Substring(SelectionStart, SelectionLength); set => Selection.Text = value; }
    public void Select(int start, int length) => Selection.Select(PointerAt(start), PointerAt(start + length));
    public new void BeginChange() { base.BeginChange(); changeDepth++; }
    public new void EndChange() { try { base.EndChange(); } finally { changeDepth = Math.Max(0, changeDepth - 1); } }
    public new IDisposable DeclareChangeBlock() => new ChangeScope(this);
    sealed class ChangeScope : IDisposable
    {
        BookEditor? owner;
        public ChangeScope(BookEditor owner) { this.owner = owner; owner.BeginChange(); }
        public void Dispose() { var current = owner; owner = null; current?.EndChange(); }
    }
    public Rect GetRectFromCharacterIndex(int index) => PointerAt(index).GetCharacterRect(LogicalDirection.Forward);
    public int GetLineIndexFromCharacterIndex(int index) => Text.AsSpan(0, Math.Clamp(index, 0, Text.Length)).Count('\n');
    public int GetCharacterIndexFromLineIndex(int line)
    {
        int index = 0;
        while (line-- > 0) { int next = Text.IndexOf('\n', index); if (next < 0) return Text.Length; index = next + 1; }
        return index;
    }
    public void RevealSelection()
    {
        if (SelectionRevealRequested is not null) { SelectionRevealRequested(); return; }
        UpdateLayout();
        var caret = Selection.Start.GetCharacterRect(LogicalDirection.Forward);
        if (caret.IsEmpty) return;
        if (caret.Top < 0 || caret.Bottom > ActualHeight - 24)
            ScrollToVerticalOffset(Math.Max(0, VerticalOffset + caret.Top - ActualHeight * .35));
        if (sourceMode && (caret.Left < 0 || caret.Right > ActualWidth - 24))
            ScrollToHorizontalOffset(Math.Max(0, HorizontalOffset + caret.Left - ActualWidth * .35));
    }

    public void SetTypography(FontFamily family, double size, double leading, bool justify, bool source)
    {
        sourceMode = source;
        FontFamily = family; FontSize = size;
        Document.FontFamily = family; Document.FontSize = size;
        Document.TextAlignment = justify && !source ? TextAlignment.Justify : TextAlignment.Left;
        Document.IsHyphenationEnabled = !source;
        var paragraphs = new Style(typeof(Paragraph));
        paragraphs.Setters.Add(new Setter(Block.MarginProperty, new Thickness(0)));
        paragraphs.Setters.Add(new Setter(Paragraph.TextIndentProperty, 0.0));
        paragraphs.Setters.Add(new Setter(Block.LineHeightProperty, size * leading));
        paragraphs.Setters.Add(new Setter(Block.LineStackingStrategyProperty, LineStackingStrategy.BlockLineHeight));
        Document.Resources[typeof(Paragraph)] = paragraphs;
        paragraphStyle = paragraphs; justifyText = justify;
        if (referenceLayout) ReferencePage.SetStyles(Document, paragraphs, family, source, justify);
        var italic = new Style(typeof(Run));
        italic.Setters.Add(new Setter(Inline.FontStyleProperty, source ? FontStyles.Normal : FontStyles.Italic));
        Document.Resources["ReferenceItalic"] = italic;
        HorizontalScrollBarVisibility = source ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        UpdateSourceWidth();
    }
    void UpdateSourceWidth()
    {
        if (!sourceMode) { Document.PageWidth = double.NaN; return; }
        // Consolas is fixed-width. Allow four cells for every tab and a little
        // spare room for fallback glyphs; no literal whitespace is replaced.
        int longest = 0, length = 0;
        foreach (char c in Text) { if (c == '\n') { longest = Math.Max(longest, length); length = 0; } else length += c == '\t' ? 4 : 1; }
        longest = Math.Max(longest, length);
        Document.PageWidth = Math.Min(1_000_000, Math.Max(ActualWidth - 24, longest * FontSize + 40));
    }

    TextPointer PointerAt(int index)
    {
        // TextChanged is deferred inside native BeginChange/EndChange groups.
        // Resolve selection against the live document without replacing the
        // pre-group snapshot needed to map the eventual edit notification.
        // Ordinary caret moves can use the snapshot maintained by TextChanged.
        // Explicit edit groups defer that event, so they still read live text.
        var current = changeDepth > 0 || snapshot.SymbolCount != Document.ContentStart.GetOffsetToPosition(Document.ContentEnd)
            ? ReadSnapshot() : snapshot;
        index = Math.Clamp(index, 0, current.Text.Length);
        foreach (var run in current.Runs)
            if (index >= run.TextStart && index < run.TextStart + run.Length)
                return Document.ContentStart.GetPositionAtOffset(run.SymbolStart + index - run.TextStart)!;
        // Keep the final synthetic paragraph delimiter outside plain selections.
        return Document.Blocks.LastBlock?.ContentEnd ?? Document.ContentEnd;
    }
    Snapshot ReadSnapshot()
    {
        var text = new StringBuilder(); var runs = new List<TextRun>();
        TextPointer? pointer = Document.ContentStart;
        while (pointer is not null && pointer.CompareTo(Document.ContentEnd) < 0)
        {
            var context = pointer.GetPointerContext(LogicalDirection.Forward);
            int symbol = Document.ContentStart.GetOffsetToPosition(pointer);
            if (context == TextPointerContext.Text)
            {
                string run = pointer.GetTextInRun(LogicalDirection.Forward);
                runs.Add(new(symbol, text.Length, run.Length)); text.Append(run);
                pointer = pointer.GetPositionAtOffset(run.Length);
                continue;
            }
            if ((context == TextPointerContext.ElementEnd && pointer.Parent is Paragraph paragraph && paragraph != Document.Blocks.LastBlock)
                || (context == TextPointerContext.ElementStart && pointer.GetAdjacentElement(LogicalDirection.Forward) is LineBreak))
            { runs.Add(new(symbol, text.Length, 1)); text.Append('\n'); }
            pointer = pointer.GetNextContextPosition(LogicalDirection.Forward);
        }
        return new(text.ToString(), runs, Document.ContentStart.GetOffsetToPosition(Document.ContentEnd));
    }
    sealed record TextRun(int SymbolStart, int TextStart, int Length);
    sealed record Snapshot(string Text, List<TextRun> Runs, int SymbolCount)
    {
        public int TextOffset(int symbol)
        {
            int low = 0, high = Runs.Count - 1;
            while (low <= high) { int middle = (low + high) / 2; if (Runs[middle].SymbolStart <= symbol) low = middle + 1; else high = middle - 1; }
            return high < 0 ? 0 : Runs[high].TextStart + Math.Min(Runs[high].Length, symbol - Runs[high].SymbolStart);
        }
    }
}
