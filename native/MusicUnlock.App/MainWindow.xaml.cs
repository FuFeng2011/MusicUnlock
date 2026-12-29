using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using MusicUnlock.Core;
using IOPath = System.IO.Path;
using WpfPath = System.Windows.Shapes.Path;

namespace MusicUnlock.App;

public partial class MainWindow : Window
{
    private static readonly string[] QqExtensions =
    {
        "mgg", "mgg0", "mggl", "mgg1", "mflac", "mflac0", "mflac1", "mmp4", "qmcflac", "qmcogg",
        "qmc0", "qmc2", "qmc3", "qmc4", "qmc6", "qmc8", "bkcmp3", "bkcm4a", "bkcflac", "bkcwav",
        "bkcape", "bkcogg", "bkcwma", "tkm", "666c6163", "6d7033", "6f6767", "6d3461", "776176"
    };
    private static readonly string[] KnownExtensions =
        new[] { "ncm", "kgm", "kgma", "kge", "vpr", "kgg", "kwm", "xm", "x2m", "x3m" }.Concat(QqExtensions).ToArray();
    private static readonly HashSet<string> KnownSet = new(KnownExtensions, StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> FakeSuffixes = new(StringComparer.OrdinalIgnoreCase) { "mp3", "flac", "ogg", "m4a", "aac", "wav", "dff" };

    private readonly Queue<string> _queue = new();
    private readonly string[] _initialArgs;
    private readonly string _configPath = IOPath.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MusicUnlock", "config.json");
    private readonly DispatcherTimer _flashTimer;
    private readonly DispatcherTimer _copyTimer;
    private string _outDir;
    private string? _flashMessage;
    private bool _busy;
    private Button? _lastTrigger;
    private int _total, _done, _ok, _fail;

    public MainWindow(string[] args)
    {
        InitializeComponent();
        Title = "音乐解锁 " + MusicUnlockEngine.Version;
        InfoText.Document = BuildInfoDocument();
        _initialArgs = args ?? Array.Empty<string>();
        _outDir = LoadInitialOutDir();
        ShowSavePath();

        _flashTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _flashTimer.Tick += (_, _) =>
        {
            _flashTimer.Stop();
            _flashMessage = null;
            ShowSummary();
        };
        _copyTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _copyTimer.Tick += (_, _) =>
        {
            _copyTimer.Stop();
            CopyBtn.Content = "复制Agent接入指令";
        };
        ModalCard.Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 6, Direction = 270, Opacity = 0.24, Color = Colors.Black, RenderingBias = RenderingBias.Performance };
        ApplyChrome();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        TitleBar.Apply(this, Theme.IsDark);
        var source = PresentationSource.FromVisual(this) as System.Windows.Interop.HwndSource;
        source?.AddHook(OnWindowMessage);
    }

    private IntPtr OnWindowMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WmSettingChange = 0x001A;
        const int WmGetMinMaxInfo = 0x0024;
        if (msg == WmGetMinMaxInfo && lParam != IntPtr.Zero) TitleBar.FitMaximizedBounds(hwnd, lParam);
        if (msg == WmSettingChange)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                Theme.Refresh(this);
                ApplyChrome();
            }));
        }
        return IntPtr.Zero;
    }

    private void ApplyChrome()
    {
        if (Theme.IsDark)
        {
            Card.Effect = null;
        }
        else
        {
            Card.Effect = new DropShadowEffect { BlurRadius = 10, ShadowDepth = 2, Direction = 270, Opacity = 0.08, Color = Colors.Black, RenderingBias = RenderingBias.Performance };
        }
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximizeClick(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void OnCloseWindowClick(object sender, RoutedEventArgs e) => Close();

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        UpdateWindowStateVisuals();
    }

    private void UpdateWindowStateVisuals()
    {
        if (MaximizeButton is null) return;
        bool maximized = WindowState == WindowState.Maximized;
        MaximizeButton.Content = maximized ? "\uE923" : "\uE922";
        MaximizeButton.ToolTip = maximized ? "还原" : "最大化";
        AutomationProperties.SetName(MaximizeButton, maximized ? "还原" : "最大化");
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        UpdateWindowStateVisuals();
        AdjustModalLayout();
        var paths = _initialArgs.Where(a => !string.IsNullOrWhiteSpace(a)).ToArray();
        if (paths.Length > 0) AddFiles(paths);
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _flashTimer.Stop();
        _copyTimer.Stop();
    }

    private void OnWindowSizeChanged(object sender, SizeChangedEventArgs e)
    {
        AdjustModalLayout();
    }

    private void AdjustModalLayout()
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        // Match the original page: card content is 704 wide, centered in the available viewport, with a reserve for the thin scrollbar.
        if (PageScroll.ActualWidth > 0) PageFrame.Width = Math.Min(704, Math.Max(240, PageScroll.ActualWidth - 96));
        ModalCard.Width = Math.Max(280, Math.Min(680, ActualWidth - 80));
        InfoText.MaxHeight = Math.Max(140, ActualHeight - 223);
    }

    // ---- Saved output folder ----

    private static string DefaultOutDir()
    {
        string music = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
        if (string.IsNullOrWhiteSpace(music)) music = IOPath.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Music");
        return IOPath.Combine(music, "音乐解锁");
    }

    private string LoadInitialOutDir()
    {
        try
        {
            if (File.Exists(_configPath))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(_configPath));
                if (doc.RootElement.TryGetProperty("out_dir", out var value) && value.ValueKind == JsonValueKind.String)
                {
                    string? saved = value.GetString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(saved) && IOPath.IsPathFullyQualified(saved) && !File.Exists(saved))
                    {
                        string full = IOPath.GetFullPath(saved);
                        Directory.CreateDirectory(full);
                        return full;
                    }
                }
            }
        }
        catch (Exception)
        {
            // A missing or unreadable preference falls back to the default music folder.
        }
        string fallback = DefaultOutDir();
        try { Directory.CreateDirectory(fallback); } catch (Exception) { }
        return fallback;
    }

    private void SaveOutDir(string dir)
    {
        Directory.CreateDirectory(IOPath.GetDirectoryName(_configPath)!);
        File.WriteAllText(_configPath, JsonSerializer.Serialize(new { out_dir = dir }), new UTF8Encoding(false));
    }

    private void ShowSavePath()
    {
        SavePath.Text = _outDir;
        SavePath.ToolTip = _outDir;
    }

    private void OnPickClick(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var dialog = new OpenFolderDialog { Title = "选择保存位置", Multiselect = false };
        if (Directory.Exists(_outDir)) dialog.InitialDirectory = _outDir;
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            string chosen = dialog.FolderName.Trim();
            if (string.IsNullOrWhiteSpace(chosen) || !IOPath.IsPathFullyQualified(chosen) || File.Exists(chosen)) throw new IOException();
            string full = IOPath.GetFullPath(chosen);
            Directory.CreateDirectory(full);
            SaveOutDir(full);
            _outDir = full;
            ShowSavePath();
        }
        catch (Exception)
        {
            Flash("无法保存到这个文件夹，请换一个试试");
        }
    }

    // ---- Picking, dragging and the queue ----

    private static string FormatExtension(string name)
    {
        var parts = IOPath.GetFileName(name).ToLowerInvariant().Split('.').ToList();
        while (parts.Count > 2 && FakeSuffixes.Contains(parts[^1]) && KnownSet.Contains(parts[^2])) parts.RemoveAt(parts.Count - 1);
        return parts.Count > 1 ? parts[^1] : "";
    }

    private void OnDropClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "选择加密音乐", Multiselect = true, CheckFileExists = true };
        string all = string.Join(";", KnownExtensions.Select(x => "*." + x).Concat(FakeSuffixes.Select(x => "*." + x)));
        dialog.Filter = "加密音乐|" + all + "|所有文件|*.*";
        if (dialog.ShowDialog(this) == true) AddFiles(dialog.FileNames);
    }

    private void UpdateDrag(DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
            DropZone.Tag = "drag";
        }
        else
        {
            e.Effects = DragDropEffects.None;
            DropZone.Tag = null;
        }
        e.Handled = true;
    }

    private void OnDragEnter(object sender, DragEventArgs e) => UpdateDrag(e);
    private void OnDragOver(object sender, DragEventArgs e) => UpdateDrag(e);

    private void OnDragLeave(object sender, DragEventArgs e)
    {
        Point p = e.GetPosition(this);
        if (p.X <= 0 || p.Y <= 0 || p.X >= ActualWidth || p.Y >= ActualHeight) DropZone.Tag = null;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        DropZone.Tag = null;
        e.Handled = true;
        if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] paths) AddFiles(paths);
    }

    private void AddFiles(IEnumerable<string> paths)
    {
        var accepted = new List<string>();
        foreach (string path in paths)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) continue;
            if (KnownSet.Contains(FormatExtension(path))) accepted.Add(path);
        }
        if (accepted.Count == 0)
        {
            Flash("没有找到支持的加密音乐文件");
            return;
        }
        foreach (string path in accepted) _queue.Enqueue(path);
        if (!_busy) _ = PumpAsync();
    }

    private async Task PumpAsync()
    {
        _busy = true;
        ClearFlash();
        UpdateControls();
        try
        {
            while (_queue.Count > 0)
            {
                string path = _queue.Dequeue();
                string name = IOPath.GetFileName(path);
                string ext = FormatExtension(name);
                string outDir = _outDir;
                _total++;
                FileRow row = AddRow(name, ext);
                ShowSummary();
                UpdateControls();

                byte[] data;
                try
                {
                    data = await File.ReadAllBytesAsync(path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _done++; _fail++;
                    row.MarkError("无法读取这个文件。请确认它还在原来的位置，再重新拖入一次。");
                    ShowSummary();
                    continue;
                }

                try
                {
                    ConversionResult result = await Task.Run(() => MusicUnlockEngine.Convert(data, name, outDir));
                    _done++; _ok++;
                    row.MarkSuccess(result);
                }
                catch (MusicUnlockException ex)
                {
                    _done++; _fail++;
                    row.MarkError(FriendlyMessage(ex));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _done++; _fail++;
                    row.MarkError("无法保存到这个文件夹。请更改保存位置后再试一次。");
                }
                catch (Exception)
                {
                    _done++; _fail++;
                    row.MarkError("解密失败，请重试");
                }
                ShowSummary();
                UpdateControls();
            }
        }
        finally
        {
            _busy = false;
            ShowSummary();
            UpdateControls();
        }
    }

    private static string FriendlyMessage(MusicUnlockException ex)
    {
        string m = ex.Message;
        if (m.StartsWith("酷狗密钥库读取失败", StringComparison.Ordinal)) return "酷狗密钥库读取失败。请先打开酷狗，重新下载这首歌后再试一次。";
        if (m.StartsWith("酷狗动态密钥解析失败", StringComparison.Ordinal)) return "酷狗的密钥解析失败。请重新下载这首歌，再试一次。";
        if (m.StartsWith("QQ 音乐密钥或密文无效", StringComparison.Ordinal)) return "这个 QQ 音乐文件的密钥不正确，或文件已损坏。请重新下载后再试一次。";
        if (m.StartsWith("喜马拉雅 XM 解密失败", StringComparison.Ordinal)) return "这个喜马拉雅文件解密失败，可能已损坏。请重新下载后再试一次。";
        return m;
    }

    // ---- Rows and progress ----

    private FileRow AddRow(string name, string ext)
    {
        var row = new FileRow(name, ext.ToUpperInvariant());
        ListPanel.Children.Add(row.Root);
        ListPanel.Visibility = Visibility.Visible;

        if (SystemParameters.ClientAreaAnimation)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var shift = new TranslateTransform(0, 6);
            row.Root.RenderTransform = shift;
            row.Root.Opacity = 0;
            row.Root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, new Duration(TimeSpan.FromMilliseconds(220))) { EasingFunction = ease });
            shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(6, 0, new Duration(TimeSpan.FromMilliseconds(250))) { EasingFunction = ease });
        }
        row.Root.BringIntoView();
        return row;
    }

    private void UpdateControls()
    {
        PickBtn.IsEnabled = !_busy;
        OpenBtn.IsEnabled = _ok > 0;
        ClearBtn.IsEnabled = !_busy && _total > 0;
    }

    private void Flash(string message)
    {
        _flashMessage = message;
        SummaryText.Inlines.Clear();
        SummaryText.Inlines.Add(TextRun(message, "ErrBrush"));
        SummaryText.Visibility = Visibility.Visible;
        _flashTimer.Stop();
        _flashTimer.Start();
    }

    private void ClearFlash()
    {
        _flashTimer.Stop();
        _flashMessage = null;
    }

    private void ShowSummary()
    {
        if (_flashMessage is not null) return;
        SummaryText.Inlines.Clear();
        if (_total == 0)
        {
            SummaryText.Visibility = Visibility.Collapsed;
            return;
        }
        SummaryText.Visibility = Visibility.Visible;
        int waiting = _total - _done;
        SummaryText.Inlines.Add(TextRun("共 ", "SubBrush"));
        SummaryText.Inlines.Add(TextRun(_total.ToString(), "TxtBrush", true));
        SummaryText.Inlines.Add(TextRun(" 个 · 成功 ", "SubBrush"));
        SummaryText.Inlines.Add(TextRun(_ok.ToString(), "OkBrush", true));
        SummaryText.Inlines.Add(TextRun(" · 失败 ", "SubBrush"));
        SummaryText.Inlines.Add(TextRun(_fail.ToString(), _fail > 0 ? "ErrBrush" : "SubBrush", _fail > 0));
        if (waiting > 0)
        {
            SummaryText.Inlines.Add(TextRun(" · 解密中 ", "SubBrush"));
            SummaryText.Inlines.Add(TextRun(waiting.ToString(), "TxtBrush", true));
        }
    }

    private static Run TextRun(string text, string brushKey, bool semibold = false)
    {
        var run = new Run(text);
        run.SetResourceReference(TextElement.ForegroundProperty, brushKey);
        if (semibold) run.FontWeight = FontWeights.SemiBold;
        return run;
    }

    private void OnClearClick(object sender, RoutedEventArgs e)
    {
        if (_busy || _total == 0) return;
        ListPanel.Children.Clear();
        ListPanel.Visibility = Visibility.Collapsed;
        _total = _done = _ok = _fail = 0;
        ClearFlash();
        ShowSummary();
        UpdateControls();
    }

    private void OnOpenClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_outDir);
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + _outDir + "\"") { UseShellExecute = true });
        }
        catch (Exception)
        {
            Flash("无法打开文件夹，请手动打开保存位置");
        }
    }

    private sealed class FileRow
    {
        public readonly Border Root;
        private readonly TextBlock _status;
        private readonly Grid _state;

        public FileRow(string name, string extension)
        {
            Root = new Border
            {
                CornerRadius = new CornerRadius(6),
                MinHeight = 60,
                Padding = new Thickness(14, 9, 14, 9),
                Margin = new Thickness(0, 0, 0, 8),
                ToolTip = name,
            };
            Root.SetResourceReference(Border.BackgroundProperty, "RowBrush");

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var badge = new Border
            {
                MinWidth = 52,
                Padding = new Thickness(10, 5, 10, 5),
                CornerRadius = new CornerRadius(4),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Left,
            };
            badge.SetResourceReference(Border.BackgroundProperty, "BadgeBgBrush");
            var badgeText = new TextBlock { Text = extension, FontSize = 12, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center };
            badgeText.SetResourceReference(TextBlock.ForegroundProperty, "BadgeTxtBrush");
            badge.Child = badgeText;
            grid.Children.Add(badge);

            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 12, 0) };
            info.SetValue(Grid.ColumnProperty, 1);
            var fileName = new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap };
            fileName.SetResourceReference(TextBlock.ForegroundProperty, "TxtBrush");
            _status = new TextBlock { Text = "解密中…", FontSize = 13, Margin = new Thickness(0, 1, 0, 0), TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis };
            _status.SetResourceReference(TextBlock.ForegroundProperty, "SubBrush");
            info.Children.Add(fileName);
            info.Children.Add(_status);
            grid.Children.Add(info);

            _state = new Grid { Width = 20, Height = 20, VerticalAlignment = VerticalAlignment.Center };
            _state.SetValue(Grid.ColumnProperty, 2);
            _state.Children.Add(MakeSpinner(SystemParameters.ClientAreaAnimation));
            grid.Children.Add(_state);
            Root.Child = grid;
        }

        public void MarkSuccess(ConversionResult result)
        {
            _status.TextWrapping = TextWrapping.NoWrap;
            _status.TextTrimming = TextTrimming.CharacterEllipsis;
            _status.Text = "已保存为 " + result.Name + (result.Cover is not null ? "（含封面）" : "");
            _status.SetResourceReference(TextBlock.ForegroundProperty, "OkBrush");
            _status.ToolTip = _status.Text;
            _state.Children.Clear();
            _state.Children.Add(MakeCheck());
        }

        public void MarkError(string message)
        {
            Root.SetResourceReference(Border.BackgroundProperty, "ErrSoftBrush");
            _status.TextWrapping = TextWrapping.Wrap;
            _status.TextTrimming = TextTrimming.None;
            _status.Text = message;
            _status.SetResourceReference(TextBlock.ForegroundProperty, "ErrBrush");
            _state.Children.Clear();
            _state.Children.Add(MakeWarning());
        }

        private static Grid MakeSpinner(bool animate)
        {
            var host = new Grid { Width = 20, Height = 20 };
            var track = new Ellipse { Width = 20, Height = 20, StrokeThickness = 2 };
            track.SetResourceReference(Shape.StrokeProperty, "RingTrackBrush");
            var arc = new WpfPath { Data = Geometry.Parse("M 10,1 A 9,9 0 0 1 19,10"), StrokeThickness = 2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            arc.SetResourceReference(Shape.StrokeProperty, "AccentBrush");
            host.Children.Add(track);
            host.Children.Add(arc);
            var rotate = new RotateTransform(0, 10, 10);
            host.RenderTransform = rotate;
            if (animate) rotate.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, new Duration(TimeSpan.FromMilliseconds(800))) { RepeatBehavior = RepeatBehavior.Forever });
            return host;
        }

        private static Grid MakeCheck()
        {
            var host = new Grid { Width = 20, Height = 20 };
            var ring = new Ellipse { Width = 17, Height = 17, StrokeThickness = 2 };
            ring.SetResourceReference(Shape.StrokeProperty, "OkBrush");
            var tick = new WpfPath { Data = Geometry.Parse("M 6,10.5 L 8.8,13.3 L 14.5,7.7"), StrokeThickness = 2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
            tick.SetResourceReference(Shape.StrokeProperty, "OkBrush");
            host.Children.Add(ring);
            host.Children.Add(tick);
            return host;
        }

        private static Grid MakeWarning()
        {
            var host = new Grid { Width = 20, Height = 20 };
            var ring = new Ellipse { Width = 17, Height = 17, StrokeThickness = 2 };
            ring.SetResourceReference(Shape.StrokeProperty, "ErrBrush");
            var line = new WpfPath { Data = Geometry.Parse("M 10,5.5 L 10,11"), StrokeThickness = 2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            line.SetResourceReference(Shape.StrokeProperty, "ErrBrush");
            var dot = new Ellipse { Width = 2, Height = 2, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 14, 0, 0) };
            dot.SetResourceReference(Shape.FillProperty, "ErrBrush");
            host.Children.Add(ring);
            host.Children.Add(line);
            host.Children.Add(dot);
            return host;
        }
    }

    // ---- Read-only help, Agent setup and about page ----

    private const string ProjectUrl = "https://github.com/FuFeng2011/MusicUnlock";
    private const string AuthorName = "扶风";

    private static FlowDocument BuildInfoDocument()
    {
        var document = new FlowDocument
        {
            PagePadding = new Thickness(0),
            ColumnWidth = double.PositiveInfinity,
            ColumnGap = 0,
            FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI"),
            FontSize = 14,
            TextAlignment = TextAlignment.Left,
        };

        void AddSection(string title, bool first)
        {
            var heading = new Paragraph(new Run(title))
            {
                FontSize = 16,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, first ? 0 : 24, 0, 0),
            };
            heading.SetResourceReference(TextElement.ForegroundProperty, "AccentBrush");
            document.Blocks.Add(heading);
        }

        void AddLine(string text, double top, bool secondary = false, bool semibold = false, double lineHeight = 23)
        {
            var paragraph = new Paragraph(new Run(text))
            {
                FontWeight = semibold ? FontWeights.SemiBold : FontWeights.Normal,
                Margin = new Thickness(0, top, 0, 0),
                LineHeight = lineHeight,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            };
            paragraph.SetResourceReference(TextElement.ForegroundProperty, secondary ? "SubBrush" : "TxtBrush");
            document.Blocks.Add(paragraph);
        }

        AddSection("疑难解答", true);
        AddLine("遇到下面这些提示，按对应步骤做一次，再重新拖入文件。", 6, true);
        AddLine("酷狗：找不到密钥库，或没有这首歌的密钥", 16, false, true, 22);
        AddLine("先用酷狗音乐把这首歌下载到电脑上。下载期间不要清理酷狗的下载和缓存，下载完成后回来把原来的文件重新拖进窗口。", 4, true);
        AddLine("QQ 音乐：这个文件里没有自带密钥", 16, false, true, 22);
        AddLine("先用 QQ 音乐把这首歌下载到电脑上，下载完成后回来把原来的文件重新拖进窗口。", 4, true);
        AddLine("QQ 音乐：最新版加密文件解不开", 16, false, true, 22);
        AddLine("这类文件需要 QQ 音乐本机的密钥。请用 QQ 音乐下载这首歌，再从下载好的文件重新试一次；如果仍提示失败，说明这个文件暂时无法离线解开。", 4, true);
        AddLine("提示解密失败，或解出来的文件播不了", 16, false, true, 22);
        AddLine("确认文件来自上面这些音乐软件，没有被改名、压缩或截断。重新下载一次，再把新文件拖进窗口。", 4, true);

        AddSection("Agent 接入", false);
        AddLine("把下面这段发给任意 AI，它会自动添加音乐解锁技能。", 6, true);
        var setup = new Paragraph
        {
            FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"),
            FontSize = 13,
            LineHeight = 21,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            Margin = new Thickness(0, 12, 0, 0),
        };
        setup.SetResourceReference(TextElement.ForegroundProperty, "TxtBrush");
        string[] lines = ReadAgentSetup().Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            if (i > 0) setup.Inlines.Add(new LineBreak());
            setup.Inlines.Add(new Run(lines[i]));
        }
        document.Blocks.Add(setup);

        AddSection("版本号", false);
        AddLine(MusicUnlockEngine.Version, 6, false, true);
        AddLine("GitHub：" + ProjectUrl, 12);
        AddLine("作者：" + AuthorName, 4);
        return document;
    }

    private static string AgentCompanionDirectory => IOPath.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MusicUnlock", "Agent-" + MusicUnlockEngine.Version);

    /// <summary>Materializes the embedded skill launcher and CLI only when the Agent feature is used.</summary>
    private static string EnsureAgentCompanion()
    {
        string root = AgentCompanionDirectory;
        string scripts = IOPath.Combine(root, "agent-skill", "scripts");
        Directory.CreateDirectory(scripts);
        ExtractAgentResource("MusicUnlock.AgentCli.exe", IOPath.Combine(root, "MusicUnlock.Cli.exe"));
        ExtractTextResource("MusicUnlock.AgentSkill.SKILL.md", IOPath.Combine(root, "agent-skill", "SKILL.md"));
        ExtractTextResource("MusicUnlock.AgentSkill.run.ps1", IOPath.Combine(scripts, "run.ps1"));
        string pointerDir = IOPath.GetDirectoryName(root)!;
        Directory.CreateDirectory(pointerDir);
        File.WriteAllText(IOPath.Combine(pointerDir, "AgentDir.txt"), root, new UTF8Encoding(false));
        return root;
    }

    private static void ExtractAgentResource(string resource, string destination)
    {
        using Stream? source = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource);
        if (source is null) throw new InvalidOperationException("内置的 Agent 组件缺失");
        if (File.Exists(destination) && new FileInfo(destination).Length == source.Length) return;
        string temporary = destination + ".tmp";
        try
        {
            using (var target = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None)) source.CopyTo(target);
            File.Move(temporary, destination, true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private static void ExtractTextResource(string resource, string destination)
    {
        using Stream? source = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource);
        if (source is null) throw new InvalidOperationException("内置的 Agent 技能文件缺失");
        using var reader = new StreamReader(source, Encoding.UTF8, true);
        string text = reader.ReadToEnd();
        if (!File.Exists(destination) || File.ReadAllText(destination, Encoding.UTF8) != text) File.WriteAllText(destination, text, new UTF8Encoding(false));
    }

    private static string ReadAgentSetup(bool materialize = false)
    {
        using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("MusicUnlock.AgentSetup.txt");
        if (stream is null) return "";
        using var reader = new StreamReader(stream, Encoding.UTF8, true);
        string text = reader.ReadToEnd().TrimEnd();
        string appDir = materialize ? EnsureAgentCompanion() : AgentCompanionDirectory;
        return text.Replace("{{APP_DIR}}", appDir, StringComparison.Ordinal);
    }

    private void OnInfoClick(object sender, RoutedEventArgs e)
    {
        _lastTrigger = InfoButton;
        ResetCopyFeedback();
        _ = Task.Run(() => { try { EnsureAgentCompanion(); } catch (Exception) { } });
        AdjustModalLayout();
        ModalOverlay.Visibility = Visibility.Visible;
        InfoText.ScrollToHome();
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            CopyBtn.Focus();
            InfoText.ScrollToHome();
        }));
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => CloseModal();

    private void OnBackdropMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, ModalOverlay)) CloseModal();
    }

    private void CloseModal()
    {
        if (ModalOverlay.Visibility != Visibility.Visible) return;
        ModalOverlay.Visibility = Visibility.Collapsed;
        ResetCopyFeedback();
        _lastTrigger?.Focus();
    }

    private void ResetCopyFeedback()
    {
        _copyTimer.Stop();
        CopyBtn.Content = "复制Agent接入指令";
    }

    private void OnCopyClick(object sender, RoutedEventArgs e) => CopyAgentSetupAsync();

    private async void CopyAgentSetupAsync()
    {
        string text;
        try
        {
            text = await Task.Run(() => ReadAgentSetup(true));
        }
        catch (Exception)
        {
            CopyBtn.Content = "准备失败，请重试";
            return;
        }
        bool copied = false;
        for (int attempt = 0; attempt < 4 && !copied; attempt++)
        {
            try
            {
                Clipboard.SetText(text);
                copied = true;
            }
            catch (COMException)
            {
                await Task.Delay(80);
            }
            catch (Exception)
            {
                break;
            }
        }
        if (copied)
        {
            CopyBtn.Content = "已复制";
            _copyTimer.Stop();
            _copyTimer.Start();
        }
        else
        {
            InfoText.Focus();
            CopyBtn.Content = "请手动复制";
        }
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (ModalOverlay.Visibility != Visibility.Visible) return;
        if (e.Key == Key.Escape)
        {
            CloseModal();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Tab)
        {
            var order = new List<UIElement> { InfoText, CopyBtn, CloseBtn };
            UIElement? focused = Keyboard.FocusedElement as UIElement;
            int current = focused is null ? -1 : order.IndexOf(focused);
            bool back = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            UIElement next = back
                ? (current <= 0 ? order[^1] : order[current - 1])
                : (current < 0 || current == order.Count - 1 ? order[0] : order[current + 1]);
            next.Focus();
            e.Handled = true;
        }
    }
}
