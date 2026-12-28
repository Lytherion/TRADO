using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using System.Windows.Media;

namespace Trado;

public partial class App : Application
{
    Mutex? instance;
    Store? store;
    protected override void OnStartup(StartupEventArgs e)
    {
        // The import prompt may be the first WPF window. Closing it must not exit the app.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        base.OnStartup(e);
        try
        {
            instance = new Mutex(true, @"Local\Trado2Desktop", out var first);
            if (!first) { new Prompt("Trado 已在运行", "请切换到已打开的窗口，或双击系统托盘中的 Trado 图标。").ShowDialog(); Shutdown(); return; }
            string root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string legacy = Path.Combine(root, "TaskManager");
            bool preview = e.Args.Contains("--preview");
            string folder = Path.Combine(root, preview ? "Trado2Preview" : "Trado2");
            Directory.CreateDirectory(folder); Log.Folder = folder;
            string file = Path.Combine(folder, "tasks.db"), cache = Path.Combine(folder, "calendar.json");
            if (!preview && LegacyRunning()) throw new InvalidOperationException("请先退出旧版 TRADO，避免重复提醒。试用新版请运行 试用.cmd。");
            if (!File.Exists(file) && !preview && File.Exists(Path.Combine(legacy, "tasks.db")))
            {
                var import = new Prompt("首次导入", "请先退出旧版 TRADO。新版会备份旧版数据，再导入独立的数据库。导入后，两版数据不再同步。", "备份并导入");
                import.ShowDialog();
                if (!import.Accepted) { Shutdown(); return; }
                string backup = Path.Combine(folder, $"legacy-{DateTime.Now:yyyyMMdd-HHmmss}.db");
                Store.Snapshot(Path.Combine(legacy, "tasks.db"), backup);
                var temp = backup + ".new"; File.Copy(backup, temp);
                using (var copy = new Store(temp)) foreach (Kind k in Enum.GetValues<Kind>()) copy.List(k);
                File.Move(temp, file);
            }
            if (!File.Exists(cache) && File.Exists(Path.Combine(legacy, "calendar.json"))) File.Copy(Path.Combine(legacy, "calendar.json"), cache);
            store = new Store(file);
            if (preview && store.List(Kind.Task).Count == 0)
            {
                string[] names = ["整理书桌", "给绿植浇水", "阅读二十分钟", "去驿站取快递", "归还图书", "去公园散步", "整理旅行照片"];
                for (int i = 0; i < names.Length; i++) store.Save(new Item(Kind.Task) { Title = names[i], Due = DateTime.Now.AddMinutes(8 + (i - 2) * 24), Done = i < 2, Notified = i < 2 });
                store.Save(new Item(Kind.Note) { Title = "购物清单：牛奶、燕麦、苹果" });
            }
            var main = new MainWindow(store, new Calendar(cache), preview); MainWindow = main; ShutdownMode = ShutdownMode.OnMainWindowClose; main.Show();
        }
        catch (Exception ex) { Log.Write(ex); new Prompt("Trado 启动失败", ex.Message).ShowDialog(); Shutdown(1); }
    }
    static bool LegacyRunning()
    {
        foreach (var p in Process.GetProcessesByName("Trado")) using (p)
        {
            if (p.Id != Environment.ProcessId && p.SessionId == Process.GetCurrentProcess().SessionId) return true;
        }
        return false;
    }
    protected override void OnExit(ExitEventArgs e) { store?.Dispose(); instance?.Dispose(); base.OnExit(e); }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int length);
    internal static void Glass(Window window)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621)) return;
        var handle = new WindowInteropHelper(window).Handle;
        int round = 2, acrylic = 3;
        DwmSetWindowAttribute(handle, 33, ref round, 4);
        if (DwmSetWindowAttribute(handle, 38, ref acrylic, 4) != 0) return;
        HwndSource.FromHwnd(handle).CompositionTarget.BackgroundColor = Colors.Transparent;
        var bg = window.Background.Clone(); bg.Opacity = .88; window.Background = bg;
    }
}
