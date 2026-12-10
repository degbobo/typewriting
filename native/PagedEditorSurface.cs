using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Typewriter;

// One native editor owns the entire document and undo stack. Each sheet shows a
// line-aligned slice of that editor. The real editing surface is positioned on
// the caret's sheet; the other sheets are live visual views of the same text.
// No page markers, paragraph splits, or layout edits enter the document.
public sealed class PagedEditorSurface : Panel
{
    public const double PaperHeight = ReferencePage.Height + 96, PageGap = 24;
    const double HeaderHeight = 37, TopMargin = 48, BodyAvailable = ReferencePage.Height - HeaderHeight;
    readonly BookEditor editor;
    readonly PageBodyHost editingHost;
    readonly ScrollBar horizontal = new() { Orientation = Orientation.Horizontal, Height = 14, Minimum = 0, SmallChange = 24 };
    readonly DispatcherTimer dragTimer = new() { Interval = TimeSpan.FromMilliseconds(30) };
    readonly Brush paper = Brushes.White, gap = new SolidColorBrush(Color.FromRgb(232, 227, 220));
    readonly List<VisualBrush> slices = [];
    double paperWidth = ReferencePage.Width, linePitch = ReferencePage.LineHeight;
    bool sourceMode, revealQueued, selecting, arranging;
    int activePage;
    TextPointer? anchor;
    string title = "", firstFolio = "1";
    bool showPageNumber = true;
    FontFamily headerFont = new("Georgia");
    double headerSize = 18.35;

    public ScrollViewer? ScrollHost { get; set; }
    public int PageCount { get; private set; } = 1;
    public int ActivePage => activePage;
    public double PaperWidth => paperWidth;
    public double TextPageHeight => Math.Max(1, Math.Floor(BodyAvailable / linePitch)) * linePitch;
    public double BodyLeft => sourceMode ? 27 : 90;
    public double BodyWidth => paperWidth - (sourceMode ? 64 : 169) + 10;
    public double BodyTop => TopMargin + HeaderHeight;
    public event Action? PaginationChanged;
    public event MouseButtonEventHandler? PageMarginMouseDown;

    public PagedEditorSurface(BookEditor editor)
    {
        this.editor = editor;
        HorizontalAlignment = HorizontalAlignment.Center;
        // Page cuts and the native lines must share the same fractional pitch.
        UseLayoutRounding = false;
        editingHost = new PageBodyHost(editor) { ClipToBounds = true };
        Children.Add(editingHost); Children.Add(horizontal);
        editor.Margin = editor.Padding = editor.BorderThickness = new Thickness(0);
        editor.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        editor.TextChanged += (_, _) => { InvalidateMeasure(); QueueReveal(); };
        editor.SelectionChanged += (_, _) => QueueReveal();
        editor.SelectionRevealRequested += RevealCaret;
        // The native control spans all lines; only the paginated coordinate
        // mapping should scroll the outer document viewport.
        editor.RequestBringIntoView += (_, e) => e.Handled = true;
        horizontal.ValueChanged += (_, e) => editor.ScrollToHorizontalOffset(e.NewValue);
        dragTimer.Tick += (_, _) => DragScroll();
        Unloaded += (_, _) => dragTimer.Stop();
        var menu = new ContextMenu();
        foreach (var (label, command) in new[] { ("Undo", ApplicationCommands.Undo), ("Redo", ApplicationCommands.Redo),
            ("Cut", ApplicationCommands.Cut), ("Copy", ApplicationCommands.Copy), ("Paste", ApplicationCommands.Paste), ("Select all", ApplicationCommands.SelectAll) })
            menu.Items.Add(new MenuItem { Header = label, Command = command, CommandTarget = editor });
        ContextMenu = editor.ContextMenu = menu;
        Focusable = false;
    }

    public void Configure(double width, double pitch, bool source, FontFamily font, double size)
    {
        paperWidth = width; linePitch = pitch; sourceMode = source;
        headerFont = font; headerSize = size;
        editor.HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden;
        horizontal.Visibility = source ? Visibility.Visible : Visibility.Collapsed;
        InvalidateMeasure(); InvalidateVisual(); QueueReveal();
    }

    public void SetHeading(string text, string folio, bool showNumber = true)
    {
        if (title == text && firstFolio == folio && showPageNumber == showNumber) return;
        title = text; firstFolio = folio; showPageNumber = showNumber; InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        editingHost.SliceHeight = TextPageHeight;
        editingHost.Measure(new Size(BodyWidth, TextPageHeight));
        // Every line uses BlockLineHeight. Count lines before pages so a
        // subpixel measurement roundoff cannot create an empty trailing sheet.
        int lines = Math.Max(1, (int)Math.Round(editor.DesiredSize.Height / linePitch));
        int count = (int)Math.Ceiling(lines / Math.Floor(BodyAvailable / linePitch));
        if (PageCount != count)
        {
            PageCount = count; activePage = Math.Min(activePage, count - 1);
            PaginationChanged?.Invoke();
        }
        horizontal.Measure(new Size(BodyWidth, 14));
        return new Size(paperWidth, PageCount * PaperHeight + (PageCount - 1) * PageGap);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        arranging = true;
        try
        {
            editingHost.Offset = activePage * TextPageHeight;
            editingHost.Arrange(new Rect(BodyLeft, PageTop(activePage) + BodyTop, BodyWidth, TextPageHeight));
            horizontal.Arrange(new Rect(BodyLeft, PageTop(activePage) + PaperHeight - 27, BodyWidth, 14));
            horizontal.Maximum = Math.Max(0, editor.ExtentWidth - editor.ViewportWidth);
            horizontal.ViewportSize = editor.ViewportWidth;
            while (slices.Count < PageCount)
                slices.Add(new VisualBrush(editor) { ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top });
            if (slices.Count > PageCount) slices.RemoveRange(PageCount, slices.Count - PageCount);
            for (int i = 0; i < slices.Count; i++) slices[i].Viewbox = new Rect(0, (i - activePage) * TextPageHeight, BodyWidth, TextPageHeight);
            InvalidateVisual();
        }
        finally { arranging = false; }
        return finalSize;
    }

    public double PageTop(int page) => page * (PaperHeight + PageGap);
    public Rect PageBody(int page) => new(BodyLeft, PageTop(page) + BodyTop, BodyWidth, TextPageHeight);

    // Unlike Canvas, this host propagates changes in the child's desired size
    // back to the page layout when native text formatting finishes.
    sealed class PageBodyHost(BookEditor child) : Decorator
    {
        public double SliceHeight { get; set; }
        double offset;
        public double Offset { get => offset; set { if (offset != value) { offset = value; InvalidateArrange(); } } }
        protected override void OnChildDesiredSizeChanged(UIElement child)
        {
            base.OnChildDesiredSizeChanged(child);
            (VisualTreeHelper.GetParent(this) as UIElement)?.InvalidateMeasure();
        }
        protected override Size MeasureOverride(Size constraint)
        {
            Child ??= child;
            child.Measure(new Size(constraint.Width, double.PositiveInfinity));
            return new Size(constraint.Width, SliceHeight);
        }
        protected override Size ArrangeOverride(Size size)
        {
            child.Arrange(new Rect(0, -offset, size.Width, Math.Max(SliceHeight, child.DesiredSize.Height)));
            return size;
        }
    }

    protected override void OnRender(DrawingContext drawing)
    {
        base.OnRender(drawing);
        double pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        for (int i = 0; i < PageCount; i++)
        {
            double top = PageTop(i);
            drawing.DrawRectangle(paper, null, new Rect(0, top, paperWidth, PaperHeight));
            if (i + 1 < PageCount) drawing.DrawRectangle(gap, null, new Rect(0, top + PaperHeight, paperWidth, PageGap));
            if (i < slices.Count && i != activePage) drawing.DrawRectangle(slices[i], null, PageBody(i));
            var heading = new FormattedText(title, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(headerFont, FontStyles.Italic, FontWeights.Normal, FontStretches.Normal), headerSize, Brushes.Black, pixelsPerDip)
                { MaxTextWidth = Math.Max(1, BodyWidth - 66), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center };
            drawing.DrawText(heading, new Point(BodyLeft + 33, top + TopMargin));
            string folio = int.TryParse(firstFolio, out int number) ? (number + i).ToString(CultureInfo.CurrentCulture) : (i + 1).ToString(CultureInfo.CurrentCulture);
            var label = new FormattedText(folio, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(headerFont, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), headerSize * 1.06, Brushes.Black, pixelsPerDip);
            if (showPageNumber) drawing.DrawText(label, new Point(BodyLeft + 5, top + TopMargin - 3));
        }
    }

    void QueueReveal()
    {
        if (revealQueued || selecting) return;
        revealQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { revealQueued = false; if (IsLoaded) RevealCaret(); });
    }

    public Rect CaretBounds()
    {
        var caret = editor.CaretPosition.GetCharacterRect(LogicalDirection.Forward);
        int page = Math.Clamp((int)Math.Floor((caret.Top + linePitch * .5) / TextPageHeight), 0, PageCount - 1);
        return new Rect(BodyLeft + caret.Left, PageTop(page) + BodyTop + caret.Top - page * TextPageHeight, Math.Max(1, caret.Width), caret.Height);
    }

    public void RevealCaret()
    {
        if (arranging || selecting) return;
        UpdateLayout(); editor.UpdateLayout();
        var caret = editor.CaretPosition.GetCharacterRect(LogicalDirection.Forward);
        if (caret.IsEmpty) return;
        int page = Math.Clamp((int)Math.Floor((caret.Top + linePitch * .5) / TextPageHeight), 0, PageCount - 1);
        if (activePage != page) { activePage = page; InvalidateArrange(); UpdateLayout(); PaginationChanged?.Invoke(); }
        if (sourceMode)
        {
            horizontal.Value = editor.HorizontalOffset;
            if (caret.Left < 5) horizontal.Value = Math.Max(0, editor.HorizontalOffset + caret.Left - 5);
            else if (caret.Right > BodyWidth - 10) horizontal.Value = Math.Min(horizontal.Maximum, editor.HorizontalOffset + caret.Right - BodyWidth + 10);
        }
        if (ScrollHost is not null && ScrollHost.IsAncestorOf(this))
        {
            ScrollHost.UpdateLayout();
            var visible = TransformToAncestor(ScrollHost).TransformBounds(CaretBounds());
            const double inset = 16;
            double delta = editor.CaretIndex == 0 ? -ScrollHost.VerticalOffset : visible.Top < inset ? visible.Top - inset
                : visible.Bottom > ScrollHost.ActualHeight - inset ? visible.Bottom - ScrollHost.ActualHeight + inset : 0;
            if (delta != 0)
            {
                ScrollHost.ScrollToVerticalOffset(ScrollHost.VerticalOffset + delta);
                ScrollHost.UpdateLayout();
            }
        }
    }

    TextPointer? PositionAt(Point point)
    {
        int page = Math.Clamp((int)Math.Floor(point.Y / (PaperHeight + PageGap)), 0, PageCount - 1);
        double y = Math.Clamp(point.Y - PageTop(page) - BodyTop, 0, TextPageHeight - .1);
        return editor.GetPositionFromPoint(new Point(Math.Clamp(point.X - BodyLeft, 0, BodyWidth), page * TextPageHeight + y), true);
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (horizontal.IsMouseOver) return;
        var point = e.GetPosition(this);
        int page = Math.Clamp((int)Math.Floor(point.Y / (PaperHeight + PageGap)), 0, PageCount - 1);
        if (!PageBody(page).Contains(point)) { PageMarginMouseDown?.Invoke(this, e); return; }
        UpdateLayout();
        var position = PositionAt(point);
        if (position is null) return;
        editor.Focus();
        anchor = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)
            ? (editor.CaretPosition.CompareTo(editor.Selection.Start) == 0 ? editor.Selection.End : editor.Selection.Start)
            : position;
        editor.Selection.Select(anchor, position);
        if (e.ClickCount >= 3)
        {
            var paragraph = position.Paragraph;
            if (paragraph is not null) editor.Selection.Select(paragraph.ContentStart, paragraph.ContentEnd);
        }
        else if (e.ClickCount == 2)
        {
            int start = editor.SelectionStart, end = start;
            while (start > 0 && !char.IsWhiteSpace(editor.Text[start - 1])) start--;
            while (end < editor.Text.Length && !char.IsWhiteSpace(editor.Text[end])) end++;
            editor.Select(start, end - start);
        }
        RevealCaret();
        if (e.ClickCount == 1) { selecting = true; CaptureMouse(); dragTimer.Start(); }
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var point = e.GetPosition(this);
        int page = Math.Clamp((int)Math.Floor(point.Y / (PaperHeight + PageGap)), 0, PageCount - 1);
        Cursor = PageBody(page).Contains(point) ? Cursors.IBeam : Cursors.Arrow;
        if (!selecting || e.LeftButton != MouseButtonState.Pressed) return;
        ExtendSelection(point); e.Handled = true;
    }

    protected override void OnPreviewMouseRightButtonDown(MouseButtonEventArgs e)
    {
        var position = PositionAt(e.GetPosition(this));
        if (position is null) return;
        editor.Focus();
        if (editor.Selection.IsEmpty || position.CompareTo(editor.Selection.Start) < 0 || position.CompareTo(editor.Selection.End) > 0)
            editor.CaretPosition = position;
        RevealCaret(); e.Handled = true;
    }

    void ExtendSelection(Point point)
    {
        var position = PositionAt(point);
        if (position is not null && anchor is not null) editor.Selection.Select(anchor, position);
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!selecting) return;
        selecting = false; dragTimer.Stop(); ReleaseMouseCapture(); RevealCaret(); e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        selecting = false; dragTimer.Stop(); base.OnLostMouseCapture(e);
    }

    void DragScroll()
    {
        if (!selecting || ScrollHost is null) return;
        double y = Mouse.GetPosition(ScrollHost).Y;
        double delta = y < 24 ? -20 : y > ScrollHost.ActualHeight - 24 ? 20 : 0;
        if (delta != 0) { ScrollHost.ScrollToVerticalOffset(ScrollHost.VerticalOffset + delta); ScrollHost.UpdateLayout(); ExtendSelection(Mouse.GetPosition(this)); }
    }

    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        if (sourceMode && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) horizontal.Value = Math.Clamp(horizontal.Value - e.Delta, 0, horizontal.Maximum);
        else ScrollHost?.ScrollToVerticalOffset(ScrollHost.VerticalOffset - e.Delta * .8);
        e.Handled = true;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key is not (Key.PageDown or Key.PageUp) || Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return;
        var caret = editor.CaretPosition.GetCharacterRect(LogicalDirection.Forward);
        var position = editor.GetPositionFromPoint(new Point(caret.Left, Math.Max(0, caret.Top + linePitch * .5 + (e.Key == Key.PageDown ? TextPageHeight : -TextPageHeight))), true);
        if (position is not null)
        {
            var start = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)
                ? (editor.CaretPosition.CompareTo(editor.Selection.Start) == 0 ? editor.Selection.End : editor.Selection.Start)
                : position;
            editor.Selection.Select(start, position); RevealCaret();
        }
        e.Handled = true;
    }
}
