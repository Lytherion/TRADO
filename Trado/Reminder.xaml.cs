using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;

namespace Trado;

public partial class Reminder : Window
{
    readonly Item item;
    readonly Store store;
    readonly Calendar calendar;
    bool resolved;
    internal void CheckCurrent(DateTime now)
    {
        var current = store.Pending(item.Id, now);
        if (current == null || current.Due != item.Due)
        {
            resolved = true;
            Close();
            return;
        }
        Subject.Text = current.Title;
        Details.Text = current.Description;
    }
    internal Reminder(Item item, Store store, Calendar calendar)
    {
        InitializeComponent(); this.item = item; this.store = store; this.calendar = calendar;
        Subject.Text = item.Title; Details.Text = item.Description; Due.Text = item.Due?.ToString("MM/dd   HH:mm");
        Minutes.TextChanged += (_, _) => UpdateSelection();
        Units.SelectionChanged += (_, _) => UpdateSelection();
        UpdateSelection();
        Closing += (_, args) => args.Cancel = !resolved;
        SourceInitialized += (_, _) => App.Glass(this);
        SizeChanged += Place;
        Loaded += (_, _) => ContentPanel.BeginAnimation(OpacityProperty, new DoubleAnimation(.15, 1, TimeSpan.FromMilliseconds(210)));
    }
    void Place(object sender, SizeChangedEventArgs e)
    {
        var work = SystemParameters.WorkArea;
        Left = Math.Max(work.Left, work.Right - ActualWidth - 16);
        Top = Math.Max(work.Top, work.Bottom - ActualHeight - 16);
    }
    void Drag(object sender, MouseButtonEventArgs e)
    {
        SizeChanged -= Place;
        DragMove();
    }
    enum Choice { Complete, Delay, NextDay }
    Choice selection;
    void UpdateSelection(bool nextDay = false)
    {
        selection = nextDay ? Choice.NextDay : Choice.Delay;
        Error.Text = "";
        var input = Minutes.Text.Trim();
        var hours = Units.SelectedIndex == 1;
        int.TryParse(input.Length == 0 ? "9" : input, out int value);
        var valid = value >= 1 && value <= (hours ? 8760 : 525600);
        DelayLabel.Text = nextDay ? "延后至下个交易日 09:00"
            : valid ? $"延后 {value}{(hours ? "h" : "m")}" : "延后";
        foreach (Button button in Options.Children)
        {
            var selected = nextDay ? button == Tomorrow
                : valid && button.CommandParameter?.ToString() == (hours ? value * 60 : value).ToString();
            button.Tag = selected ? "Selected" : null;
        }
    }
    void Quick(object sender, RoutedEventArgs args)
    {
        int minutes = int.Parse((string)((Button)sender).CommandParameter);
        Units.SelectedIndex = minutes == 60 ? 1 : 0;
        Minutes.Text = minutes == 60 ? "1" : minutes.ToString();
        UpdateSelection();
        Minutes.Focus();
        Minutes.SelectAll();
    }
    void NextDay(object sender, RoutedEventArgs args)
    {
        Minutes.Clear();
        Units.SelectedIndex = 0;
        UpdateSelection(true);
        Defer.Focus();
    }
    void Complete(object sender, RoutedEventArgs args) => Commit(Choice.Complete);
    void Later(object sender, RoutedEventArgs args) => Commit(selection);
    async void Commit(Choice choice)
    {
        if (!ContentPanel.IsEnabled) return;
        ContentPanel.IsEnabled = false;
        try
        {
            DateTime? snooze = null;
            if (choice == Choice.NextDay)
                snooze = (await calendar.NextTradingDate(DateTime.Today)).AddHours(9);
            else if (choice == Choice.Delay)
            {
                var input = Minutes.Text.Trim();
                if (!int.TryParse(input.Length == 0 ? "9" : input, out int n) || n < 1 || n > 525600) throw new ArgumentException("请填写 1 分钟至 1 年之间的整数");
                snooze = await calendar.Snooze(DateTime.Now, n * (Units.SelectedIndex == 1 ? 60 : 1));
            }
            if (resolved) return;
            store.Resolve(item, snooze, detach: choice == Choice.NextDay);
            resolved = true;
            Close();
        }
        catch (Exception ex) { Log.Write(ex); Error.Text = ex.Message; ContentPanel.IsEnabled = true; }
    }
}
