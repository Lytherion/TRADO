using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Forms = System.Windows.Forms;

namespace Trado;

public partial class Capsule : Window
{
    readonly Store store;
    readonly Action restore;
    readonly Action<Exception> error;
    bool exiting;
    IntPtr handle;

    internal Capsule(Store store, Action restore, Action<Exception> error)
    {
        InitializeComponent();
        this.store = store;
        this.restore = restore;
        this.error = error;
        SourceInitialized += (_, _) => handle = new WindowInteropHelper(this).Handle;
        SizeChanged += (_, _) => { if (IsVisible) Place(); };
        Closing += (_, e) => { if (!exiting) { e.Cancel = true; Hide(); } };
    }

    internal void Finish() { exiting = true; Close(); }

    internal void Update(string name, DateTime? due, string left, DateTime now)
    {
        PillName.Text = name;
        PillName.ToolTip = name;
        PillTime.Text = due?.ToString("HH:mm") ?? "";
        Badge.Visibility = PillTime.Visibility = due.HasValue ? Visibility.Visible : Visibility.Collapsed;
        PillLeft.Text = left;
        bool soon = due <= now.AddMinutes(5);
        Badge.Background = (Brush)FindResource(soon ? "Blue" : "Track");
        PillLeft.Foreground = soon ? Brushes.White : (Brush)FindResource("Blue");
    }

    System.Drawing.Point? anchor;
    internal void Display()
    {
        try
        {
            var parts = store.PillPosition?.Split(',');
            if (parts?.Length == 2 && int.TryParse(parts[0], out var x) && int.TryParse(parts[1], out var y))
                anchor = new(x, y);
        }
        catch (Exception ex) { Log.Write(ex); }
        Show();
        UpdateLayout();
        Place();
    }

    [DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);

    void Place()
    {
        var work = anchor is { } point ? Forms.Screen.FromPoint(point).WorkingArea : Forms.Screen.PrimaryScreen!.WorkingArea;
        if (anchor is { } p && !work.Contains(p)) { anchor = null; work = Forms.Screen.PrimaryScreen!.WorkingArea; }
        var dpi = VisualTreeHelper.GetDpi(this);
        int width = (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX);
        int height = (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY);
        int x = anchor?.X ?? work.Left + (work.Width - width) / 2;
        int y = anchor?.Y ?? work.Top + (int)(8 * dpi.DpiScaleY);
        const uint noSizeOrZOrderOrActivation = 0x15;
        SetWindowPos(handle, IntPtr.Zero, Math.Max(work.Left, Math.Min(x, work.Right - width)),
            Math.Max(work.Top, Math.Min(y, work.Bottom - height)), 0, 0, noSizeOrZOrderOrActivation);
    }

    void Drag(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;
        var before = PointToScreen(new());
        DragMove();
        if (!IsVisible) return;
        var after = PointToScreen(new());
        if ((after - before).Length < SystemParameters.MinimumHorizontalDragDistance) { restore(); return; }
        anchor = new((int)after.X, (int)after.Y);
        Place();
        after = PointToScreen(new());
        try { store.PillPosition = FormattableString.Invariant($"{after.X:0},{after.Y:0}"); }
        catch (Exception ex) { error(ex); }
    }
}
