using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Trado;

public partial class Prompt : Window
{
    internal bool Accepted { get; private set; }

    internal Prompt(string title, string message, string? action = null)
    {
        InitializeComponent();
        Title = Caption.Text = title;
        Details.Text = message;
        AcceptButton.Content = action ?? "知道了";
        if (action == null) CancelButton.Visibility = Visibility.Collapsed;
        Loaded += (_, _) => (action == null ? AcceptButton : CancelButton).Focus();
    }

    internal static Prompt Deletion(Window owner, Item item)
    {
        string kind = item.Kind switch { Kind.Rule => "循环规则", Kind.Note => "常驻备忘", _ => "任务" };
        string message = item.Kind == Kind.Rule ? "已生成的任务会保留，以后不再生成新任务。" : "删除后将无法恢复。";
        var dialog = new Prompt($"删除{kind}？", message, "删除")
        {
            Owner = owner, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        dialog.SubjectBox.Visibility = Visibility.Visible;
        dialog.Subject.Text = item.Title;
        dialog.Mark.Fill = (Brush)dialog.FindResource("Danger");
        dialog.AcceptButton.Style = (Style)dialog.FindResource("DeleteAction");
        return dialog;
    }

    void Accept(object sender, RoutedEventArgs e) { Accepted = true; Close(); }
    void Cancel(object sender, RoutedEventArgs e) => Close();
    void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        Close();
    }
    void Drag(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }
}
