using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Xunit;

namespace Trado.Tests;

public sealed class Behavior : IDisposable
{
    readonly string folder = Directory.CreateTempSubdirectory("TradoTests").FullName;
    public void Dispose() => Directory.Delete(folder, true);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr id, IntPtr value);
    // Pumping the dispatcher for hotkeys also dispatches Application.Startup.
    // Load the real XAML resources without opening the user's database or starting another scheduler.
    static Application VisualTestApp() => new Application
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown,
        Resources = new ResourceDictionary { Source = new Uri("/Trado;component/Theme.xaml", UriKind.Relative) }
    };

    static void VerifyHotkey(MainWindow window)
    {
        window.CloseButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        SendMessage(handle, 0x312, 1, 0x310003);
        window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
        Assert.True(window.Full.IsVisible);
        Assert.Same(window, Assert.Single(Application.Current.Windows.OfType<MainWindow>()));
        var editor = Assert.Single(window.OwnedWindows.OfType<Editor>());
        Assert.True(editor.IsEnabled);
        Assert.True(Assert.Single(Application.Current.Windows.OfType<Reminder>()).IsEnabled);
        editor.TitleBox.Text = "快捷键新建";
        editor.Date.SelectedDate = Friday.Date; editor.TimeBox.Text = "11:00";
        editor.SaveButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.True(editor.Saved, editor.Error.Text); Assert.False(editor.IsVisible);
    }
    static readonly DateTime Friday = new(2026, 12, 25, 10, 0, 0);
    static string Month(string key)
    {
        var first = DateTime.Parse(key + "-01");
        return JsonSerializer.Serialize(new { data = Enumerable.Range(0, DateTime.DaysInMonth(first.Year, first.Month)).Select(n => first.AddDays(n)).Select(d => new { jyrq = d.ToString("yyyy-MM-dd"), jybz = d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? "0" : "1" }) });
    }
    [Fact]
    public void TasksAndNotes()
    {
        using var db = new Store(":memory:");
        db.Save(new Item(Kind.Task) { Title = "样例", Due = Friday, Start = Friday.AddDays(-1), Tags = "a,b", Description = "详情" });
        var x = Assert.Single(db.List(Kind.Task)); Assert.Equal(x, db.Due(Friday)); Assert.Null(db.Due(Friday.AddSeconds(-1)));
        db.Save(x with { Done = true, Notified = true }); Assert.Null(db.Due(Friday)); Assert.NotNull(db.List(Kind.Task)[0].Completed);
        db.Save(x); Assert.Equal(x, db.Due(Friday)); db.Delete(x); Assert.Empty(db.List(Kind.Task));
        db.Save(new Item(Kind.Note) { Title = "提醒" }); var note = Assert.Single(db.List(Kind.Note)); db.Save(note with { Title = "修改" }); Assert.Equal("修改", db.List(Kind.Note)[0].Title); db.Delete(note); Assert.Empty(db.List(Kind.Note));
    }
    [Fact]
    public void Schedule()
    {
        var x = new Item(Kind.Rule) { Title = "检查", Due = Friday, Created = Friday, Days = [4], Repeat = "weekly", Interval = 2 };
        Assert.True(x.Matches(Friday)); Assert.False(x.Matches(Friday.AddDays(7))); Assert.True(x.Matches(Friday.AddDays(14)));
        Assert.False((x with { Active = false }).Matches(Friday)); Assert.False((x with { Until = Friday.Date }).Matches(Friday.AddDays(14)));
        Assert.True((x with { Days = [25], Repeat = "monthly" }).Matches(Friday.AddMonths(2)));
        Assert.False((x with { Days = [31], Repeat = "monthly" }).Matches(Friday.AddMonths(2)));
    }
    [Theory]
    [InlineData("weekly", 1, "2027-01-04")]
    [InlineData("weekly", -1, "2026-12-31")]
    [InlineData("monthly", 2, "2027-01-05")]
    [InlineData("monthly", -2, "2027-01-28")]
    [InlineData("quarterly", 3, "2027-01-06")]
    [InlineData("quarterly", -1, "2027-03-31")]
    [InlineData("quarterly", -24, "2027-02-26")]
    public async Task TradingRank(string repeat, int rank, string target)
    {
        var cal = HolidayCalendar();
        var r = new Item(Kind.Rule) { Created = Friday, Repeat = repeat, Rank = rank };
        var d = DateTime.Parse(target);
        Assert.True(await cal.Trading(d));
        Assert.True(await r.MatchesTradingDay(d, cal));
        Assert.False(await (r with { Last = d }).MatchesTradingDay(d, cal));
        Assert.False(await (r with { Rank = 2 * rank }).MatchesTradingDay(d, cal));
    }

    Calendar HolidayCalendar() => new(Path.Combine(folder, "holiday.json"), key => Task.FromResult(
        Month(key).Replace("\"2027-01-01\",\"jybz\":\"1\"", "\"2027-01-01\",\"jybz\":\"0\"")));

    [Fact]
    public async Task HolidayAcrossQuarter()
    {
        var cal = HolidayCalendar();
        var december = new DateTime(2026,12,31);
        var january = new DateTime(2027,1,4);
        var r = new Item(Kind.Rule) { Created = Friday, Repeat = "quarterly", QuarterMonth = 1, Days = [1], Shift = HolidayShift.Earlier };
        Assert.True(await r.MatchesTradingDay(december,cal));
        Assert.False(await (r with { Shift = HolidayShift.Skip }).MatchesTradingDay(december,cal));
        Assert.False(await (r with { Until = december }).MatchesTradingDay(december,cal));
        Assert.True(await (r with { Shift = HolidayShift.Later }).MatchesTradingDay(january,cal));
        var weekly = r with { Repeat = "weekly", Days = [4], Shift = HolidayShift.Later };
        Assert.True(await weekly.MatchesTradingDay(january,cal));
        Assert.False(await weekly.MatchesTradingDay(january.AddDays(1),cal));
        Assert.False(await (weekly with { Created = january }).MatchesTradingDay(january,cal));
        Assert.False(await (weekly with { Rank = 5 }).MatchesTradingDay(december,cal));
        Assert.False(await (r with { Repeat = "monthly", Days = [31], Shift = HolidayShift.Later }).MatchesTradingDay(new DateTime(2027,3,1),cal));
    }

    [Fact]
    public async Task CoincidentDatesOnlyGenerateOnce()
    {
        var cal = HolidayCalendar();
        using var db = new Store(":memory:");
        var d = new DateTime(2027,1,4);
        db.Save(new Item(Kind.Rule) { Title = "整理相册", Created = Friday, Due = Friday, Repeat = "quarterly", QuarterMonth = 1, Days = [1,2,3,4], Shift = HolidayShift.Later });
        var rule = Assert.Single(db.List(Kind.Rule));
        Assert.Equal(HolidayShift.Later,rule.Shift);
        Assert.True(await rule.MatchesTradingDay(d,cal));
        Assert.True(db.Generate(d,[rule]));
        Assert.False(await Assert.Single(db.List(Kind.Rule)).MatchesTradingDay(d,cal));
        Assert.Equal(d.AddHours(10),Assert.Single(db.List(Kind.Task)).Due);
    }

    [Fact]
    public async Task MissingQuarterCalendarIsNotAClosure()
    {
        var cal = new Calendar(Path.Combine(folder,"partial.json"), key => Task.FromResult(key == "2027-02" ? "{}" : Month(key)));
        var r = new Item(Kind.Rule) { Created = Friday, Repeat = "quarterly", Rank = -24 };
        await Assert.ThrowsAsync<InvalidOperationException>(() => r.MatchesTradingDay(new DateTime(2027,1,29),cal));
    }

    [Fact]
    public void UpgradePreviouslySavedRule()
    {
        string path = Path.Combine(folder, "prior.db");
        using (var db = new Store(path))
        {
            db.Save(new Item(Kind.Rule) { Title="原规则", Created=Friday, Due=Friday, Repeat="weekly", Days=[4], Interval=2 });
            Generate(db,Friday);
        }
        using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=False"))
        {
            conn.Open(); using var cmd = conn.CreateCommand();
            cmd.CommandText = "ALTER TABLE recurring_tasks DROP COLUMN trade_rank; ALTER TABLE recurring_tasks DROP COLUMN quarter_month; ALTER TABLE recurring_tasks DROP COLUMN holiday_shift;";
            cmd.ExecuteNonQuery();
        }
        using var upgraded = new Store(path);
        var rule = Assert.Single(upgraded.List(Kind.Rule));
        Assert.Equal(0,rule.Rank); Assert.Equal(HolidayShift.Skip,rule.Shift);
        Assert.False(rule.Matches(Friday.AddDays(7))); Assert.True(rule.Matches(Friday.AddDays(14)));
        Assert.Equal(rule.Id,Assert.Single(upgraded.List(Kind.Task)).RuleId);
    }

    static bool Generate(Store db, DateTime day) =>
        db.Generate(day, db.List(Kind.Rule).Where(r => r.Matches(day)).ToList());

    [Fact]
    public void Generation()
    {
        using var db = new Store(":memory:"); db.Save(new Item(Kind.Rule) { Title = "检查", Due = Friday, Created = Friday });
        Assert.True(Generate(db, Friday)); Assert.False(Generate(db, Friday)); var old = Assert.Single(db.List(Kind.Task));
        db.Save(old with { Due = Friday.AddDays(10) }); Generate(db, Friday.AddDays(3)); var current = Assert.Single(db.List(Kind.Task)); Assert.NotEqual(old.Id, current.Id);
        db.Save(current with { Done = true }); Generate(db, Friday.AddDays(4)); Assert.Equal(2, db.List(Kind.Task).Count);
        db.Delete(Assert.Single(db.List(Kind.Rule))); Assert.All(db.List(Kind.Task), t => Assert.Null(t.RuleId));
    }
    [Fact]
    public async Task NextTradingDateSkipsClosures()
    {
        var cal = new Calendar(Path.Combine(folder, "days.json"), key => Task.FromResult(
            Month(key).Replace("\"2027-01-01\",\"jybz\":\"1\"", "\"2027-01-01\",\"jybz\":\"0\"")));
        Assert.Equal(Friday.Date.AddDays(3), await cal.NextTradingDate(Friday));
        Assert.Equal(Friday.Date, await cal.NextTradingDate(Friday.AddDays(-1)));
        Assert.Equal(new DateTime(2027, 1, 4), await cal.NextTradingDate(new DateTime(2026, 12, 31, 23, 59, 59)));
    }
    [Fact]
    public void NextDayRetainsBothOccurrences()
    {
        using var db = new Store(":memory:");
        var day = DateTime.Today.AddDays(-5);
        db.Save(new Item(Kind.Rule){Title="检查", Created=day, Due=day.AddHours(11)});
        Generate(db, day);
        var old = Assert.Single(db.List(Kind.Task));
        var next = day.AddDays(1);
        db.Resolve(old, next.AddHours(9), detach: true);
        Generate(db, next);
        var tasks = db.List(Kind.Task);
        Assert.Equal(2, tasks.Count);
        Assert.Equal(old.Id, tasks[0].Id); Assert.Null(tasks[0].RuleId);
        Assert.Equal(next.AddHours(9), tasks[0].Due);
        Assert.Equal(old.RuleId, tasks[1].RuleId); Assert.Equal(next.AddHours(11), tasks[1].Due);
        db.Resolve(tasks[1], next.AddDays(3));
        Generate(db, next.AddDays(1));
        Assert.DoesNotContain(db.List(Kind.Task), x => x.Id == tasks[1].Id);
    }
    [Fact]
    public async Task CalendarCache()
    {
        var path = Path.Combine(folder, "calendar.json"); var cal = new Calendar(path, key => Task.FromResult(Month(key)));
        Assert.Equal(Friday.AddDays(3).Date.AddMinutes(5), await cal.Snooze(Friday.Date.AddHours(23).AddMinutes(55), 10));
        Assert.True(await new Calendar(path, _ => throw new IOException()).Trading(Friday));
        await Assert.ThrowsAsync<ArgumentException>(() => cal.Snooze(Friday, 0)); await Assert.ThrowsAsync<ArgumentException>(() => cal.Snooze(Friday, 525601));
        await Assert.ThrowsAsync<InvalidOperationException>(() => new Calendar(path, _ => Task.FromResult("{\"data\":[]}")).Trading(Friday.AddMonths(1)));
    }
    [Fact]
    public void SameMinuteAndReopen()
    {
        string file = Path.Combine(folder, "queue.db");
        using (var db = new Store(file))
        {
            db.Save(new Item(Kind.Task) { Title = "first", Due = Friday }); db.Save(new Item(Kind.Task) { Title = "second", Due = Friday });
            var first = db.Due(Friday)!; Assert.Equal("first", first.Title); db.Save(first with { Due = Friday.AddMinutes(9) });
            var second = db.Due(Friday)!; Assert.Equal("second", second.Title); db.Save(second with { Done = true, Notified = true });
        }
        using var reopened = new Store(file); Assert.Null(reopened.Due(Friday)); Assert.Equal("first", reopened.Due(Friday.AddMinutes(9))!.Title);
    }
    [Fact]
    public void RollbackOnFailure()
    {
        var file = Path.Combine(folder, "rollback.db"); using var db = new Store(file);
        db.Save(new Item(Kind.Rule) { Title = "test", Due = Friday, Created = Friday }); Generate(db, Friday);
        var old = Assert.Single(db.List(Kind.Task));
        using var probe = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={file};Pooling=False"); probe.Open();
        using var command = probe.CreateCommand(); command.CommandText = "CREATE TRIGGER reject BEFORE INSERT ON tasks BEGIN SELECT RAISE(ABORT,'failed'); END;"; command.ExecuteNonQuery();
        Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() => Generate(db, Friday.AddDays(3)));
        Assert.Equal(old, Assert.Single(db.List(Kind.Task))); Assert.Equal(Friday.Date, Assert.Single(db.List(Kind.Rule)).Last);
    }
    [Fact]
    public void RecoverNotifications()
    {
        string path = Path.Combine(folder, "recover.db");
        using (var db = new Store(path))
        {
            db.Save(new Item(Kind.Task) { Title = "pending", Due = Friday, Notified = true });
            db.Save(new Item(Kind.Task) { Title = "done", Due = Friday, Notified = true, Done = true });
        }
        using var reopened = new Store(path);
        Assert.Equal("pending", reopened.Due(Friday)!.Title);
        Assert.True(reopened.List(Kind.Task).Single(t => t.Done).Notified);
    }
    [Fact]
    public void MigrateLegacy()
    {
        var file = Path.Combine(folder, "old.db");
        using (var seed = new Store(file))
        {
            seed.Save(new Item(Kind.Rule) { Title = "rule", Due = Friday });
        }
        using var probe = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={file};Pooling=False;Foreign Keys=False"); probe.Open();
        using var sql = probe.CreateCommand();
        sql.CommandText = """
            ALTER TABLE tasks ADD COLUMN due_time TEXT;
            ALTER TABLE tasks ADD COLUMN snooze_until TEXT;
            INSERT INTO tasks(title,created_at,due_time,remind_time,snooze_until,recurring_id) VALUES
            ('snooze','2026-01-01','2026-01-02','2026-01-03','2026-01-04',1),
            ('remind','2026-01-01','2026-01-02','2026-01-03',NULL,99),
            ('due','2026-01-01','2026-01-02',NULL,NULL,NULL);
            """;
        sql.ExecuteNonQuery();
        using (var db = new Store(file))
        {
            var rows = db.List(Kind.Task);
            Assert.Equal(new[] { 2, 3, 4 }, rows.Select(t => t.Due!.Value.Day));
            Assert.Equal(1L, rows[2].RuleId); Assert.Null(rows[1].RuleId);
            db.Delete(Assert.Single(db.List(Kind.Rule)));
            Assert.All(db.List(Kind.Task), t => Assert.Null(t.RuleId));
        }
        sql.CommandText = "SELECT count(*) FROM pragma_table_info('tasks') WHERE name IN ('snooze_until','due_time')";
        Assert.Equal(0L, sql.ExecuteScalar());
        using var again = new Store(file); Assert.Equal(3, again.List(Kind.Task).Count);
    }
    [Fact]
    public void MigrationFailureLeavesOriginalIntact()
    {
        var file = Path.Combine(folder, "rollback-legacy.db");
        using var probe = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={file};Pooling=False"); probe.Open();
        using var sql = probe.CreateCommand();
        sql.CommandText = """
            CREATE TABLE tasks(id INTEGER PRIMARY KEY,title TEXT,description TEXT,start_time TEXT,
                remind_time TEXT,due_time TEXT,status INTEGER,tags TEXT,recurring_id INTEGER,
                notified INTEGER,created_at TEXT,updated_at TEXT,completed_at TEXT);
            INSERT INTO tasks(id,title,due_time,created_at) VALUES(17,NULL,'2026-01-05','2026-01-01');
            """;
        sql.ExecuteNonQuery();
        Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() => new Store(file));
        sql.CommandText = "SELECT due_time FROM tasks WHERE id=17";
        Assert.Equal("2026-01-05", sql.ExecuteScalar());
    }
    [Fact]
    public void StaleReminderCannotOverwrite()
    {
        using var db = new Store(":memory:");
        db.Save(new Item(Kind.Task) { Title = "test", Due = DateTime.Today.AddDays(-1) });
        var stale = Assert.Single(db.List(Kind.Task));
        var future = DateTime.Today.AddDays(2);
        db.Save(stale with { Due = future }); db.Resolve(stale, null);
        Assert.Equal(future, Assert.Single(db.List(Kind.Task)).Due); Assert.False(db.List(Kind.Task)[0].Done);
        db.Save(stale with { Title = "edited" }); db.Resolve(stale, future);
        var changed = Assert.Single(db.List(Kind.Task)); Assert.Equal("edited", changed.Title); Assert.Equal(future, changed.Due);
        db.Delete(changed); db.Resolve(stale, null); Assert.Empty(db.List(Kind.Task));
    }
    [Fact]
    public void ThreeLogBackups()
    {
        Log.Folder = folder;
        try
        {
            var file = Path.Combine(folder, "Trado.log");
            for (int i = 0; i < 4; i++)
            {
                File.WriteAllText(file, new string((char)('a' + i), 2000001)); Log.Write(new Exception("rotation"));
            }
            Assert.Equal('d', File.ReadAllText(file + ".1")[0]);
            Assert.Equal('b', File.ReadAllText(file + ".3")[0]);
            Assert.False(File.Exists(file + ".4"));
        }
        finally { Log.Folder = null; }
    }
    [Fact]
    public void CopyOnly()
    {
        string original = Path.Combine(folder, "old.db"); using (var db = new Store(original)) { db.Save(new Item(Kind.Note) { Title = "old" }); }
        var copy = Path.Combine(folder, "copy.db"); Store.Snapshot(original, copy);
        using (var db = new Store(copy)) { db.Delete(Assert.Single(db.List(Kind.Note))); }
        using var restored = new Store(original); Assert.Single(restored.List(Kind.Note));
    }
    [Fact]
    public void ImportedSnapshot()
    {
        var path = Environment.GetEnvironmentVariable("TRADO_TEST_COPY"); if (path == null) return;
        var file = Path.Combine(folder, "clone.db"); Store.Snapshot(path, file); using var db = new Store(file);
        foreach (Kind k in Enum.GetValues<Kind>())
        {
            var rows = db.List(k); Assert.NotEmpty(rows);
            foreach (var x in rows) db.Save(x);
            Assert.Equal(rows.Count, db.List(k).Count);
        }
    }
    [Fact]
    public void Desktop()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var app = VisualTestApp();
                using var db = new Store(":memory:");
                var cal = new Calendar(Path.Combine(folder, "cal.json"), key => Task.FromResult(Month(key)));
                var due = DateTime.Now.AddMinutes(8);
                foreach (string name in new[] { "阅读二十分钟", "给阳台的薄荷浇水", "整理书桌", "去驿站取快递", "归还图书", "去公园散步", "整理旅行照片" }) { db.Save(new Item(Kind.Task) { Title = name, Due = due }); due = due.AddMinutes(16); }
                foreach (string name in new[] { "准备早餐", "晨间拉伸" })
                    db.Save(new Item(Kind.Task) { Title = name, Done = true, Completed = DateTime.Now, Due = due });
                db.Save(new Item(Kind.Note) { Title = "购物清单：牛奶、燕麦、苹果" });
                db.Save(new Item(Kind.Note) { Title = "周末去郊游", Description = "带上相机、水壶和野餐垫" });
                var window = new MainWindow(db, cal, true); window.Show(); window.UpdateLayout();
                Assert.NotEmpty(window.Rows.Children); Assert.Empty(window.Alert.Text);
                Assert.Contains(window.Notes.Children.OfType<StackPanel>().SelectMany(n => n.Children.OfType<TextBlock>()), t => t.Text == "带上相机、水壶和野餐垫");
                var snap = Environment.GetEnvironmentVariable("TRADO_IMAGE");
                static IEnumerable<string> Names(Drawing drawing)
                {
                    if (drawing is GlyphRunDrawing g) return g.GlyphRun.GlyphTypeface.FamilyNames.Values;
                    if (drawing is DrawingGroup group) return group.Children.SelectMany(Names);
                    return [];
                }
                Assert.Contains("Inter", Names(VisualTreeHelper.GetDrawing(window.Count)));
                Assert.Equal(3, window.Tabs.Children.Count);
                Assert.Equal(2, ((FrameworkElement)window.Notes.Children[0]).ContextMenu.Items.Count);
                if (Fonts.SystemFontFamilies.Any(f => f.Source == "HarmonyOS Sans SC")) Assert.Contains("HarmonyOS Sans SC", Names(VisualTreeHelper.GetDrawing(window.Heading)));
                void Capture(Window window, string name)
                {
                    if (snap == null) return;
                    var image = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32); image.Render(window);
                    var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image)); using var stream = File.Create(Path.Combine(Path.GetDirectoryName(snap)!, name)); encoder.Save(stream);
                }
                Assert.Equal(4,window.ProgressTrack.ActualHeight);
                void CheckProgress(int count)
                {
                    window.ProgressFill.BeginAnimation(FrameworkElement.WidthProperty,null);
                    window.UpdateLayout();
                    var today = db.List(Kind.Task).Count(x => x.Due?.Date == DateTime.Today || x.Completed?.Date == DateTime.Today);
                    Assert.Equal($"{count} / {today}",window.Count.Text);
                    double expected = today == 0 ? 0 : window.ProgressTrack.ActualWidth * count / today;
                    Assert.InRange(Math.Abs(window.ProgressFill.ActualWidth - expected),0,1);
                }
                CheckProgress(2);
                Capture(window, Path.GetFileName(snap) ?? "Main.png");
                window.Width = window.MinWidth; window.Height = window.MinHeight; window.UpdateLayout();
                CheckProgress(2); Capture(window,"Compact.png");
                window.Width = 996; window.Height = 718; window.UpdateLayout();
                void Tray(string title)
                {
                    var action = Assert.Single(window.TrayActions.OfType<System.Windows.Forms.ToolStripMenuItem>(), t => t.Text == title);
                    action.PerformClick();
                }
                window.WindowState = WindowState.Minimized;
                Assert.Equal(WindowState.Minimized, window.WindowState); Assert.True(window.ShowInTaskbar);
                Tray("打开 Trado"); window.UpdateLayout();
                window.CloseButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.True(window.Pill.Topmost); Assert.False(window.IsVisible); Assert.True(window.Pill.IsVisible);
                Assert.True(window.Pill.AllowsTransparency); Assert.False(window.Pill.ShowInTaskbar);
                Assert.Equal(40, window.Pill.Face.ActualHeight);
                Capture(window.Pill,"Capsule.png");
                var bitmap = new RenderTargetBitmap((int)window.Pill.ActualWidth,(int)window.Pill.ActualHeight,96,96,PixelFormats.Pbgra32);
                bitmap.Render(window.Pill);
                byte[] pixel = new byte[4];
                bitmap.CopyPixels(new Int32Rect(0,0,1,1),pixel,4,0); Assert.Equal(0,pixel[3]);
                bitmap.CopyPixels(new Int32Rect(bitmap.PixelWidth/2,bitmap.PixelHeight/2,1,1),pixel,4,0); Assert.True(pixel[3]>200);
                Tray("显示悬浮胶囊"); Assert.False(window.IsVisible);
                Tray("显示悬浮胶囊"); Assert.True(window.Pill.IsVisible);
                Tray("打开 Trado"); Assert.True(window.Full.IsVisible); Assert.True(window.ShowInTaskbar);
                db.PillPosition = "80,75";
                window.Close(); window.Dispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.Background);
                Assert.True(window.Pill.IsVisible);
                Assert.Equal(new Point(80,75),window.Pill.PointToScreen(new Point()));
                Tray("新建任务"); window.UpdateLayout();
                Assert.True(window.Full.IsVisible);
                Assert.Single(window.OwnedWindows.OfType<Editor>()).Close();
                void VerifyEditing(UIElement row)
                {
                    void Click(int count)
                    {
                        var click = new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount, System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent };
                        click.GetType().GetProperty("ClickCount")!.SetValue(click,count);
                        row.RaiseEvent(click);
                    }
                    Click(1);Assert.Empty(window.OwnedWindows.OfType<Editor>());
                    Click(2);Assert.Single(window.OwnedWindows.OfType<Editor>()).Close();
                }
                Prompt AskDelete(UIElement element)
                {
                    var menu = ((FrameworkElement)element).ContextMenu;
                    ((MenuItem)menu.Items[1]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    var dialog = Assert.Single(window.OwnedWindows.OfType<Prompt>());
                    dialog.UpdateLayout();
                    Assert.False(window.IsEnabled); Assert.True(dialog.IsEnabled);
                    Assert.False(dialog.AcceptButton.IsDefault);
                    Assert.Same(dialog.CancelButton,System.Windows.Input.FocusManager.GetFocusedElement(dialog));
                    return dialog;
                }
                VerifyEditing(window.Notes.Children[0]);
                var notePrompt = AskDelete(window.Notes.Children[0]);
                Assert.Equal("删除常驻备忘？",notePrompt.Title);
                notePrompt.CancelButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.True(window.IsEnabled); Assert.Equal(2,db.List(Kind.Note).Count);
                var rulePrompt = Prompt.Deletion(window,new Item(Kind.Rule){Title=new string('测',600)});
                rulePrompt.Show(); rulePrompt.UpdateLayout();
                Assert.Contains("已生成的任务会保留",rulePrompt.Details.Text);
                Assert.InRange(rulePrompt.ActualHeight,180,360); rulePrompt.Close();
                var startup = new Prompt("首次导入","备份并导入旧版数据。","备份并导入");
                startup.Dispatcher.BeginInvoke(() => startup.AcceptButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
                startup.ShowDialog(); Assert.True(startup.Accepted);
                window.Tabs.Children[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var firstRow = window.Rows.Children.OfType<Border>().First();
                VerifyEditing(firstRow);
                var taskPrompt = AskDelete(firstRow);
                Assert.Equal("删除任务？",taskPrompt.Title); Capture(taskPrompt,"Delete.png");
                taskPrompt.Close(); Assert.False(taskPrompt.Accepted); Assert.True(window.IsEnabled);
                var track = Assert.Single(((DockPanel)firstRow.Child).Children.OfType<Grid>());
                var toggle = Assert.Single(track.Children.OfType<Button>());
                var empty = Assert.Single(((Grid)toggle.Content).Children.OfType<System.Windows.Shapes.Ellipse>());
                Assert.Equal(Brushes.White, empty.Fill);
                toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.True(db.List(Kind.Task)[0].Done); CheckProgress(3);
                foreach (Button tab in window.Tabs.Children) { tab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); window.UpdateLayout(); }
                window.CloseButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); window.UpdateLayout(); Assert.True(window.Pill.Topmost); Assert.True(window.Pill.IsVisible);
                Tray("打开 Trado"); window.UpdateLayout(); Assert.False(window.Pill.IsVisible); Assert.True(window.Full.IsVisible);
                foreach (Kind k in Enum.GetValues<Kind>())
                {
                    var edit = new Editor(new Item(k), cal, db) { Owner = window }; edit.Show(); edit.UpdateLayout();
                    if (k == Kind.Task)
                    {
                        Assert.True(edit.UseStart.IsChecked);
                        Assert.InRange((edit.Date.SelectedDate!.Value + TimeSpan.Parse(edit.TimeBox.Text) - DateTime.Now).TotalMinutes, 58, 60);
                        Assert.Equal(edit.Date.ActualHeight,edit.TimeBox.ActualHeight);
                        Assert.Equal(edit.TitleBox.ActualHeight,edit.TimeBox.ActualHeight);
                        Capture(edit, "Editor.png");
                        var button = (Button)edit.Date.Template.FindName("PART_Button", edit.Date);
                        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Assert.True(edit.Date.IsDropDownOpen); edit.Date.IsDropDownOpen = false;
                    }
                    if (k == Kind.Rule)
                    {
                        edit.Frequency.IsDropDownOpen = true; edit.Frequency.SelectedIndex = 1; edit.Frequency.IsDropDownOpen = false;
                        Assert.Equal(7, edit.Days.Children.Count);
                        edit.TitleBox.Text = "备份家庭相册";
                        edit.Frequency.SelectedIndex = 3;
                        edit.QuarterMonth.SelectedIndex = 2;
                        ((CheckBox)edit.Days.Children[19]).IsChecked = true;
                        edit.Shift.SelectedIndex = 2;
                        Assert.Contains("第 3 个月 20 日 · 休市顺延", edit.PreviewText.Text);
                        edit.UpdateLayout(); Capture(edit, "Quarter.png");
                        edit.Mode.SelectedIndex = 2;
                        edit.Ordinal.Text = "0";
                        edit.SaveButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Assert.False(edit.Saved);
                        edit.Error.Text = "";
                        edit.Ordinal.Text = "2"; edit.UpdateLayout();
                        Assert.Contains("每季度倒数第 2 个交易日", edit.PreviewText.Text);
                        Assert.Equal(edit.RepeatTime.TranslatePoint(new Point(edit.RepeatTime.ActualWidth,0),edit).X,
                            edit.Mode.TranslatePoint(new Point(edit.Mode.ActualWidth,0),edit).X, 1);
                        Capture(edit, "Rule.png");
                        edit.SaveButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Assert.True(edit.Saved,edit.Error.Text);
                        var saved = Assert.Single(db.List(Kind.Rule)); Assert.Equal(-2,saved.Rank);
                        Assert.Equal(HolidayShift.Skip,saved.Shift); Assert.Empty(saved.Days);
                        var reopened = new Editor(saved,cal,db);
                        Assert.Equal(3,reopened.Frequency.SelectedIndex); Assert.Equal(2,reopened.Mode.SelectedIndex);
                        reopened.Close(); db.Delete(saved); continue;
                    }
                    edit.Close();
                }
                foreach (var row in db.List(Kind.Task)) db.Delete(row);
                window.Tabs.Children[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); CheckProgress(0);
                db.Save(new Item(Kind.Task) { Title = "已完成", Due = DateTime.Now, Done = true });
                window.Tabs.Children[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); CheckProgress(1);
                db.Delete(Assert.Single(db.List(Kind.Task)));
                window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
                var past = DateTime.Now.AddMinutes(-3);
                db.Save(new Item(Kind.Task) { Title = "first", Due = past });
                db.Save(new Item(Kind.Task) { Title = "second", Due = past });
                var task = db.List(Kind.Task)[0]; var popup = new Reminder(task, db, cal);
                var typing = new TextBox { Text = "abc", CaretIndex = 3 };
                var other = new Window { Content = typing, Width = 240, Height = 100 };
                other.Show();
                other.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Loaded);
                other.Activate(); typing.Focus();
                Assert.True(typing.IsKeyboardFocused);
                popup.Show();
                popup.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
                Assert.True(typing.IsKeyboardFocused, $"other={other.IsActive}, popup={popup.IsActive}, focus={System.Windows.Input.Keyboard.FocusedElement}");
                Assert.Equal(3, typing.CaretIndex);
                Assert.False(popup.ShowActivated);
                Assert.False(popup.IsActive);
                Assert.InRange(SystemParameters.WorkArea.Right - popup.Left - popup.ActualWidth, 14, 18);
                Assert.InRange(SystemParameters.WorkArea.Bottom - popup.Top - popup.ActualHeight, 14, 18);
                popup.Activate(); popup.Minutes.Focus();
                Assert.True(popup.Minutes.IsKeyboardFocused);
                other.Close();
                popup.Close(); Assert.True(popup.IsVisible);
                Assert.Equal(Visibility.Collapsed,popup.Details.Visibility);
                Assert.True(popup.Defer.IsDefault);Assert.False(popup.Finish.Focusable);
                popup.ContentPanel.BeginAnimation(UIElement.OpacityProperty,null);
                popup.Subject.Text="去图书馆还书";
                popup.Details.Text="出门前带上借书证和两本旅行随笔。";
                Assert.Equal("延后 9m",popup.DelayLabel.Text);
                foreach (Button preset in popup.Options.Children.OfType<Button>().Where(b=>b!=popup.Tomorrow).Reverse())
                {
                    preset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.Equal("延后 "+preset.Content,popup.DelayLabel.Text);
                    Assert.Equal("Selected",preset.Tag);
                    Assert.Single(popup.Options.Children.OfType<Button>(),b=>b.Tag!=null);
                    Assert.True(popup.IsVisible); Assert.Equal(task,db.Due(DateTime.Now));
                }
                popup.UpdateLayout();Capture(popup,"Reminder.png");
                Assert.Equal(popup.Minutes.ActualHeight,popup.Units.ActualHeight);
                Assert.Equal(popup.Minutes.ActualHeight,popup.Tomorrow.ActualHeight);
                Assert.Equal(48,popup.Defer.ActualHeight);
                popup.Tomorrow.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                popup.Minutes.Text="25"; Assert.Equal("延后 25m",popup.DelayLabel.Text);
                Assert.Null(popup.Tomorrow.Tag);
                popup.Units.SelectedIndex=1;Assert.Equal("延后 25h",popup.DelayLabel.Text);
                popup.Finish.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Assert.False(popup.IsVisible); Assert.True(db.List(Kind.Task)[0].Done);
                var active = db.List(Kind.Task)[1]; var later = new Reminder(active, db, cal); later.Show(); later.Minutes.Text = "0"; later.Defer.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Assert.True(later.IsVisible); Assert.NotEmpty(later.Error.Text);
                later.Minutes.Text = "9"; later.Defer.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Assert.False(later.IsVisible);
                Assert.True(db.List(Kind.Task)[1].Due > DateTime.Now);
                db.Save(active);
                var holiday = DateTime.Today.AddDays(1);
                while (holiday.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) holiday=holiday.AddDays(1);
                var market = new Calendar(Path.Combine(folder,"holiday.json"), key => Task.FromResult(Month(key).Replace(
                    $"\"{holiday:yyyy-MM-dd}\",\"jybz\":\"1\"", $"\"{holiday:yyyy-MM-dd}\",\"jybz\":\"0\"")));
                var tomorrow = new Reminder(active, db, market);
                tomorrow.Show(); tomorrow.Minutes.Text = "0";
                tomorrow.Tomorrow.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.True(tomorrow.IsVisible);Assert.Equal(active,db.Due(DateTime.Now));
                Assert.Equal("延后至下个交易日 09:00",tomorrow.DelayLabel.Text);
                tomorrow.ContentPanel.BeginAnimation(UIElement.OpacityProperty,null);
                tomorrow.UpdateLayout();Capture(tomorrow,"NextDay.png");
                tomorrow.Defer.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.False(tomorrow.IsVisible);
                var expected = holiday.AddDays(1);
                while (expected.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) expected = expected.AddDays(1);
                Assert.Equal(expected.AddHours(9), db.List(Kind.Task).Single(x=>x.Id==active.Id).Due);
                foreach (var row in db.List(Kind.Task)) db.Delete(row);
                void Status(string expected)
                {
                    window.Refresh();
                    Assert.Equal(expected, window.NextName.Text);
                    Assert.Equal(expected, window.Pill.PillName.Text);
                }
                db.Save(new Item(Kind.Task) { Title = "明天", Due = DateTime.Today.AddDays(1) });
                Status("今日暂无任务");
                db.Save(new Item(Kind.Task) { Title = "今天", Due = DateTime.Today });
                Status("今天");
                var work = db.List(Kind.Task).Single(x => x.Title == "今天");
                db.Save(work with { Done = true, Completed = DateTime.Now });
                Status("✓ 今日任务已全部完成");
                Assert.Empty(window.NextTime.Text);
                Assert.Equal(Visibility.Collapsed, window.Pill.Badge.Visibility);
                db.Save(work);
                Status("今天");
                foreach (var row in db.List(Kind.Task)) db.Delete(row);
                var friday = DateTime.Today.AddDays(-7 - (7 + (int)DateTime.Today.DayOfWeek - 5) % 7).AddHours(10);
                db.Save(new Item(Kind.Rule) { Title = "overnight", Created = friday, Due = friday });
                void Pulse(DateTime time) => window.CheckSchedule(time).GetAwaiter().GetResult();
                Reminder Current() => Assert.Single(app.Windows.OfType<Reminder>());
                window.CloseButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Tray("显示悬浮胶囊"); Assert.False(window.IsVisible);
                Pulse(friday); var first = Current(); Assert.True(window.IsEnabled); Assert.True(first.IsVisible);
                Pulse(friday.AddDays(1)); Assert.Same(first, Current());
                var monday = friday.AddDays(3); Pulse(monday);
                Assert.False(first.IsVisible); var second = Current();
                Assert.Equal(monday, Assert.Single(db.List(Kind.Task)).Due);
                var record = db.List(Kind.Task)[0];
                db.Save(record with { Due = monday.AddHours(1) }); Pulse(monday); Assert.False(second.IsVisible);
                Pulse(monday.AddHours(1)); var third = Current();
                db.Delete(record); Pulse(monday.AddHours(1)); Assert.False(third.IsVisible);
                Tray("打开 Trado"); Assert.True(window.Full.IsVisible);
                db.Save(new Item(Kind.Task) { Title = "one", Due = friday });
                db.Save(new Item(Kind.Task) { Title = "two", Due = friday });
                Pulse(monday); var one = Current(); Assert.Equal("one", one.Subject.Text);
                db.Save(db.List(Kind.Task)[0] with { Done = true, Notified = true }); Pulse(monday);
                Assert.False(one.IsVisible); Assert.Equal("two", Current().Subject.Text);
                var deleteNote = AskDelete(window.Notes.Children[0]);
                Assert.True(Current().IsEnabled); Tray("新建任务");
                Assert.Empty(window.OwnedWindows.OfType<Editor>());
                deleteNote.AcceptButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Single(db.List(Kind.Note)); Assert.True(window.IsEnabled);
                VerifyHotkey(window);
                var added = Assert.Single(db.List(Kind.Task), t => t.Title == "快捷键新建");
                Assert.NotNull(added.Start); Assert.Equal(Friday.AddHours(1), added.Due);
                var revise = new Editor(added, cal, db) { Owner = window }; revise.Show();
                revise.TitleBox.Text = "保存修改"; revise.SaveButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.True(revise.Saved, revise.Error.Text); Assert.Contains(db.List(Kind.Task), t => t.Title == "保存修改");
                Current().Finish.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Assert.Empty(app.Windows.OfType<Reminder>());
                Assert.Empty(window.Alert.Text);
                Tray("退出程序");
                window.Dispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.Background);
                Assert.False(window.IsVisible); app.Shutdown();
            }
            catch (Exception e) { failure = e; }
        }); thread.SetApartmentState(ApartmentState.STA); thread.Start(); Assert.True(thread.Join(15000)); Assert.Null(failure);
    }
}
