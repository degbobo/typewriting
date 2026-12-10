using System.Text;
using System.Windows.Controls;

namespace Typewriter;

public sealed record PlainTextEdit(int Start, int RemovedLength, string Insert)
{
    // RichTextBox changes describe document symbols, including paragraph tags.
    // A final paragraph becoming non-final (or vice versa) also adds/removes a
    // plain newline outside those symbol ranges. Verify the projection against
    // the actual text before using it to preserve the file's line endings.
    public static IReadOnlyList<PlainTextEdit> Reconcile(string before, string after, IReadOnlyList<PlainTextEdit> edits)
    {
        int end = 0;
        bool valid = true;
        foreach (var edit in edits)
        {
            if (edit.Start < end || edit.RemovedLength < 0 || edit.Start > before.Length - edit.RemovedLength)
            { valid = false; break; }
            end = edit.Start + edit.RemovedLength;
        }
        if (valid)
        {
            var projected = new StringBuilder(before);
            foreach (var edit in edits.Reverse()) projected.Remove(edit.Start, edit.RemovedLength).Insert(edit.Start, edit.Insert);
            if (projected.ToString() == after) return edits;
        }
        int prefix = 0, suffix = 0;
        while (prefix < before.Length && prefix < after.Length && before[prefix] == after[prefix]) prefix++;
        while (suffix < before.Length - prefix && suffix < after.Length - prefix && before[^(suffix + 1)] == after[^(suffix + 1)]) suffix++;
        return [new(prefix, before.Length - prefix - suffix, after.Substring(prefix, after.Length - prefix - suffix))];
    }
}

// The Windows text control owns selection and undo. This companion retains only
// the original line-break spellings that its normalized display cannot carry.
public sealed class RawTextBuffer
{
    public string Raw { get; private set; }
    public string Normalized { get; private set; }
    string display;
    readonly LinkedList<string[]> undo = new(), redo = new();
    readonly string preferred;

    public RawTextBuffer(string text)
    {
        Raw = text; Normalized = Normalize(text); display = Normalized;
        preferred = Endings(text).GroupBy(x => x).OrderByDescending(x => x.Count()).FirstOrDefault()?.Key ?? "\r\n";
    }
    public static string Normalize(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');
    public static string[] Endings(string text)
    {
        var endings = new List<string>();
        for (int i = 0; i < text.Length; i++)
            if (text[i] == '\r') { if (i + 1 < text.Length && text[i + 1] == '\n') { endings.Add("\r\n"); i++; } else endings.Add("\r"); }
            else if (text[i] == '\n') endings.Add("\n");
        return endings.ToArray();
    }
    static string Reconstitute(string normalized, string[] endings)
    {
        var result = new StringBuilder(normalized.Length + endings.Length); int index = 0;
        foreach (char c in normalized) { if (c == '\n') { if (index >= endings.Length) throw new InvalidOperationException("Line ending history is inconsistent."); result.Append(endings[index++]); } else result.Append(c); }
        if (index != endings.Length) throw new InvalidOperationException("Line ending history is inconsistent.");
        return result.ToString();
    }
    int RawOffset(int offset)
    {
        int raw = 0;
        for (int normalized = 0; normalized < offset; normalized++, raw++)
            if (Raw[raw] == '\r' && raw + 1 < Raw.Length && Raw[raw + 1] == '\n') raw++;
        return raw;
    }
    public void AttachDisplay(string displayedText) => display = displayedText;

    static void Push(LinkedList<string[]> history, string[] endings)
    {
        history.AddLast(endings);
        if (history.Count > 100) history.RemoveFirst();
    }
    static string[] Pop(LinkedList<string[]> history)
    {
        var result = history.Last!.Value; history.RemoveLast(); return result;
    }

    public void Update(string displayedText, UndoAction action, IEnumerable<TextChange>? nativeChanges = null, IReadOnlyList<PlainTextEdit>? plainChanges = null)
    {
        var next = Normalize(displayedText);
        if (next == Normalized) { display = displayedText; return; }
        var beforeEndings = Endings(Raw);
        if (action == UndoAction.Undo && undo.Count > 0) { Push(redo, beforeEndings); Raw = Reconstitute(next, Pop(undo)); }
        else if (action == UndoAction.Redo && redo.Count > 0) { Push(undo, beforeEndings); Raw = Reconstitute(next, Pop(redo)); }
        else
        {
            if (action == UndoAction.Create) Push(undo, beforeEndings);
            else if (action == UndoAction.Clear) undo.Clear();
            redo.Clear();
            if (plainChanges is not null)
            {
                var edits = PlainTextEdit.Reconcile(Normalized, next, plainChanges).Select(edit => (Start: RawOffset(edit.Start), End: RawOffset(edit.Start + edit.RemovedLength), Insert: edit.Insert.Replace("\n", preferred))).ToArray();
                foreach (var edit in edits.Reverse()) Raw = Raw[..edit.Start] + edit.Insert + Raw[edit.End..];
            }
            else if (nativeChanges is not null)
            {
                var edits = new List<(int Start, int End, string Insert)>(); int delta = 0;
                foreach (var change in nativeChanges.OrderBy(change => change.Offset))
                {
                    int oldOffset = change.Offset - delta;
                    int start = Normalize(display[..oldOffset]).Length;
                    int end = Normalize(display[..(oldOffset + change.RemovedLength)]).Length;
                    var insert = Normalize(displayedText.Substring(change.Offset, change.AddedLength)).Replace("\n", preferred);
                    edits.Add((RawOffset(start), RawOffset(end), insert));
                    delta += change.AddedLength - change.RemovedLength;
                }
                foreach (var edit in edits.AsEnumerable().Reverse()) Raw = Raw[..edit.Start] + edit.Insert + Raw[edit.End..];
            }
            else
            {
                int prefix = 0, suffix = 0;
                while (prefix < Normalized.Length && prefix < next.Length && Normalized[prefix] == next[prefix]) prefix++;
                while (suffix < Normalized.Length - prefix && suffix < next.Length - prefix && Normalized[^(suffix + 1)] == next[^(suffix + 1)]) suffix++;
                var inserted = next.Substring(prefix, next.Length - prefix - suffix).Replace("\n", preferred);
                Raw = Raw[..RawOffset(prefix)] + inserted + Raw[RawOffset(Normalized.Length - suffix)..];
            }
        }
        if (Normalize(Raw) != next) throw new InvalidOperationException("Native edit positions could not be reconciled.");
        Normalized = next;
        display = displayedText;
    }
}
