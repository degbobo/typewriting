using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Typewriter;

static class TabTests
{
    static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }

    public static void PressTab(BookEditor editor)
    {
        var key = new KeyEventArgs(Keyboard.PrimaryDevice, new Tests.KeyboardTestSource(), 0, Key.Tab)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        editor.RaiseEvent(key);
        Assert(key.Handled, "Tab was left to native paragraph formatting or focus navigation");
    }

    public static void Editing()
    {
        foreach (bool source in new[] { false, true })
        foreach (int size in new[] { 1, 4, 8, 16 })
        foreach (string original in new[] { "", "First\r\nsecond\nlast", ReferencePage.Text })
        {
            var buffer = new RawTextBuffer(original);
            var editor = new BookEditor { Text = buffer.Normalized, AcceptsTab = true, AcceptsReturn = true, TabSize = size };
            editor.SetTypography(source ? new FontFamily("Consolas") : MainWindow.BookFont("Old Standard TT"), 20.5, 1.22, true, source);
            editor.Measure(new Size(570, 1100)); editor.Arrange(new Rect(0, 0, 570, 1100)); editor.UpdateLayout();
            editor.IsUndoEnabled = false; editor.IsUndoEnabled = true;
            editor.PlainTextChanged += (action, edits) => buffer.Update(editor.Text, action, plainChanges: edits);
            editor.Select(editor.Text.Length, 0);
            using (editor.DeclareChangeBlock()) editor.CaretPosition = editor.Selection.Start.InsertParagraphBreak();
            string before = buffer.Raw;
            Assert(editor.Text == RawTextBuffer.Normalize(original) + "\n", "Enter automatically indented the new line");
            int start = editor.Text.Length;
            editor.UpdateLayout();
            double beforeLeft = editor.CaretPosition.GetCharacterRect(LogicalDirection.Forward).Left;
            PressTab(editor);
            Assert(buffer.Raw == before + new string(' ', size), "Tab did not insert the configured spaces on a new line");
            Assert(editor.CaretIndex == start + size && editor.SelectionLength == 0, "Tab did not move the caret past its spaces");
            editor.UpdateLayout();
            Assert(editor.CaretPosition.GetCharacterRect(LogicalDirection.Forward).Left > beforeLeft,
                "Tab spaces did not visibly indent the new line");
            PressTab(editor);
            Assert(buffer.Raw == before + new string(' ', size * 2), "Consecutive Tab did not advance to the next stop");
            editor.Undo(); Assert(buffer.Raw == before + new string(' ', size), "Tab did not undo as a single edit");
            editor.Undo(); Assert(buffer.Raw == before, "Tab undo changed line endings");
            editor.Redo(); Assert(buffer.Raw == before + new string(' ', size), "Tab redo did not restore spaces");
            editor.Undo(); editor.Undo(); Assert(buffer.Raw == original, "Undo did not restore the original file exactly");
            Assert(editor.Document.Blocks.Cast<Paragraph>().All(p => p.TextIndent == 0), "Tab introduced paragraph formatting");
            string unchanged = buffer.Raw;
            editor.IsReadOnly = true; PressTab(editor);
            Assert(buffer.Raw == unchanged, "Tab edited a read-only document");
        }

        var inline = new BookEditor { Text = "abcTAIL\n\tliteral tab", AcceptsTab = true };
        inline.Measure(new Size(570, 600)); inline.Arrange(new Rect(0, 0, 570, 600)); inline.UpdateLayout();
        inline.IsUndoEnabled = false; inline.IsUndoEnabled = true;
        inline.Select(3, 0); PressTab(inline);
        Assert(inline.Text == "abc     TAIL\n\tliteral tab", "Mid-line Tab did not advance to column eight or changed an existing literal tab");
        inline.TabSize = 4; inline.Select(8, 4); PressTab(inline);
        Assert(inline.Text == "abc         \n\tliteral tab", "Tab did not replace a selection with the configured spaces");
        inline.Undo(); Assert(inline.Text == "abc     TAIL\n\tliteral tab", "Undo did not restore replaced text");
        Assert(TextDocument.Decode(new TextDocument { Text = inline.Text }.Encode()).Text == inline.Text, "Saving changed manual indentation");
    }
}
