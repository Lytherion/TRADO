using System.Windows;
using System.Windows.Input;
using Forms = System.Windows.Forms;

namespace Trado;

public partial class MainWindow
{
    readonly Forms.ContextMenuStrip trayMenu = new();
    internal Forms.ToolStripItemCollection TrayActions => trayMenu.Items;
    readonly Forms.ToolStripMenuItem capsule = new("显示悬浮胶囊");
    readonly Forms.NotifyIcon tray = new();
    System.Drawing.Icon? trayIcon;

    void SetupTray()
    {
        using var stream = Application.GetResourceStream(new Uri("/Trado;component/Assets/Trado.ico", UriKind.Relative)).Stream;
        trayIcon = new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize);
        tray.Icon = trayIcon;
        tray.Text = preview ? "Trado · 试用" : "Trado";
        trayMenu.Items.Add("打开 Trado", null, (_, _) => RestoreMain());
        trayMenu.Items.Add("新建任务", null, (_, _) => QuickAdd());
        trayMenu.Items.Add(new Forms.ToolStripSeparator());
        trayMenu.Items.Add(capsule);
        capsule.Click += (_, _) => TogglePill();
        trayMenu.Items.Add(new Forms.ToolStripSeparator());
        trayMenu.Items.Add("退出程序", null, (_, _) => Dispatcher.BeginInvoke(ExitProgram));
        tray.ContextMenuStrip = trayMenu;
        tray.MouseDoubleClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) RestoreMain(); };
        tray.Visible = true;
    }

    void DisposeTray()
    {
        tray.Visible = false;
        tray.Dispose();
        trayMenu.Dispose();
        trayIcon?.Dispose();
    }

    void ExitProgram()
    {
        if (closing) return;
        if (deletion != null) { deletion.Activate(); return; }
        if (editor != null) { RestoreMain(); editor.Activate(); return; }
        if (reminder != null) { reminder.Activate(); return; }
        closing = true;
        Close();
    }

    void QuickAdd()
    {
        if (closing) return;
        if (deletion != null) { deletion.Activate(); return; }
        RestoreMain();
        Edit(new Item(Kind.Task));
    }

    void TogglePill()
    {
        if (Pill.IsVisible)
        {
            Pill.Hide();
            capsule.Checked = false;
        }
        else Collapse();
    }

    void Collapse()
    {
        if (closing) return;
        if (deletion != null) { deletion.Activate(); return; }
        if (editor != null) { editor.Activate(); return; }
        if (!Pill.IsVisible) Pill.Display();
        Hide();
        capsule.Checked = true;
    }

    void RestoreMain()
    {
        if (closing) return;
        if (deletion != null) { deletion.Activate(); return; }
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Pill.Hide();
        capsule.Checked = false;
        Activate();
    }

    void Drag(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }
}
