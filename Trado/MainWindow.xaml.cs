using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using System.Globalization;

namespace Trado;

public partial class MainWindow : Window
{
    readonly Store store;
    readonly Calendar calendar;
    readonly bool preview;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly Brush blue, muted;
    List<Item> tasks = [];
    Item? next;
    DateTime? checkedDay;
    DateTime retry;
    bool trading, busy, history, hotkey, closing;
    DateTime lastPulse;
    int tab;
    bool ordinaryOnly = true;
    readonly HashSet<string> collapsed = [];
    internal Capsule Pill { get; }
    int ruleVersion;
    DateTime ruleRetry;
    Editor? editor;
    Prompt? deletion;
    Reminder? reminder;
    IntPtr handle;
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
    internal MainWindow(Store store, Calendar calendar, bool preview)
    {
        InitializeComponent(); this.store = store; this.calendar = calendar; this.preview = preview;
        Pill = new Capsule(store, RestoreMain, ex => Error(ex));
        blue = (Brush)FindResource("Blue"); muted = (Brush)FindResource("Muted");
        MaxHeight = SystemParameters.WorkArea.Height;
        SourceInitialized += (_, _) =>
        {
            App.Glass(this); handle = new WindowInteropHelper(this).Handle;
            SetupTray();
            HwndSource.FromHwnd(handle).AddHook(Hook);
            hotkey = RegisterHotKey(handle, 1, 0x4003, 0x31);
            Hint.Text = (preview ? "试用数据  ·  " : "") + (hotkey ? "Ctrl + Alt + 1" : "快捷键被占用");
        };
        timer.Tick += (_, _) => Pulse();
        Loaded += (_, _) => { Refresh(); Pulse(); timer.Start(); };
        Closing += (_, e) =>
        {
            if (closing) return;
            e.Cancel = true;
            Dispatcher.BeginInvoke(Collapse);
        };
        Closed += (_, _) =>
        {
            closing = true;
            timer.Stop();
            if (hotkey) UnregisterHotKey(handle, 1);
            Pill.Finish();
            DisposeTray();
        };
    }
    IntPtr Hook(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg == 0x312 && w.ToInt32() == 1)
        {
            handled = true;
            Dispatcher.BeginInvoke(QuickAdd);
        }
        return IntPtr.Zero;
    }
    async void Pulse()
    {
        var now = DateTime.Now;
        if (lastPulse.Date != now.Date) retry = default;
        lastPulse = now;
        Day.Text = now.ToString("MM/dd ddd", CultureInfo.GetCultureInfo("zh-CN"));
        UpdateNext(now);
        await CheckSchedule(now);
    }

    void UpdateNext(DateTime now)
    {
        var due = next?.Due;
        string left = due is not DateTime time ? "" : time <= now ? "已到点" :
            time.Date != now.Date ? time.ToString("MM/dd") : $"{Math.Ceiling((time - now).TotalMinutes)} 分钟后";
        NextTime.Text = due == null ? "" : $"下一项   ·   {due:HH:mm}   {left}";
        Pill.Update(NextName.Text, due, left, now);
    }

    internal async Task CheckSchedule(DateTime now)
    {
        if (busy || closing || now < retry) return;
        busy = true;
        try
        {
            reminder?.CheckCurrent(now);
            if (checkedDay != now.Date || ruleRetry != default && now >= ruleRetry)
            {
                trading = await calendar.Trading(now); if (closing) return;
                Market.Text = trading ? "交易日" : "休市日";
                int version = ruleVersion;
                List<Item> matches = [];
                InvalidOperationException? missing = null;
                if (trading)
                {
                    foreach (var rule in store.List(Kind.Rule))
                    {
                        try { if (await rule.MatchesTradingDay(now, calendar)) matches.Add(rule); }
                        catch (InvalidOperationException ex) { missing = ex; }
                        if (closing || version != ruleVersion) return;
                    }
                    if (store.Generate(now, matches)) reminder?.CheckCurrent(now);
                }
                checkedDay = now.Date;
                ruleRetry = missing == null ? default : now.AddSeconds(30);
                if (missing == null) Alert.Text = "";
                else Error(missing, "，部分规则将在 30 秒后重试");
                Refresh();
            }
            if (!trading || reminder != null || closing || editor?.Saving == true) return;
            var item = store.Due(now); if (item == null) return;
            var dialog = new Reminder(item, store, calendar);
            reminder = dialog;
            dialog.Closed += (_, _) => { reminder = null; Refresh(); };
            try { dialog.Show(); }
            catch { reminder = null; throw; }
        }
        catch (Exception ex) { retry = now.AddSeconds(30); Error(ex, "，30 秒后重试"); if (checkedDay != now.Date) Market.Text = "日历或调度异常"; }
        finally { busy = false; }
    }
    void Error(Exception ex, string tail = "") { Log.Write(ex); Alert.Text = ex.Message + tail; if (!IsVisible && !closing) RestoreMain(); }
    void Refresh()
    {
        try
        {
            tasks = store.List(Kind.Task);
            var today = tasks.Where(x => x.Due?.Date == DateTime.Today || (x.Done && x.Completed?.Date == DateTime.Today)).ToList();
            Notes.Children.Clear();
            foreach (var note in store.List(Kind.Note))
            {
                var entry = new StackPanel { Background = Brushes.Transparent, Cursor = Cursors.Hand, Margin = new(0, 4, 0, 12) };
                var header = new DockPanel();
                var remove = new Button { Content = Symbol("Cross"), ToolTip = "删除备忘", Width = 24, Height = 24, Padding = new(0), Opacity = 0 };
                DockPanel.SetDock(remove, Dock.Right);
                header.Children.Add(remove);
                header.Children.Add(new TextBlock { Text = note.Title, FontSize = 14, FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, ToolTip = "双击编辑" });
                entry.Children.Add(header);
                if (!string.IsNullOrWhiteSpace(note.Description))
                    entry.Children.Add(new TextBlock { Text = note.Description, TextWrapping = TextWrapping.Wrap, Foreground = muted, FontSize = 13, Margin = new(0, 4, 0, 0) });
                if (note.Tags.Length != 0)
                    entry.Children.Add(new TextBlock { Text = note.Tags, Foreground = blue, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new(0, 4, 0, 0) });
                entry.MouseEnter += (_, _) => remove.Opacity = 1;
                entry.MouseLeave += (_, _) => remove.Opacity = 0;
                remove.Click += (_, _) => Delete(note);
                entry.ContextMenu = ItemMenu(note);
                EnableEditing(entry, note);
                Notes.Children.Add(entry);
            }
            next = tasks.FirstOrDefault(x => !x.Done && x.Due != null);
            NextName.Text = next?.Title ?? (today.Count > 0 && today.All(t => t.Done) ? "今日任务已完成" : "暂无待办");
            UpdateNext(DateTime.Now);
            int count = today.Count(x => x.Done);
            Count.Text = $"{count} / {today.Count}";
            double fraction = today.Count == 0 ? 0 : (double)count / today.Count;
            if (fraction != progress)
            {
                progress = fraction;
                SetProgress(IsVisible && SystemParameters.ClientAreaAnimation);
            }
            Draw(today);
        }
        catch (Exception e) { Error(e); }
    }
    double progress;
    void ResizeProgress(object sender, SizeChangedEventArgs e) => SetProgress(false);
    void SetProgress(bool animate)
    {
        double from = ProgressFill.Width;
        double to = ProgressTrack.ActualWidth * progress;
        ProgressFill.BeginAnimation(WidthProperty, null);
        ProgressFill.Width = to;
        if (animate && from != to)
            ProgressFill.BeginAnimation(WidthProperty, new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(200))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            });
    }

    void Draw(List<Item> today)
    {
        foreach (Button b in Tabs.Children) { bool on = Tabs.Children.IndexOf(b) == tab; b.Background = on ? Brushes.White : Brushes.Transparent; b.Tag = on ? "Selected" : null; b.Foreground = on ? Foreground : muted; }
        Heading.Text = ((Button)Tabs.Children[tab]).Content.ToString();
        AddTitle.Text = tab == 2 ? "新建循环规则" : "新建任务";
        Filter.Visibility = tab == 1 ? Visibility.Visible : Visibility.Collapsed;
        Filter.Content = Label(ordinaryOnly ? "仅普通任务" : "含循环实例", "Down");
        Fold.Visibility = tab < 2 ? Visibility.Visible : Visibility.Collapsed;
        Fold.Content = Label(history ? "隐藏已完成" : tab == 1 ? "显示已完成" : $"已完成 {today.Count(x => x.Done)}", history ? "Down" : "Right");
        Rows.Children.Clear();
        IEnumerable<Item> list = tab switch
        {
            0 => tasks.Where(x => x.Due?.Date == DateTime.Today || (x.Done && x.Completed?.Date == DateTime.Today) || (!x.Done && x.Due < DateTime.Today)),
            1 => tasks.Where(x => !ordinaryOnly || x.RuleId == null),
            _ => store.List(Kind.Rule)
        };
        if (tab <= 1) list = list.Where(x => !x.Done || history).OrderBy(x => x.Done).ThenBy(x => x.Done ? -x.Due?.Ticks : x.Due?.Ticks);
        string previous = "";
        foreach (var item in list)
        {
            string group = tab switch { 1 => item.Due?.ToString("yyyy-MM-dd") ?? "无提醒", 0 when item.Due < DateTime.Today => "此前未完成", 0 when item.Due?.Hour >= 16 => "日终", 0 when item.Due?.Hour >= 12 => "下午", 0 => "上午", _ => "" };
            if (item.Done) group = "已完成  " + group;
            if (group != previous)
            {
                var header = new Button { Content = Label(group, collapsed.Contains(group) ? "Right" : "Down"), FontWeight = FontWeights.Medium, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Left, Padding = new(12, 8, 12, 8), Margin = new(0, 4, 0, 0) };
                header.Click += (_, _) => { if (!collapsed.Add(group)) collapsed.Remove(group); Draw(today); };
                Rows.Children.Add(header); previous = group;
            }
            if (collapsed.Contains(group)) continue;
            Rows.Children.Add(Row(item));
        }
        if (Rows.Children.Count == 0) Rows.Children.Add(new TextBlock { Text = "这里暂时没有记录", Foreground = muted, Margin = new(12, 32, 0, 0) });
    }
    System.Windows.Shapes.Path Symbol(string key) => new() { Data = (Geometry)FindResource(key), Style = (Style)FindResource("Symbol") };
    StackPanel Label(string title, string icon)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(new TextBlock { Text = title, Margin = new(0, 0, 8, 0) });
        panel.Children.Add(Symbol(icon));
        return panel;
    }
    void EnableEditing(UIElement row, Item item)
    {
        row.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount != 2) return;
            e.Handled = true;
            Edit(item);
        };
    }

    FrameworkElement Row(Item x)
    {
        bool current = x == next;
        var activeBg = (Brush)FindResource("AccentSoft");
        var hoverBg = new SolidColorBrush(Color.FromRgb(246, 248, 251));
        var box = new Border
        {
            CornerRadius = new(8),
            Background = current ? activeBg : Brushes.Transparent,
            Padding = new(12, 0, 8, 0),
            Margin = new(0, 2, 0, 2),
            MinHeight = 40
        };

        var panel = new DockPanel { LastChildFill = true };
        box.Child = panel;

        var delete = new Button
        {
            Content = Symbol("Cross"),
            ToolTip = "删除",
            Padding = new(6, 4, 6, 4),
            Background = Brushes.Transparent,
            BorderThickness = new(0),
            Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0
        };
        DockPanel.SetDock(delete, Dock.Right);
        panel.Children.Add(delete);

        box.MouseEnter += (_, _) =>
        {
            delete.Opacity = 1;
            if (!current) box.Background = hoverBg;
        };
        box.MouseLeave += (_, _) =>
        {
            delete.Opacity = 0;
            if (!current) box.Background = Brushes.Transparent;
        };
        delete.Click += (_, _) => Delete(x);

        panel.Children.Add(new TextBlock
        {
            Text = x.Due?.ToString("HH:mm") ?? "—",
            Margin = new(0),
            Width = 48,
            FontSize = 13,
            FontWeight = current ? FontWeights.SemiBold : FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = current ? blue : muted
        });

        if (x.Kind == Kind.Task)
        {
            var mark = new Grid { Width = 16, Height = 16 };
            mark.Children.Add(new System.Windows.Shapes.Ellipse
            {
                Fill = x.Done ? blue : Brushes.White,
                Stroke = x.Done ? blue : new SolidColorBrush(Color.FromRgb(178, 187, 200)),
                StrokeThickness = 1.5
            });

            if (x.Done)
            {
                var check = Symbol("Tick");
                check.Stroke = Brushes.White;
                check.HorizontalAlignment = HorizontalAlignment.Center;
                check.VerticalAlignment = VerticalAlignment.Center;
                mark.Children.Add(check);
            }

            var toggle = new Button
            {
                Content = mark,
                Width = 28,
                Height = 28,
                Padding = new(0),
                Background = Brushes.Transparent,
                BorderThickness = new(0),
                Cursor = Cursors.Hand,
                ToolTip = x.Done ? "恢复待办" : "完成",
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            toggle.Click += (_, _) =>
            {
                try
                {
                    store.Save(x with { Done = !x.Done, Notified = !x.Done, Completed = null });
                    Refresh();
                }
                catch (Exception ex)
                {
                    Error(ex);
                }
            };

            var track = new Grid { Width = 28 };
            track.Children.Add(new Border
            {
                Width = 1,
                Margin = new(0, -2, 0, -2),
                Background = new SolidColorBrush(Color.FromRgb(226, 232, 240)),
                HorizontalAlignment = HorizontalAlignment.Center
            });
            track.Children.Add(toggle);
            panel.Children.Add(track);
        }

        var text = new StackPanel
        {
            Margin = new(8, 8, 0, 8),
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = Cursors.Hand,
            Background = Brushes.Transparent
        };
        text.Children.Add(new TextBlock
        {
            Text = x.Title,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 14,
            FontWeight = current ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = current ? (Brush)FindResource("AccentStrong") : x.Done ? muted : Foreground,
            TextDecorations = x.Done ? TextDecorations.Strikethrough : null
        });

        var details = string.Join("   ·   ", new[] { x.Kind == Kind.Rule ? x.Pattern : "", x.Description, x.Tags }.Where(s => s.Length > 0));
        if (details.Length > 0)
        {
            text.Children.Add(new TextBlock
            {
                Text = details,
                Foreground = muted,
                FontSize = 12,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new(0, 4, 0, 0)
            });
        }

        text.ToolTip = "双击编辑" + (details.Length > 0 ? "\n" + details : "");
        EnableEditing(box, x);
        panel.Children.Add(text);

        box.ContextMenu = ItemMenu(x);
        return box;
    }
    ContextMenu ItemMenu(Item x)
    {
        var menu = new ContextMenu();
        var change = new MenuItem { Header = "编辑" };
        var remove = new MenuItem { Header = "删除" };
        change.Click += (_, _) => Edit(x);
        remove.Click += (_, _) => Delete(x);
        menu.Items.Add(change);
        menu.Items.Add(remove);
        return menu;
    }
    void Delete(Item x)
    {
        if (deletion != null) { deletion.Activate(); return; }
        var dialog = Prompt.Deletion(this, x);
        // Only lock the owner. ShowDialog would also disable an active reminder.
        deletion = dialog;
        IsEnabled = false;
        dialog.Closed += (_, _) =>
        {
            deletion = null;
            IsEnabled = true;
            if (!dialog.Accepted || closing) return;
            try
            {
                store.Delete(x);
                if (x.Kind == Kind.Rule) ruleVersion++;
                Refresh();
            }
            catch (Exception ex) { Error(ex); }
        };
        try { dialog.Show(); }
        catch (Exception ex) { deletion = null; IsEnabled = true; Error(ex); }
    }
    void Edit(Item item)
    {
        if (editor != null) { editor.Activate(); return; }
        var dialog = new Editor(item, calendar, store) { Owner = this };
        editor = dialog;
        dialog.Closed += (_, _) =>
        {
            editor = null;
            if (!dialog.Saved) return;
            if (item.Kind == Kind.Rule) { ruleVersion++; checkedDay = null; }
            Refresh();
        };
        try { dialog.Show(); }
        catch (Exception ex) { editor = null; Error(ex); }
    }
    void AddNote(object sender, RoutedEventArgs e) => Edit(new Item(Kind.Note));
    void FilterTasks(object sender, RoutedEventArgs e) { ordinaryOnly = !ordinaryOnly; Refresh(); Scroll.ScrollToTop(); }
    void Tab(object sender, RoutedEventArgs e) { tab = Tabs.Children.IndexOf((Button)sender); history = false; collapsed.Clear(); Refresh(); Scroll.ScrollToTop(); Fade(Rows); }
    void Create(object sender, RoutedEventArgs e) => Edit(new Item(tab == 2 ? Kind.Rule : Kind.Task));
    void ToggleHistory(object sender, RoutedEventArgs e) { history = !history; Refresh(); }
    static void Fade(UIElement element) => element.BeginAnimation(OpacityProperty, new DoubleAnimation(.2, 1, TimeSpan.FromMilliseconds(245)));
    void Mini(object sender, RoutedEventArgs e) => Collapse();
    void Quit(object sender, RoutedEventArgs e) => Collapse();
    void Minimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
}
