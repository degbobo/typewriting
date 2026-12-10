using Microsoft.Win32;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;

namespace Typewriter;

public sealed record Appearance(string Font = "Old Standard TT", double Size = ReferencePage.FontSize, double Leading = ReferencePage.LineHeight / ReferencePage.FontSize, double Measure = ReferencePage.TextWidth, bool Justify = true, bool ShowCursor = true, int Version = 3, int TabSize = BookEditor.DefaultTabSize, double SoundVolume = 0.45)
{
    public static readonly string[] Typefaces = ["Old Standard TT", "TeX Gyre Schola", "TT2020 Style B", "base", "Typewriter", "Georgia", "Times New Roman"];
    public Appearance Clean() => new(Typefaces.Contains(Font) ? Font : "Old Standard TT",
        double.IsFinite(Size) ? Math.Clamp(Size, 15, 26) : ReferencePage.FontSize,
        double.IsFinite(Leading) ? Math.Clamp(Leading, 1.1, 1.8) : ReferencePage.LineHeight / ReferencePage.FontSize,
        double.IsFinite(Measure) ? Math.Clamp(Measure, 440, 720) : ReferencePage.TextWidth, Justify, ShowCursor,
        TabSize: Math.Clamp(TabSize, BookEditor.MinimumTabSize, BookEditor.MaximumTabSize), SoundVolume: double.IsFinite(SoundVolume) ? Math.Clamp(SoundVolume, 0, 1) : 0.45);
    public static Appearance Read(string json)
    {
        var saved = JsonSerializer.Deserialize<Appearance>(json) ?? new();
        using var fields = JsonDocument.Parse(json);
        // Apply the revised reference treatment once to the old draft settings.
        return fields.RootElement.TryGetProperty("Version", out var version) && version.GetInt32() >= 3 ? saved.Clean() : new(ShowCursor: saved.ShowCursor);
    }
}

public sealed class MainWindow : Window
{
    static SolidColorBrush Brush(string hex) { var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!; brush.Freeze(); return brush; }
    static readonly Brush Ink = Brushes.Black, Paper = Brushes.White, Muted = Brush("#554637"), Green = Brush("#463C30"), Surround = BookPaper.CreateSurround(), Chrome = Surround;
    readonly BookEditor editor = new();
    readonly TextBox find = new();
    readonly TextBlock counts = new();
    readonly Border appearancePanel = new(), findBar = new();
    readonly NoticeToast notice = new();
    readonly Grid workspace = new();
    readonly ScrollViewer pageScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, CanContentScroll = false };
    readonly ScaleTransform pageScale = new(1, 1);
    readonly PagedEditorSurface pages;
    readonly ComboBox fonts = new();
    readonly CheckBox justify = new(), source = new(), showCursor = new();
    readonly RowDefinition toolbarRow = new() { Height = new GridLength(44) }, statusRow = new() { Height = new GridLength(27) };
    readonly WrapPanel toolbar = new() { MinHeight = 44 };
    readonly DockPanel status = new();
    readonly Slider fontSize = new(), leading = new(), measure = new();
    readonly Slider tabSize = new() { Name = "TabSize", ToolTip = "Spaces between tab stops. Tab inserts editable spaces; Enter adds no indentation." };
    readonly Slider soundVolume = new() { Name = "SoundVolume", ToolTip = "Typewriter sound volume; zero is silent." };
    readonly TypewriterSound sounds = new();
    readonly List<Button> fileButtons = new();
    readonly DispatcherTimer recoveryTimer = new() { Interval = TimeSpan.FromMilliseconds(750) };
    readonly DispatcherTimer statusTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    readonly DispatcherTimer appearanceTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    readonly RecoveryStore recovery;
    readonly string dataDirectory;
    TextDocument document = new();
    RawTextBuffer buffer = new("");
    Appearance appearance = new();
    SettingsWindow? settingsWindow;
    sealed record PageOptions(string? Header, bool ShowNumber);
    readonly Dictionary<string, PageOptions> pageOptions = new(StringComparer.OrdinalIgnoreCase);
    bool loading, busy, closingAllowed, discardOnClose, recoveryUnavailable, sourceMode, pageOnly;

    public static readonly string SampleText = ReferencePage.Text;

    public MainWindow(string dataDirectory, bool preview = false)
    {
        this.dataDirectory = dataDirectory; recovery = new(dataDirectory);
        try { foreach (var pair in JsonSerializer.Deserialize<Dictionary<string, PageOptions>>(File.ReadAllText(Path.Combine(dataDirectory, "pages.json"))) ?? []) pageOptions[pair.Key] = pair.Value; } catch { }
        if (preview) document = new() { Name = "Quantum mechanics.txt", PageHeader = null, Text = SampleText, SavedText = SampleText };
        pages = new(editor) { ScrollHost = pageScroll, LayoutTransform = pageScale };
        Title = "Typewriter"; MinWidth = 320; MinHeight = 400;
        Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Typewriter;component/Assets/Typewriter.ico", UriKind.Absolute));
        Height = Math.Min(720, SystemParameters.WorkArea.Height * .72);
        Background = Paper; FontFamily = new FontFamily("Segoe UI"); FontSize = 12;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        WindowStyle = WindowStyle.None;
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 0, ResizeBorderThickness = new Thickness(6),
            GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false
        });
        UseLayoutRounding = true; SnapsToDevicePixels = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.Auto);
        bool recovered = false; string? warning = null;
        if (!preview)
        {
            bool showSample = FirstLaunch.ShowSample(dataDirectory);
            try { var restored = recovery.Read(); if (restored is not null) { document = restored; recovered = true; } }
            catch (Exception error) { recoveryUnavailable = true; warning = "Recovery unavailable: " + error.Message; }
            if (showSample && !recovered && !recoveryUnavailable)
                document = new() { Name = "Quantum mechanics.txt", PageHeader = null, Text = SampleText, SavedText = SampleText };
            try { appearance = Appearance.Read(File.ReadAllText(Path.Combine(dataDirectory, "appearance.json"))); }
            catch { appearance = new(); }
        }
        BuildUi(); LoadDocument(document);
        SetPageOnly(true);
        Width = Height * pages.PaperWidth / PagedEditorSurface.PaperHeight;
        if (warning is not null) notice.Show("Recovery unavailable. Save your draft.", true, warning);
        else if (recovered) notice.Show("Draft recovered. Save when ready.");
        editor.PlainTextChanged += TextChanged;
        editor.PreviewTextInput += (_, e) => {
            if (editor.IsReadOnly || string.IsNullOrEmpty(e.Text) || Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return;
            if (e.Text == " ") sounds.PlaySpace(appearance.SoundVolume);
            else sounds.PlayKey(appearance.SoundVolume);
        };
        editor.PreviewKeyDown += (_, e) => {
            if (editor.IsReadOnly || (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) != 0) return;
            if (e.Key == Key.Enter) sounds.PlayReturn(appearance.SoundVolume);
            else if (e.Key is Key.Back or Key.Delete or Key.Tab) sounds.PlayMechanism(appearance.SoundVolume);
        };
        editor.SelectionChanged += (_, _) => { statusTimer.Stop(); statusTimer.Start(); };
        recoveryTimer.Tick += async (_, _) => { recoveryTimer.Stop(); await PersistRecovery(); };
        statusTimer.Tick += (_, _) => { statusTimer.Stop(); UpdateCounts(); };
        appearanceTimer.Tick += async (_, _) => { appearanceTimer.Stop(); await SaveAppearance(); };
        PreviewKeyDown += KeyPressed;
        InputBindings.Add(new KeyBinding(ApplicationCommands.Close, Key.D, ModifierKeys.Control));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Close, (_, args) => { args.Handled = true; if (!busy) { discardOnClose = true; Close(); } }));
        Closing += WindowClosing;
        Closed += (_, _) => sounds.Dispose();
        Loaded += (_, _) => { editor.Focus(); UpdateCounts(); };
        ContentRendered += (_, _) => Keyboard.Focus(editor);
        StateChanged += (_, _) => UpdateWindowSurface();
        workspace.SizeChanged += (_, _) => ResizePage();
        pageScroll.SizeChanged += (_, _) => FitPages();
        pages.PaginationChanged += () => { statusTimer.Stop(); statusTimer.Start(); };
        workspace.Background = Brushes.Transparent;
        workspace.MouseLeftButtonDown += (_, e) =>
        {
            if (!ReferenceEquals(e.OriginalSource, workspace)) return;
            MovePageWindow(e);
        };
        pages.PageMarginMouseDown += (_, e) => MovePageWindow(e);
        UpdateWindowSurface();
    }

    void MovePageWindow(MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        else DragMove();
        e.Handled = true;
    }

    void UpdateWindowSurface()
    {
        Background = WindowState == WindowState.Maximized ? Surround : Paper;
        ((Grid)Content).Background = Background;
        toolbar.Background = status.Background = findBar.Background = Background;
    }

    static TextBlock Label(string text, double size = 12, Brush? color = null) => new() { Text = text, FontSize = size, Foreground = color ?? Muted, VerticalAlignment = VerticalAlignment.Center };
    Button Button(string text, RoutedEventHandler action, string? hint = null)
    {
        var button = new Button { Content = text, Padding = new Thickness(11, 6, 11, 6), Margin = new Thickness(2, 0, 2, 0),
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Green, ToolTip = hint,
            FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand };
        button.Click += action; return button;
    }

    void BuildUi()
    {
        var root = new Grid { Background = Background }; Content = root;
        root.RowDefinitions.Add(toolbarRow);
        foreach (var height in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star) }) root.RowDefinitions.Add(new() { Height = height });
        root.RowDefinitions.Add(statusRow);
        toolbar.Background = Chrome; root.Children.Add(toolbar);
        var brand = Label("Typewriter", 20, Green); brand.FontFamily = BookFont("Old Standard TT"); brand.Margin = new Thickness(22, 0, 25, 0); toolbar.Children.Add(brand);
        foreach (var (text, operation, hint) in new[] { ("New", "new", "Ctrl+N"), ("Open", "open", "Ctrl+O"), ("Save", "save", "Ctrl+S"), ("Save as", "save-as", "Ctrl+Shift+S") })
        { var button = Button(text, async (_, _) => await RunCommand(operation), hint); fileButtons.Add(button); toolbar.Children.Add(button); }

        Grid.SetRowSpan(notice, 5); Panel.SetZIndex(notice, 10); root.Children.Add(notice);
        root.SizeChanged += (_, _) => notice.SetViewport(root.RenderSize);
        var searchPanel = new DockPanel { Margin = new Thickness(22, 8, 22, 8) }; findBar.Child = searchPanel; findBar.Background = Chrome; findBar.Visibility = Visibility.Collapsed; Grid.SetRow(findBar, 2); root.Children.Add(findBar);
        var closeFind = Button("Close", (_, _) => { findBar.Visibility = Visibility.Collapsed; editor.Focus(); }); DockPanel.SetDock(closeFind, Dock.Right); searchPanel.Children.Add(closeFind);
        var next = Button("Next", (_, _) => FindNext(), "Enter / F3"); DockPanel.SetDock(next, Dock.Right); searchPanel.Children.Add(next);
        find.Margin = new Thickness(0, 0, 10, 0); find.Padding = new Thickness(8, 5, 8, 5); find.MaxWidth = 450; find.HorizontalAlignment = HorizontalAlignment.Left; find.MinWidth = 260;
        find.ToolTip = "Find text (case-insensitive)"; find.KeyDown += (_, e) => { if (e.Key == Key.Enter) { FindNext(); e.Handled = true; } }; searchPanel.Children.Add(find);

        workspace.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) }); workspace.ColumnDefinitions.Add(new() { Width = GridLength.Auto }); Grid.SetRow(workspace, 3); root.Children.Add(workspace);
        // The editable page has opaque white paper. Preserve native ClearType
        // coverage and static glyph hinting, including when the page is fitted.
        TextOptions.SetTextRenderingMode(pages, TextRenderingMode.ClearType);
        TextOptions.SetTextHintingMode(pages, TextHintingMode.Fixed);
        RenderOptions.SetClearTypeHint(pages, ClearTypeHint.Enabled);
        pageScroll.Content = pages; workspace.Children.Add(pageScroll);
        editor.AcceptsReturn = true; editor.AcceptsTab = true; editor.IsUndoEnabled = true; editor.UndoLimit = 100;
        editor.Background = Paper; editor.Foreground = Ink;
        editor.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled; editor.HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden;
        TextOptions.SetTextFormattingMode(editor, TextFormattingMode.Ideal);
        TextOptions.SetTextRenderingMode(editor, TextRenderingMode.ClearType);
        RenderOptions.SetClearTypeHint(editor, ClearTypeHint.Enabled);
        editor.SelectionBrush = Brush("#A9BA90"); editor.SelectionOpacity = .45; editor.CaretBrush = Green;
        editor.SpellCheck.IsEnabled = false;
        BuildAppearance(); Grid.SetColumn(appearancePanel, 1); workspace.Children.Add(appearancePanel);
        status.Background = Chrome; status.LastChildFill = true; Grid.SetRow(status, 4); root.Children.Add(status);
        counts.Foreground = Muted; counts.FontSize = 11; counts.HorizontalAlignment = HorizontalAlignment.Center; counts.VerticalAlignment = VerticalAlignment.Center; status.Children.Add(counts);
    }

    static readonly Uri FontDirectory = new(Path.Combine(AppContext.BaseDirectory, "Fonts") + Path.DirectorySeparatorChar);
    static bool IsBundledFont(string name) => name is "TeX Gyre Schola" or "Old Standard TT" or "TT2020 Style B" or "base" or "Typewriter";
    public static FontFamily BookFont(string name) => IsBundledFont(name)
        ? new FontFamily(FontDirectory, "./#" + name) : new FontFamily(name);

    public static FontFamily SpacedFont(string name, double spacing)
    {
        var original = BookFont(name);
        var composite = new FontFamily { LineSpacing = spacing, Baseline = original.Baseline };
        composite.FamilyMaps.Add(new FontFamilyMap { Target = IsBundledFont(name)
            ? FontDirectory.AbsoluteUri + "#" + name : name });
        return composite;
    }

    void BuildAppearance()
    {
        appearancePanel.Width = 248; appearancePanel.Background = Chrome; appearancePanel.Padding = new Thickness(22, 25, 22, 20); appearancePanel.Visibility = Visibility.Collapsed;
        var panel = new StackPanel(); appearancePanel.Child = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        panel.Children.Add(Label("Settings", 21, Green)); panel.Children.Add(new TextBlock { Text = "Find a comfortable rhythm.", Foreground = Muted, FontSize = 12, Margin = new Thickness(0, 12, 0, 25) });
        source.Content = "Source text"; source.Margin = new Thickness(0, 0, 0, 20); source.ToolTip = "Fixed-width letters and unwrapped lines for code";
        source.Checked += (_, _) => { if (!loading) { sourceMode = true; ApplyAppearance(); } }; source.Unchecked += (_, _) => { if (!loading) { sourceMode = false; ApplyAppearance(); } }; panel.Children.Add(source);
        showCursor.Content = "Show text cursor"; showCursor.Margin = new Thickness(0, 0, 0, 20);
        showCursor.ToolTip = "Show the blinking insertion point while typing";
        showCursor.Checked += (_, _) => CursorVisibilityChanged(); showCursor.Unchecked += (_, _) => CursorVisibilityChanged(); panel.Children.Add(showCursor);
        panel.Children.Add(Label("Typeface", 11)); fonts.ItemsSource = Appearance.Typefaces; fonts.Margin = new Thickness(0, 8, 0, 16); fonts.Padding = new Thickness(6);
        fonts.SelectionChanged += (_, _) => AppearanceChanged(); panel.Children.Add(fonts);
        AddSlider(panel, "Text size", fontSize, 15, 26, .5); AddSlider(panel, "Line spacing", leading, 1.1, 1.8, .01); AddSlider(panel, "Text width", measure, 440, 720, 10);
        AddSlider(panel, "Tab size (spaces)", tabSize, BookEditor.MinimumTabSize, BookEditor.MaximumTabSize, 1, TabSizeChanged);
        AddSlider(panel, "Typewriter sound", soundVolume, 0, 1, .05, SoundVolumeChanged);
        System.Windows.Automation.AutomationProperties.SetName(soundVolume, "Typewriter sound volume");
        System.Windows.Automation.AutomationProperties.SetName(tabSize, "Tab size in spaces");
        justify.Content = "Justify paragraphs"; justify.Margin = new Thickness(0, 10, 0, 16); justify.Checked += (_, _) => AppearanceChanged(); justify.Unchecked += (_, _) => AppearanceChanged(); panel.Children.Add(justify);
        panel.Children.Add(Button("Restore reference settings", (_, _) => { appearance = new(); SetAppearanceControls(); ApplyAppearance(); appearanceTimer.Start(); }));
        panel.Children.Add(new TextBlock { Text = "The page takes its proportions and quiet character from Condon & Morse’s 1929 textbook.", FontSize = 11, Foreground = Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 35, 0, 0), LineHeight = 17 });
        SetAppearanceControls();
    }
    void AddSlider(Panel panel, string name, Slider slider, double minimum, double maximum, double tick, Action? changed = null)
    {
        var label = Label(name, 11); label.Margin = new Thickness(0, 6, 0, 8); panel.Children.Add(label);
        slider.Minimum = minimum; slider.Maximum = maximum; slider.TickFrequency = tick; slider.IsSnapToTickEnabled = true; slider.Margin = new Thickness(0, 0, 0, 12);
        slider.ValueChanged += (_, _) => { label.Text = $"{name}    {slider.Value:0.##}"; if (changed is not null) changed(); else AppearanceChanged(); }; panel.Children.Add(slider);
    }
    void SetAppearanceControls()
    {
        bool before = loading; loading = true;
        fonts.SelectedItem = appearance.Font; fontSize.Value = appearance.Size; leading.Value = appearance.Leading; measure.Value = appearance.Measure; tabSize.Value = appearance.TabSize; soundVolume.Value = appearance.SoundVolume; justify.IsChecked = appearance.Justify; source.IsChecked = sourceMode; showCursor.IsChecked = appearance.ShowCursor;
        loading = before;
    }
    void AppearanceChanged()
    {
        if (loading) return;
        appearance = new Appearance(fonts.SelectedItem as string ?? "Old Standard TT", fontSize.Value, leading.Value, measure.Value, justify.IsChecked == true, showCursor.IsChecked == true, TabSize: (int)tabSize.Value, SoundVolume: soundVolume.Value).Clean();
        ApplyAppearance(); appearanceTimer.Stop(); appearanceTimer.Start();
    }
    void CursorVisibilityChanged()
    {
        if (loading) return;
        appearance = appearance with { ShowCursor = showCursor.IsChecked == true };
        editor.CaretBrush = appearance.ShowCursor ? Green : Brushes.Transparent;
        appearanceTimer.Stop(); appearanceTimer.Start();
    }
    void SoundVolumeChanged()
    {
        if (loading) return;
        appearance = appearance with { SoundVolume = soundVolume.Value };
        appearanceTimer.Stop(); appearanceTimer.Start();
    }
    void TabSizeChanged()
    {
        if (loading) return;
        appearance = appearance with { TabSize = (int)tabSize.Value };
        editor.TabSize = appearance.TabSize;
        appearanceTimer.Stop(); appearanceTimer.Start();
    }
    void ApplyAppearance()
    {
        editor.CaretBrush = appearance.ShowCursor ? Green : Brushes.Transparent;
        editor.TabSize = appearance.TabSize;
        editor.SetTypography(sourceMode ? new FontFamily("Consolas") : BookFont(appearance.Font),
            sourceMode ? 15 : appearance.Size, sourceMode ? 1.35 : appearance.Leading, appearance.Justify, sourceMode);
        foreach (Control control in new Control[] { fonts, fontSize, leading, measure, justify }) control.IsEnabled = !sourceMode;
        ResizePage();
    }
    void ResizePage()
    {
        pages.Configure(sourceMode ? 1040 : appearance.Measure + 169,
            sourceMode ? 15 * 1.35 : appearance.Size * appearance.Leading, sourceMode,
            BookFont(appearance.Font), appearance.Size * (18.35 / ReferencePage.FontSize));
        FitPages();
    }
    void FitPages()
    {
        if (pageScroll.ActualWidth <= 0 || pageScroll.ActualHeight <= 0) return;
        double scale = Math.Min(1, Math.Min(pageScroll.ActualWidth / pages.PaperWidth, pageScroll.ActualHeight / PagedEditorSurface.PaperHeight));
        pageScale.ScaleX = pageScale.ScaleY = scale;
    }
    void ToggleAppearance() { appearancePanel.Visibility = appearancePanel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible; ResizePage(); }
    public void TogglePageOnly() => SetPageOnly(!pageOnly);
    public void SetPageOnly(bool value)
    {
        pageOnly = value;
        toolbar.Visibility = status.Visibility = pageOnly ? Visibility.Collapsed : Visibility.Visible;
        toolbarRow.Height = pageOnly ? new GridLength(0) : GridLength.Auto; statusRow.Height = new GridLength(pageOnly ? 0 : 27);
        appearancePanel.Visibility = Visibility.Collapsed; ResizePage(); editor.Focus();
    }

    void LoadDocument(TextDocument next)
    {
        if (next.Path is not null && next.PageHeader is null && pageOptions.TryGetValue(next.Path, out var options))
            next = next with { PageHeader = options.Header, DisplayPageNumber = options.ShowNumber };
        loading = true; document = next; buffer = new(next.Text); editor.Text = buffer.Normalized; buffer.AttachDisplay(editor.Text); editor.IsUndoEnabled = false; editor.IsUndoEnabled = true; editor.CaretIndex = 0;
        sourceMode = new[] { ".c", ".h", ".cpp", ".py", ".js", ".ts", ".json", ".html", ".css", ".rs", ".go", ".ps1" }.Contains(Path.GetExtension(next.Name).ToLowerInvariant());
        source.IsChecked = sourceMode; loading = false; ApplyAppearance(); UpdateTitle(); UpdateCounts();
        notice.Clear();
    }
    void TextChanged(UndoAction action, IReadOnlyList<PlainTextEdit> edits)
    {
        if (loading) return;
        try
        {
            buffer.Update(editor.Text, action, plainChanges: edits);
            document = document with { Text = buffer.Raw };
            UpdateTitle(); statusTimer.Stop(); statusTimer.Start(); recoveryTimer.Stop(); recoveryTimer.Start();
        }
        catch (Exception error)
        {
            // Preserve the visible draft as a new document, leaving its source safe.
            document = document with { Text = editor.Text, Path = null, Fingerprint = null }; buffer = new(editor.Text); buffer.AttachDisplay(editor.Text);
            Dispatcher.BeginInvoke(() => { editor.IsUndoEnabled = false; editor.IsUndoEnabled = true; });
            notice.Show("Draft kept; undo reset. Save a copy.", true, error.Message);
            UpdateTitle(); recoveryTimer.Start();
        }
    }
    void UpdateTitle()
    {
        Title = $"{(document.IsDirty ? "• " : "")}{document.Name} — Typewriter";
        pages.SetHeading(PageHeader(), document.Name.Equals("Quantum mechanics.txt", StringComparison.OrdinalIgnoreCase) ? ReferencePage.Folio : "1", document.DisplayPageNumber);
    }
    string PageHeader() => document.PageHeader ?? (document.Path is null && document.Name.Equals("Untitled.txt", StringComparison.OrdinalIgnoreCase)
        ? "" : Path.GetFileNameWithoutExtension(document.Name).ToUpperInvariant());
    void UpdateCounts()
    {
        int words = 0; bool inWord = false;
        foreach (char c in document.Text) { bool word = !char.IsWhiteSpace(c); if (word && !inWord) words++; inWord = word; }
        counts.Text = $"{words:N0} words";
    }
    async Task PersistRecovery()
    {
        if (recoveryUnavailable) return;
        try { await recovery.Write(document); notice.Clear("Recovery failed. Save your draft."); }
        catch (Exception error) { notice.Show("Recovery failed. Save your draft.", true, error.Message); }
    }
    async Task SaveAppearance()
    {
        try { Directory.CreateDirectory(dataDirectory); await TextDocument.AtomicWrite(Path.Combine(dataDirectory, "appearance.json"), JsonSerializer.SerializeToUtf8Bytes(appearance)); notice.Clear("Settings could not be saved."); }
        catch (Exception error) { notice.Show("Settings could not be saved.", true, error.Message); }
    }

    async Task<bool> Save(bool saveAs = false, bool overwrite = false)
    {
        string? destination = document.Path;
        if (saveAs || destination is null)
        {
            var dialog = new SaveFileDialog { Title = "Save text file", FileName = document.Path ?? document.Name, Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*", OverwritePrompt = true, AddExtension = true, DefaultExt = ".txt" };
            if (dialog.ShowDialog(this) != true) return false;
            destination = dialog.FileName; overwrite = true;
        }
        try { document = await document.Save(destination, overwrite); await SavePageOptions(); notice.Clear(); recoveryTimer.Stop(); await PersistRecovery(); UpdateTitle(); return true; }
        catch (FileConflictException)
        {
            var decision = Choose("The file changed outside Typewriter", "Your draft is still open. Save a copy to keep both versions, or deliberately replace the file on disk.", "Save a copy", "Replace file");
            return decision == 0 ? await Save(true) : decision == 1 && await Save(false, true);
        }
    }
    async Task<bool> GuardChanges()
    {
        if (!document.IsDirty) return true;
        int choice = Choose("Keep your changes?", $"“{document.Name}” has unsaved changes.", "Save changes", "Discard changes");
        return choice == 0 ? await Save() : choice == 1;
    }
    int Choose(string title, string explanation, string primary, string secondary)
    {
        int result = -1;
        var box = new Window { Owner = this, Title = title, Width = 460, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, Background = Paper, FontFamily = FontFamily, FontSize = 13 };
        var body = new StackPanel { Margin = new Thickness(26) }; box.Content = body;
        body.Children.Add(new TextBlock { Text = explanation, TextWrapping = TextWrapping.Wrap, Foreground = Ink, LineHeight = 21, Margin = new Thickness(0, 0, 0, 25) });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right }; body.Children.Add(buttons);
        var cancel = Button("Cancel", (_, _) => box.Close()); cancel.IsCancel = true; buttons.Children.Add(cancel);
        buttons.Children.Add(Button(secondary, (_, _) => { result = 1; box.Close(); }));
        var commit = Button(primary, (_, _) => { result = 0; box.Close(); }); commit.Background = Brush("#DDE5D2"); buttons.Children.Add(commit);
        box.ShowDialog(); return result;
    }
    async Task RunCommand(string command)
    {
        if (busy) return;
        busy = true; editor.IsReadOnly = true; fileButtons.ForEach(b => b.IsEnabled = false);
        try
        {
            if (command == "save" || command == "save-as") await Save(command == "save-as");
            else if (await GuardChanges())
            {
                TextDocument? next = null;
                if (command == "new") next = new();
                else if (command == "open")
                {
                    var dialog = new OpenFileDialog { Title = "Open a text file", Filter = "Text and source files|*.txt;*.c;*.h;*.cpp;*.py;*.js;*.ts;*.md|All files|*.*", CheckFileExists = true };
                    if (dialog.ShowDialog(this) == true) next = await TextDocument.Open(dialog.FileName);
                }
                if (next is not null) { recoveryTimer.Stop(); LoadDocument(next); await PersistRecovery(); }
            }
        }
        catch (Exception error) { notice.Show(command is "save" or "save-as" ? "Save failed. Your draft is still open." : "Could not open the file.", true, error.Message); }
        finally { busy = false; editor.IsReadOnly = false; fileButtons.ForEach(b => b.IsEnabled = true); editor.Focus(); }
    }
    async void WindowClosing(object? sender, CancelEventArgs args)
    {
        if (closingAllowed) return;
        args.Cancel = true; if (busy) return; busy = true; editor.IsReadOnly = true;
        try
        {
            if (!discardOnClose && !await GuardChanges()) return;
            recoveryTimer.Stop(); statusTimer.Stop(); appearanceTimer.Stop();
            await SaveAppearance();
            if (!recoveryUnavailable) await recovery.Write(document with { SavedText = document.Text });
            closingAllowed = true; Close();
        }
        catch (Exception error) { notice.Show("Could not close safely. Save your draft.", true, error.Message); }
        finally { discardOnClose = false; busy = false; editor.IsReadOnly = false; }
    }
    void ShowFind() { findBar.Visibility = Visibility.Visible; if (editor.SelectionLength > 0 && editor.SelectedText.Length < 200) find.Text = editor.SelectedText; find.Focus(); find.SelectAll(); }
    void FindNext()
    {
        if (find.Text.Length == 0) return;
        string text = editor.Text; int from = Math.Min(text.Length, editor.SelectionStart + editor.SelectionLength);
        int found = text.IndexOf(find.Text, from, StringComparison.OrdinalIgnoreCase); if (found < 0) found = text.IndexOf(find.Text, StringComparison.OrdinalIgnoreCase);
        notice.Clear("No matching text found.");
        if (found < 0) { notice.Show("No matching text found."); return; }
        editor.Select(found, find.Text.Length); editor.Focus(); editor.RevealSelection();
    }
    async void KeyPressed(object sender, KeyEventArgs args)
    {
        if (args.Key == Key.F11) { TogglePageOnly(); args.Handled = true; return; }
        if (args.Key == Key.F3) { FindNext(); args.Handled = true; return; }
        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return;
        if (args.Key == Key.E) { OpenSettings(); args.Handled = true; return; }
        if (args.Key == Key.F) { ShowFind(); args.Handled = true; return; }
        string? action = args.Key switch { Key.N => "new", Key.O => "open", Key.S => Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? "save-as" : "save", _ => null };
        if (action is not null) { args.Handled = true; await RunCommand(action); }
    }

    void OpenSettings()
    {
        if (settingsWindow is not null) { settingsWindow.Activate(); return; }
        string Number(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
        var values = new Dictionary<string, string> {
            ["File name"] = document.Name, ["Page header"] = PageHeader(),
            ["Display page number"] = document.DisplayPageNumber.ToString().ToLowerInvariant(), ["Source text"] = sourceMode.ToString().ToLowerInvariant(),
            ["Show text cursor"] = appearance.ShowCursor.ToString().ToLowerInvariant(), ["Text size"] = Number(appearance.Size),
            ["Line spacing"] = Number(appearance.Leading), ["Text width"] = Number(appearance.Measure), ["Tab size (spaces)"] = appearance.TabSize.ToString(CultureInfo.InvariantCulture),
            ["Typewriter sound"] = Number(appearance.SoundVolume), ["Justify paragraphs"] = appearance.Justify.ToString().ToLowerInvariant()
        };
        settingsWindow = new SettingsWindow(this, values, appearance.Font, SaveSettings);
        settingsWindow.Closed += (_, _) => { settingsWindow = null; Activate(); editor.Focus(); };
        settingsWindow.Show();
    }

    async void SaveSettings(Dictionary<string, string> values, string font)
    {
        bool Boolean(string key, bool old) => bool.TryParse(values[key].Trim(), out bool parsed) ? parsed : old;
        double Number(string key, double old, double min, double max) => double.TryParse(values[key].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) && double.IsFinite(parsed) && parsed >= min && parsed <= max ? parsed : old;
        string name = values["File name"].Trim();
        if (name.Length > 0 && name != "." && name != ".." && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && name != document.Name)
            document = document with { Name = name, Path = null, Fingerprint = null };
        document = document with { PageHeader = values["Page header"], DisplayPageNumber = Boolean("Display page number", document.DisplayPageNumber) };
        sourceMode = Boolean("Source text", sourceMode);
        double tab = Number("Tab size (spaces)", appearance.TabSize, BookEditor.MinimumTabSize, BookEditor.MaximumTabSize);
        appearance = appearance with { Font = font, Size = Number("Text size", appearance.Size, 15, 26), Leading = Number("Line spacing", appearance.Leading, 1.1, 1.8),
            Measure = Number("Text width", appearance.Measure, 440, 720), TabSize = tab == Math.Truncate(tab) ? (int)tab : appearance.TabSize,
            SoundVolume = Number("Typewriter sound", appearance.SoundVolume, 0, 1), Justify = Boolean("Justify paragraphs", appearance.Justify), ShowCursor = Boolean("Show text cursor", appearance.ShowCursor) };
        SetAppearanceControls(); ApplyAppearance(); UpdateTitle();
        await SaveAppearance(); await SavePageOptions(); await PersistRecovery();
    }

    async Task SavePageOptions()
    {
        if (document.Path is null) return;
        try {
            pageOptions[document.Path] = new(document.PageHeader, document.DisplayPageNumber);
            Directory.CreateDirectory(dataDirectory);
            await TextDocument.AtomicWrite(Path.Combine(dataDirectory, "pages.json"), JsonSerializer.SerializeToUtf8Bytes(pageOptions));
        } catch (Exception error) { notice.Show("Settings could not be saved.", true, error.Message); }
    }
}
