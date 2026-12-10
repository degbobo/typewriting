using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using Typewriter;

static class EditorRegressionTests
{
    // Enter's routed command requires an active keyboard-focused HWND. Exercise
    // its native paragraph/line-break operations without stealing user focus.
    static void Execute(BookEditor box, RoutedCommand command)
    {
        if (command == EditingCommands.EnterParagraphBreak || command == EditingCommands.EnterLineBreak)
        {
            using var change = box.DeclareChangeBlock();
            box.Selection.Text = "";
            box.CaretPosition = command == EditingCommands.EnterParagraphBreak
                ? box.Selection.Start.InsertParagraphBreak() : box.Selection.Start.InsertLineBreak();
        }
        else command.Execute(null, box);
    }

    public static void ManualIndentation()
    {
        foreach (string original in new[] { "    Manually indented.\n\tTabbed line.\nUnindented.", RawTextBuffer.Normalize(ReferencePage.Text) })
        {
            var box = new BookEditor { Text = original, AcceptsReturn = true, AcceptsTab = true };
            box.SetTypography(MainWindow.BookFont("Old Standard TT"), 20.5, 1.22, true, false);
            box.Measure(new Size(570, 1000)); box.Arrange(new Rect(0, 0, 570, 1000)); box.UpdateLayout();
            box.IsUndoEnabled = false; box.IsUndoEnabled = true;
            if (box.Document.Blocks.Cast<Paragraph>().Any(p => p.TextIndent != 0)) throw new Exception("A paragraph has automatic indentation");
            int start = original.IndexOf("    ", StringComparison.Ordinal);
            box.Select(start, 4);
            if (box.SelectedText != "    ") throw new Exception("Indent is not editable spaces");
            box.SelectedText = "";
            if (box.Text != original.Remove(start, 4)) throw new Exception("Deleting indentation changed other text");
            box.Undo();
            if (box.Text != original) throw new Exception("Undo did not restore indentation");
            int lineEnd = original.IndexOf('\n', start);
            box.Select(lineEnd, 0); Execute(box, EditingCommands.EnterParagraphBreak);
            if (box.Text != original.Insert(lineEnd, "\n")) throw new Exception("Enter inserted extra whitespace");
            if (box.Document.Blocks.Cast<Paragraph>().Any(p => p.TextIndent != 0)) throw new Exception("Enter inherited an automatic indent");
            box.Undo();
            box.SetTypography(new System.Windows.Media.FontFamily("Consolas"), 15, 1.35, false, true);
            if (box.Text != original) throw new Exception("Source mode changed indentation");
        }
        var sampleLines = RawTextBuffer.Normalize(ReferencePage.Text).Split('\n');
        if (sampleLines.Count(line => line.StartsWith("    ", StringComparison.Ordinal)) != 2 || !sampleLines[11].StartsWith("    The") || !sampleLines[25].StartsWith("    While"))
            throw new Exception("The sample did not retain its two manual paragraph indents");
    }

    public static void MixedEditing()
    {
        var random = new Random(7249);
        foreach (var original in new[] { "A\r\nA\n\r\nB\rC\n", ReferencePage.Text })
        {
            var buffer = new RawTextBuffer(original);
            var box = new BookEditor { Text = buffer.Normalized, AcceptsReturn = true };
            box.Measure(new Size(570, 600)); box.Arrange(new Rect(0, 0, 570, 600)); box.UpdateLayout();
            box.IsUndoEnabled = false; box.IsUndoEnabled = true;
            box.PlainTextChanged += (action, edits) => buffer.Update(box.Text, action, plainChanges: edits);
            for (int i = 0; i < 180; i++)
            {
                string before = buffer.Raw;
                int start = random.Next(box.Text.Length + 1), length = random.Next(Math.Min(12, box.Text.Length - start) + 1);
                box.Select(start, length);
                switch (i % 6)
                {
                    case 0: Execute(box, EditingCommands.EnterParagraphBreak); break;
                    case 1: Execute(box, EditingCommands.EnterLineBreak); break;
                    case 2: Execute(box, EditingCommands.Backspace); break;
                    case 3: Execute(box, EditingCommands.Delete); break;
                    case 4: box.SelectedText = "pasted\r\n\r\ntext\n"; break;
                    default: box.SelectedText = "typed words"; break;
                }
                string edited = buffer.Raw;
                if (buffer.Normalized != box.Text) throw new Exception($"Draft diverged at step {i}");
                if (edited != before)
                {
                    box.Undo();
                    if (buffer.Raw != before) throw new Exception($"Undo changed text or endings at step {i}");
                    box.Redo();
                    if (buffer.Raw != edited) throw new Exception($"Redo changed text or endings at step {i}");
                }
                var bytes = new TextDocument { Text = buffer.Raw }.Encode();
                if (TextDocument.Decode(bytes).Text != buffer.Raw) throw new Exception("Save round-trip changed the draft");
            }
        }
    }

    public static void NewlineBurst()
    {
        foreach (var original in new[] { "", "first\r\nsecond\nthird\rlast", ReferencePage.Text })
        {
            var buffer = new RawTextBuffer(original);
            var box = new BookEditor { Text = buffer.Normalized, AcceptsReturn = true, UndoLimit = 100 };
            box.Measure(new Size(570, 600)); box.Arrange(new Rect(0, 0, 570, 600)); box.UpdateLayout();
            box.IsUndoEnabled = false; box.IsUndoEnabled = true;
            box.PlainTextChanged += (action, edits) => buffer.Update(box.Text, action, plainChanges: edits);
            box.Select(box.Text.Length, 0);
            for (int i = 0; i < 30; i++) Execute(box, EditingCommands.EnterParagraphBreak);
            if (box.Text != RawTextBuffer.Normalize(original) + new string('\n', 30)) throw new Exception($"Enter lost newlines: original length {original.Length}, actual {System.Text.Json.JsonSerializer.Serialize(box.Text)}");
            box.SelectedText = "Typing after blank lines.";
            box.Select(box.Text.Length, 0);
            for (int i = 0; i < 10; i++) EditingCommands.Backspace.Execute(null, box);
            string edited = buffer.Raw;
            int count = 0;
            while (box.CanUndo && count < 100) { box.Undo(); count++; }
            if (buffer.Raw != original) throw new Exception("Newline burst undo changed the original");
            for (int i = 0; i < count; i++) box.Redo();
            if (buffer.Raw != edited || buffer.Normalized != box.Text) throw new Exception("Newline burst redo changed the draft");
        }
    }

    public static void ParagraphCommands()
    {
        foreach (var original in new[] { "", "one\r\ntwo\rthree\nfour", "A\r\nA\n", ReferencePage.Text })
        foreach (var command in new[] { EditingCommands.EnterParagraphBreak, EditingCommands.EnterLineBreak, EditingCommands.Backspace, EditingCommands.Delete })
        foreach (int position in new[] { 0, 1, RawTextBuffer.Normalize(original).IndexOf('\n'), RawTextBuffer.Normalize(original).Length }.Where(p => p >= 0).Distinct())
        {
            var buffer = new RawTextBuffer(original);
            var box = new BookEditor { Text = buffer.Normalized, AcceptsReturn = true };
            box.Measure(new Size(570, 600)); box.Arrange(new Rect(0, 0, 570, 600)); box.UpdateLayout();
            box.IsUndoEnabled = false; box.IsUndoEnabled = true;
            box.PlainTextChanged += (action, edits) => buffer.Update(box.Text, action, plainChanges: edits);
            try
            {
                box.Select(position, 0);
                if (!command.CanExecute(null, box)) throw new Exception("Command is disabled");
                Execute(box, command);
                if (buffer.Normalized != box.Text) throw new Exception("Draft diverged from buffer");
                var edited = buffer.Raw;
                if (box.CanUndo)
                {
                    box.Undo();
                    if (buffer.Raw != original) throw new Exception("Undo changed original line endings");
                    box.Redo();
                    if (buffer.Raw != edited) throw new Exception("Redo changed edited text");
                }
            }
            catch (Exception error) { throw new Exception($"{command.Name} at {position}, original length {original.Length}: {error.Message}", error); }
        }
    }
}
