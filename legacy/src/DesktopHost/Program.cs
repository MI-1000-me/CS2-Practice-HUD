using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using PracticeHud.Shared;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using Button = System.Windows.Controls.Button;
using TextBox = System.Windows.Controls.TextBox;
using CheckBox = System.Windows.Controls.CheckBox;
using FontFamily = System.Windows.Media.FontFamily;

namespace PracticeHud.DesktopHost;

public sealed class HudConfig
{
    public bool GameBar { get; set; }
    public bool FollowJumpBindings { get; set; } = true;
    public bool AutoThreshold { get; set; } = true;
    public string Uncertain { get; set; } = "#E9B949";
    public double Left { get; set; } = 45;
    public double Top { get; set; } = 220;
    public double Scale { get; set; } = 1;
    public double Opacity { get; set; } = 0.82;
    public int FeedbackMs { get; set; } = 650;
    public string Background { get; set; } = "#101318";
    public string Pressed { get; set; } = "#E6E9EE";
    public string Good { get; set; } = "#31B86A";
    public string Bad { get; set; } = "#EE5353";
    public bool ShowKeys { get; set; } = true;
    public bool ShowSpeed { get; set; } = true;
    public bool ShowRate { get; set; } = true;
    public Dictionary<string, double> WeaponThresholds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

internal static class Native
{
    [DllImport("user32.dll")] internal static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint id);
    [DllImport("user32.dll")] internal static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] internal static extern int SetWindowLong(IntPtr hwnd, int index, int value);
    internal static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;
    internal static bool GameFocused()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return false;
        GetWindowThreadProcessId(hwnd, out var pid);
        try { using var process = Process.GetProcessById((int)pid); return process.ProcessName.Equals("cs2", StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }
}

public sealed class HudWindow : Window
{
    private readonly HudConfig _config;
    private readonly ShotClassifier _classifier = new();
    private readonly Dictionary<string, Border> _keys = new();
    private Grid? _keyGrid;
    private readonly TextBlock _speed = new() { FontSize = 14, Foreground = Brushes.White };
    private readonly TextBlock _rate = new() { FontSize = 14, Foreground = Brushes.White };
    private readonly DispatcherTimer _timer;
    private readonly string _configPath;
    private string? _session;
    private DateTime _lastMessage = DateTime.MinValue;
    private DateTime _feedbackUntil = DateTime.MinValue;
    private ShotVerdict _lastVerdict = ShotVerdict.Excluded;
    private double _currentSpeed;
    private readonly WidgetBridge _widget = new();
    private readonly bool _startedByWidget;
    private long _widgetDeadline;
    private readonly WheelInput _wheel = new();
    private KeyLayout _layout;
    private string _lastAssessment = "暂无";
    private GameMessage? _pendingShot;
    private readonly Queue<double> _shotLatencies = new();
    private CancellationTokenSource _stop = new();

    public HudWindow(HudConfig config, string configPath, bool startedByWidget=false)
    {
        _startedByWidget = startedByWidget;
        _widgetDeadline = Environment.TickCount64 + 15000;
        _config = config; _configPath = configPath;
        _layout = config.FollowJumpBindings ? WheelInput.LoadLayout() : KeyLayout.Standard;
        Title = "CS2 Practice HUD";
        Width = 215 * config.Scale; Height = 252 * config.Scale; Left = config.Left; Top = config.Top;
        WindowStyle = WindowStyle.None; AllowsTransparency = true;
        Background = Brushes.Transparent; ShowInTaskbar = false;
        ShowActivated = false; Topmost = true; ResizeMode = ResizeMode.NoResize;
        IsHitTestVisible = false;
        Content = BuildLayout();
        ((FrameworkElement)Content).LayoutTransform = new ScaleTransform(config.Scale, config.Scale);
        Loaded += (_, _) =>
        {
            var source = (HwndSource)PresentationSource.FromVisual(this);
            var hwnd = source.Handle;
            Native.SetWindowLong(hwnd, -20, Native.GetWindowLong(hwnd, -20) | 0x20 | 0x08000000 | 0x00000080);
        };
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, (_, _) => Refresh(), Dispatcher);
        Closing += (_, _) => { _timer.Stop(); _wheel.Dispose(); _stop.Cancel(); if (!_startedByWidget) Save(); };
        _timer.Start();
        _ = Task.Run(() => _widget.Serve(_stop.Token));
        _ = Task.Run(() => Receive(_stop.Token));
    }

    private UIElement BuildLayout()
    {
        var outer = new StackPanel { Width = 205, Margin = new Thickness(4) };
        var grid = new Grid();
        for (int i = 0; i < 5; i++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        AddRow(grid, 0, ("W", 2, 2, 1));
        AddRow(grid, 1, ("A", 0, 2, 1), ("S", 2, 2, 1), ("D", 4, 2, 1));
        AddRow(grid, 2, ("LMB", 0, 3, 1), ("RMB", 3, 3, 1));
        AddRow(grid, 3, ("SPACE", 0, 6, 1));
        AddRow(grid, 4, ("SHIFT", 0, 3, 1), ("CTRL", 3, 3, 1));
        grid.Visibility = _config.ShowKeys ? Visibility.Visible : Visibility.Collapsed;
        _keyGrid = grid;
        outer.Children.Add(grid);
        outer.Children.Add(_speed); outer.Children.Add(_rate);
        _speed.Visibility = _config.ShowSpeed ? Visibility.Visible : Visibility.Collapsed;
        _rate.Visibility = _config.ShowRate ? Visibility.Visible : Visibility.Collapsed;
        return outer;
    }

    private void AddRow(Grid grid, int row, params (string key, int col, int span, int unused)[] cells)
    {
        while (grid.ColumnDefinitions.Count < 6) grid.ColumnDefinitions.Add(new ColumnDefinition());
        foreach (var (key, col, span, _) in cells)
        {
            var b = new Border
            {
                Background = ColorBrush(_config.Background),
                CornerRadius = new CornerRadius(3), Margin = new Thickness(2),
                Opacity = _config.Opacity, Height = 31,
                Child = new TextBlock { Text = key, Foreground = Brushes.White,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    FontFamily = new FontFamily("Consolas"), FontSize = 13, FontWeight = FontWeights.SemiBold }
            };
            Grid.SetRow(b, row); Grid.SetColumn(b, col); Grid.SetColumnSpan(b, span);
            grid.Children.Add(b); _keys[key] = b;
        }
    }

    private static System.Windows.Media.Brush ColorBrush(string value)
    {
        try { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(value)); }
        catch { return Brushes.Black; }
    }

    private void Refresh()
    {
        // Closing the widget ends its companion process after a short reconnect grace.
        // Hiding the Game Bar toolbar leaves the pinned widget and pipe connected.
        if (_startedByWidget && _config.GameBar) {
            var now = Environment.TickCount64;
            if (_widget.Connected) _widgetDeadline = now + 6000;
            else if (now >= _widgetDeadline) {
                _timer.Stop();
                System.Windows.Application.Current.Shutdown();
                return;
            }
        }
        bool active = DateTime.UtcNow - _lastMessage < TimeSpan.FromMilliseconds(400) && Native.GameFocused();
        Visibility = active && !_config.GameBar ? Visibility.Visible : Visibility.Hidden;
        bool wheel = _wheel.Update(active && _config.ShowKeys ? _layout : 0);
        if (!active) { _widget.Latest = WidgetFrame.Hidden; return; }
        int mask = _config.ShowKeys ? JumpBindings.Mask(_layout,Native.Down,wheel) : 0;
        var feedback = DateTime.UtcNow < _feedbackUntil ? _lastVerdict switch {
            ShotVerdict.Good => _config.Good, ShotVerdict.Bad => _config.Bad, ShotVerdict.Uncertain => _config.Uncertain, _ => "" } : "";
        string rate = _classifier.RateText;
        var frame = new WidgetFrame(Environment.TickCount64, true, mask, feedback,
            $"{_currentSpeed:F1} u/s", rate, _config.Background, _config.Pressed,
            _config.Opacity, _config.Scale, _config.ShowKeys, _config.ShowSpeed, _config.ShowRate, _layout);
        _widget.Latest = _config.GameBar ? frame : WidgetFrame.Hidden;
        if (_config.GameBar) return;
        if (_keyGrid is not null) _keyGrid.Visibility = frame.ShowKeys ? Visibility.Visible : Visibility.Collapsed;
        _speed.Visibility = frame.ShowSpeed ? Visibility.Visible : Visibility.Collapsed;
        _rate.Visibility = frame.ShowRate ? Visibility.Visible : Visibility.Collapsed;
        for(int i=0;i<WidgetFrame.Labels.Length;i++)
        {
            var b = _keys[WidgetFrame.Labels[i]];
            ((TextBlock)b.Child).Text = frame.Label(i);
            var fill = (SolidColorBrush)ColorBrush(frame.Fill(i));
            var c = fill.Color;
            b.Background = new SolidColorBrush(Color.FromArgb((byte)(frame.Opacity*255), c.R,c.G,c.B));
            b.Opacity=1;
            ((TextBlock)b.Child).Foreground = 299*c.R+587*c.G+114*c.B > 150000 ? Brushes.Black : Brushes.White;
        }
        _speed.Text = $"速度    {frame.Speed}";
        _rate.Text = $"急停率  {rate}";
    }

    private async Task Receive(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(Protocol.PipeName, PipeDirection.In, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(token);
                using var reader = new StreamReader(pipe);
                while (!token.IsCancellationRequested && pipe.IsConnected)
                {
                    var line = await reader.ReadLineAsync(token);
                    if (line is null) break;
                    GameMessage? m;
                    try { m = JsonSerializer.Deserialize<GameMessage>(line); }
                    catch { continue; }
                    if (m is null || m.Version != Protocol.Version || (!m.LocalPractice && m.Kind!="disconnect")) continue;
                    await Dispatcher.InvokeAsync(() => Handle(m));
                }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception) { await Task.Delay(300, token); }
            finally { if (!token.IsCancellationRequested) await Dispatcher.InvokeAsync(Disconnect); }
        }
    }

    private void Disconnect()
    {
        _lastMessage = _feedbackUntil = DateTime.MinValue;
        _wheel.Update(0);
        _pendingShot = null;
        _widget.Latest = WidgetFrame.Hidden;
        _classifier.ClearMotion();
        Hide();
    }

    private void Handle(GameMessage m)
    {
        if (m.Kind == "disconnect") { Disconnect(); return; }
        if (DateTime.UtcNow.Ticks - m.ObservedUtcTicks is < 0 or > 4000000) return;
        if (_session != m.Session) { Disconnect(); _session = m.Session; }
        _lastMessage = DateTime.UtcNow;
        if (m.Kind is "speed_sample" or "pre_shot_sample")
        {
            _currentSpeed = m.Speed; _classifier.AddSample(m);
            if (_pendingShot is { } pending && m.Tick > pending.Tick)
            {
                FinalizeShot(pending);
                _pendingShot = null;
            }
        }
        else if (m.Kind == "shot")
        {
            if (m.ObservedUtcTicks > 0)
            {
                var elapsed = TimeSpan.FromTicks(DateTime.UtcNow.Ticks - m.ObservedUtcTicks).TotalMilliseconds;
                if (elapsed >= 0 && elapsed < 10000)
                {
                    _shotLatencies.Enqueue(elapsed);
                    while (_shotLatencies.Count > 100) _shotLatencies.Dequeue();
                }
            }
            _currentSpeed = m.Speed;
            if (_pendingShot is { } pending) FinalizeShot(pending);
            _pendingShot = m;
        }
    }

    private void FinalizeShot(GameMessage m)
    {
        var weapon = m.Weapon.StartsWith("weapon_", StringComparison.OrdinalIgnoreCase) ? m.Weapon[7..] : m.Weapon;
        _config.WeaponThresholds.TryGetValue(weapon, out var threshold);
        var limit = ShotClassifier.Limit(m, threshold, _config.AutoThreshold);
        var result = _classifier.Assess(m, limit);
        _lastAssessment = $"{weapon} · {result.Reason}" + (limit is double v ? $"\n速度分界 {v:F1} u/s" : "");
        if (result.Verdict == ShotVerdict.Excluded) return;
        _lastVerdict = result.Verdict;
        _feedbackUntil = DateTime.UtcNow.AddMilliseconds(_config.FeedbackMs);
    }

    public void ResetStatistics() { _classifier.Reset(); _lastAssessment="暂无"; _pendingShot = null; _feedbackUntil=DateTime.MinValue; _shotLatencies.Clear(); }
    public string Statistics => $"{(_config.GameBar ? _widget.Status : "桌面悬浮窗")}\n合格：{_classifier.Good}\n不合格：{_classifier.Bad}\n急停率：{_classifier.RateText}\n最近开枪速度：{(_classifier.LastShotSpeed is { } s ? $"{s:F1} u/s" : "暂无")}\n{_lastAssessment}\n事件传输延迟 P95：{(_shotLatencies.Count > 0 ? $"{_shotLatencies.OrderBy(x => x).ElementAt((int)Math.Ceiling(0.95 * _shotLatencies.Count) - 1):F1} ms" : "暂无")}";
    public void ApplyConfig()
    {
        _layout = _config.FollowJumpBindings ? WheelInput.LoadLayout() : KeyLayout.Standard;
        Left = _config.Left; Top = _config.Top;
        Width = 215 * _config.Scale; Height = 252 * _config.Scale;
        ((FrameworkElement)Content).LayoutTransform = new ScaleTransform(_config.Scale, _config.Scale);
        Save();
    }

    public void Save()
    {
        _config.Left = Left; _config.Top = Top;
        Directory.CreateDirectory(Path.GetDirectoryName(_configPath)!);
        File.WriteAllText(_configPath, JsonSerializer.Serialize(_config, new JsonSerializerOptions { WriteIndented = true }));
    }
}

public sealed class PracticeApp : System.Windows.Application
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (args is ["--check-bridge",var suffix] && Guid.TryParseExact(suffix,"N",out _))
        {
            var bridge = new WidgetBridge();
            using var limit=new CancellationTokenSource(8500);
            var task=bridge.Serve(limit.Token, WidgetFrame.Pipe+suffix);
            while (!limit.IsCancellationRequested && !task.IsCompleted)
            {
                bridge.Latest=new WidgetFrame(Environment.TickCount64,true,81,"#123456","42.5 u/s","50%","#000000","#FFFFFF",.8,1,true,true,true,KeyLayout.SpaceBack | KeyLayout.WheelDown);
                Thread.Sleep(25);
                if (bridge.Status=="小组件已连接") { Thread.Sleep(450); return; }
            }
            Environment.ExitCode=5;
            return;
        }
        using var instance = new Mutex(false, @"Local\CS2PracticeHud.DesktopHost.v1", out bool first);
        if (!first) return;
        bool fromWidget = args.Contains("--gamebar-host",StringComparer.OrdinalIgnoreCase);
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CS2PracticeHud", "config.json");
        HudConfig cfg;
        try { cfg = JsonSerializer.Deserialize<HudConfig>(File.ReadAllText(path)) ?? new(); }
        catch { cfg = new(); }
        if (fromWidget) cfg.GameBar = true;
        var app = new PracticeApp { ShutdownMode = ShutdownMode.OnMainWindowClose };
        var hud = new HudWindow(cfg, path, fromWidget);
        var tray = new System.Windows.Forms.NotifyIcon
        {
            Icon = System.Drawing.SystemIcons.Application,
            Text = "CS2 Practice HUD",
            Visible = true
        };
        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add("设置", null, (_, _) => app.Dispatcher.Invoke(() => new SettingsWindow(cfg, hud).Show()));
        menu.Items.Add("统计", null, (_, _) => app.Dispatcher.Invoke(() =>
            System.Windows.MessageBox.Show(hud.Statistics, "急停统计")));
        menu.Items.Add("重置统计", null, (_, _) => app.Dispatcher.Invoke(hud.ResetStatistics));
        menu.Items.Add("退出", null, (_, _) => app.Dispatcher.Invoke(app.Shutdown));
        tray.ContextMenuStrip = menu;
        app.Exit += (_, _) => { tray.Visible = false; tray.Dispose(); menu.Dispose(); };
        app.MainWindow = hud;
        app.Run();
    }
}

public sealed class SettingsWindow : Window
{
    public SettingsWindow(HudConfig cfg, HudWindow hud)
    {
        Title = "CS2 Practice HUD 设置"; Width = 410; Height = 680;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var root = new StackPanel { Margin = new Thickness(18) };
        var scroll = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Content = scroll;
        AddToggle("使用 Xbox Game Bar（关闭桌面悬浮窗）", cfg.GameBar, v => cfg.GameBar = v);
        AddToggle("跟随 CS2 的滚轮跳和空格后退绑定", cfg.FollowJumpBindings, v => cfg.FollowJumpBindings = v);
        var preview = WidgetFrame.Hidden with { Layout = WheelInput.LoadLayout() };
        root.Children.Add(new TextBlock { Text=$"检测到的布局    后退 {preview.Label(2)}    跳跃 {preview.Label(6)}", Margin=new Thickness(0,4,0,0) });
        AddNumber("左侧位置", cfg.Left, v => cfg.Left = v);
        AddNumber("顶部位置", cfg.Top, v => cfg.Top = v);
        AddNumber("整体大小 (0.5–2)", cfg.Scale, v => cfg.Scale = Math.Clamp(v, 0.5, 2));
        AddNumber("背景透明度 (0–1)", cfg.Opacity, v => cfg.Opacity = Math.Clamp(v, 0, 1));
        AddNumber("反馈时间 (毫秒)", cfg.FeedbackMs, v => cfg.FeedbackMs = (int)Math.Clamp(v, 100, 3000));
        AddColor("背景颜色", cfg.Background, v => cfg.Background = v);
        AddColor("按下颜色", cfg.Pressed, v => cfg.Pressed = v);
        AddColor("合格颜色", cfg.Good, v => cfg.Good = v);
        AddColor("不合格颜色", cfg.Bad, v => cfg.Bad = v);
        AddColor("临界颜色（不计入急停率）", cfg.Uncertain, v => cfg.Uncertain = v);
        AddToggle("显示键鼠", cfg.ShowKeys, v => cfg.ShowKeys = v);
        AddToggle("显示速度", cfg.ShowSpeed, v => cfg.ShowSpeed = v);
        AddToggle("显示急停率", cfg.ShowRate, v => cfg.ShowRate = v);
        AddToggle("自动分界 · 当前持械最高移速的 34%", cfg.AutoThreshold, v => cfg.AutoThreshold = v);
        root.Children.Add(new TextBlock { Text="移动后的地面首发低于分界为绿，达到或超过为红，临界为黄。急停率 = 绿 ÷（绿 + 红）。手动填值优先，0 跟随上方开关。",
            TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,6,0,0) });
        foreach (var weapon in new[] { "ak47", "m4a1", "m4a1_silencer", "awp", "deagle", "glock", "usp_silencer" })
        {
            cfg.WeaponThresholds.TryGetValue(weapon, out var current);
            AddNumber($"{weapon} 手动速度分界 u/s", current,
                v => cfg.WeaponThresholds[weapon] = Math.Max(0, v));
        }
        var save = new Button { Content = "保存设置", Margin = new Thickness(0, 15, 0, 0), Height = 34 };
        save.Click += (_, _) => { foreach (var action in _updates) action(); hud.ApplyConfig(); Close(); };
        root.Children.Add(save);

        void AddNumber(string label, double value, Action<double> setter)
        {
            root.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 8, 0, 2) });
            var box = new TextBox { Text = value.ToString(System.Globalization.CultureInfo.InvariantCulture) };
            _updates.Add(() => { if (double.TryParse(box.Text, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var n) && double.IsFinite(n)) setter(n); });
            root.Children.Add(box);
        }
        void AddColor(string label, string value, Action<string> setter)
        {
            root.Children.Add(new TextBlock { Text = label + " (#RRGGBB)", Margin = new Thickness(0, 8, 0, 2) });
            var box = new TextBox { Text = value };
            _updates.Add(() => { try { _ = ColorConverter.ConvertFromString(box.Text); setter(box.Text); } catch { } });
            root.Children.Add(box);
        }
        void AddToggle(string label, bool value, Action<bool> setter)
        {
            var box = new CheckBox { Content = label, IsChecked = value, Margin = new Thickness(0, 8, 0, 0) };
            _updates.Add(() => setter(box.IsChecked == true));
            root.Children.Add(box);
        }
    }
    private readonly List<Action> _updates = new();
}
