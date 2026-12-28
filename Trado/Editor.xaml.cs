using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Globalization;

namespace Trado;

public partial class Editor : Window
{
    readonly Item item;
    readonly Store store;
    readonly Calendar calendar;
    bool saving;
    internal bool Saving => saving;
    internal bool Saved { get; private set; }
    internal Editor(Item x, Calendar calendar, Store store)
    {
        InitializeComponent(); item = x; this.calendar = calendar; this.store = store;
        SourceInitialized += (_, _) => App.Glass(this);
        MaxHeight = SystemParameters.WorkArea.Height - 20;
        Caption.Text = (x.Id == 0 ? "新建" : "编辑") + (x.Kind switch { Kind.Rule => "循环规则", Kind.Note => "常驻备忘", _ => x.RuleId.HasValue ? "本次任务" : "任务" });
        TitleBox.Text = x.Title; Description.Text = x.Description; Tags.Text = x.Tags;
        Single.Visibility = x.Kind == Kind.Task ? Visibility.Visible : Visibility.Collapsed;
        Rule.Visibility = x.Kind == Kind.Rule ? Visibility.Visible : Visibility.Collapsed;
        var now = DateTime.Now;
        var due = x.Due ?? now.AddHours(1);
        Date.SelectedDate = due.Date; TimeBox.Text = due.ToString("HH:mm"); Done.IsChecked = x.Done;
        UseStart.IsChecked = x.Id == 0 || x.Start.HasValue; Start.SelectedDate = x.Start?.Date ?? now.Date; StartTime.Text = (x.Start ?? now).ToString("HH:mm");
        RepeatTime.Text = x.Due?.ToString("HH:mm") ?? "09:00";
        UseEnd.IsChecked = x.Until.HasValue; End.SelectedDate = x.Until ?? DateTime.Today;
        void Update(object? sender, RoutedEventArgs? args) { StartPanel.Visibility = UseStart.IsChecked == true ? Visibility.Visible : Visibility.Collapsed; End.IsEnabled = UseEnd.IsChecked == true; }
        UseStart.Click += Update; UseEnd.Click += Update; Update(null, null);
        if (x.Kind == Kind.Rule) SetupRule(x);
        Loaded += (_, _) => TitleBox.Focus(); Closing += (_, e) => e.Cancel = saving;
    }
    void SetupRule(Item x)
    {
        Mode.SelectedIndex = x.Rank == 0 ? 0 : x.Rank > 0 ? 1 : 2;
        Ordinal.Text = Math.Max(1, Math.Abs(x.Rank)).ToString();
        QuarterMonth.SelectedIndex = x.QuarterMonth - 1;
        Shift.SelectedIndex = (int)x.Shift;
        int original = x.Repeat switch { "weekly" => 1, "monthly" => 2, "quarterly" => 3, _ => 0 };
        Frequency.SelectionChanged += (_, _) =>
        {
            Days.Children.Clear();
            int type = Frequency.SelectedIndex;
            ((ComboBoxItem)Mode.Items[0]).Content = type == 1 ? "指定星期" : "指定日期";
            int count = type switch { 1 => 7, 2 or 3 => 31, _ => 0 };
            for (int i = 0; i < count; i++)
            {
                int value = type == 1 ? i : i + 1;
                var box = new CheckBox { Content = type == 1 ? "一二三四五六日"[i].ToString() : value.ToString(),
                    Tag = value, IsChecked = type == original && x.Days.Contains(value) };
                box.Checked += (_, _) => PreviewRule();
                box.Unchecked += (_, _) => PreviewRule();
                Days.Children.Add(box);
            }
            PreviewRule();
        };
        Mode.SelectionChanged += (_, _) => PreviewRule();
        Shift.SelectionChanged += (_, _) => PreviewRule();
        QuarterMonth.SelectionChanged += (_, _) => PreviewRule();
        Ordinal.TextChanged += (_, _) => PreviewRule();
        RepeatTime.TextChanged += (_, _) => PreviewRule();
        End.SelectedDateChanged += (_, _) => PreviewRule();
        UseEnd.Click += (_, _) => PreviewRule();
        Frequency.SelectedIndex = original;
    }

    void PreviewRule()
    {
        bool fixedDay = Mode.SelectedIndex == 0;
        Specials.Visibility = Frequency.SelectedIndex == 0 ? Visibility.Collapsed : Visibility.Visible;
        Days.Visibility = ShiftPanel.Visibility = fixedDay ? Visibility.Visible : Visibility.Collapsed;
        QuarterMonth.Visibility = fixedDay && Frequency.SelectedIndex == 3 ? Visibility.Visible : Visibility.Collapsed;
        OrdinalPanel.Visibility = fixedDay ? Visibility.Collapsed : Visibility.Visible;
        try
        {
            var rule = ReadRule(item);
            PreviewText.Text = $"{rule.Pattern}   ·   {rule.Due:HH:mm} 提醒";
        }
        catch (ArgumentException ex) { PreviewText.Text = ex.Message; }
    }

    Item ReadRule(Item result)
    {
        int type = Frequency.SelectedIndex;
        int rank = 0;
        int[] days = [];
        if (type != 0 && Mode.SelectedIndex == 0)
        {
            days = Days.Children.Cast<CheckBox>().Where(b => b.IsChecked == true).Select(b => (int)b.Tag).ToArray();
            if (days.Length == 0) throw new ArgumentException(type == 1 ? "请选择星期，可多选" : "请选择日期，可多选");
        }
        else if (type != 0)
        {
            int max = type switch { 1 => 5, 2 => 23, _ => 66 };
            if (!int.TryParse(Ordinal.Text, out rank) || rank < 1 || rank > max)
                throw new ArgumentException($"交易日序号请输入 1 至 {max} 的整数");
            if (Mode.SelectedIndex == 2) rank = -rank;
        }
        return result with
        {
            Due = DateTime.Today + ReadTime(RepeatTime.Text),
            Repeat = type switch { 1 => "weekly", 2 => "monthly", 3 => "quarterly", _ => "daily" },
            Days = days, Rank = rank,
            QuarterMonth = type == 3 && rank == 0 ? QuarterMonth.SelectedIndex + 1 : 1,
            Shift = days.Length == 0 ? HolidayShift.Skip : (HolidayShift)Shift.SelectedIndex,
            Until = UseEnd.IsChecked == true ? ReadDate(End) : null
        };
    }

    static DateTime ReadDate(DatePicker picker) => picker.SelectedDate ?? throw new ArgumentException("请选择日期");
    static TimeSpan ReadTime(string text) => TimeOnly.TryParseExact(text.Trim(), ["H:mm", "HH:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t.ToTimeSpan() : throw new ArgumentException("请填写有效时间，例如 09:30");
    void Cancel(object sender, RoutedEventArgs args) => Close();
    void Drag(object sender, MouseButtonEventArgs e) => DragMove();
    async void Save(object sender, RoutedEventArgs args)
    {
        if (saving) return;
        saving = true; SaveButton.IsEnabled = Fields.IsEnabled = false;
        try
        {
            var result = item with { Title = TitleBox.Text.Trim(), Description = Description.Text.Trim(), Tags = string.Join(',', Tags.Text.Replace('，', ',').Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)) };
            if (result.Title == "") throw new ArgumentException("请输入标题");
            if (item.Kind == Kind.Task)
            {
                DateTime due = ReadDate(Date) + ReadTime(TimeBox.Text);
                if (!await calendar.Trading(due)) throw new ArgumentException($"{due:yyyy-MM-dd} 不是交易日，请重新选择");
                bool done = Done.IsChecked == true;
                result = result with { Due = due, Start = UseStart.IsChecked == true ? ReadDate(Start) + ReadTime(StartTime.Text) : null, Done = done, Notified = done, Completed = done ? item.Completed : null };
                if (item.Id != 0 && store.List(Kind.Task).FirstOrDefault(t => t.Id == item.Id) != item) throw new InvalidOperationException("任务已变更，请关闭后重新编辑");
            }
            if (item.Kind == Kind.Rule) result = ReadRule(result);
            store.Save(result); saving = false; Saved = true; Close();
        }
        catch (Exception ex) { Log.Write(ex); Error.Text = ex.Message; }
        finally { saving = false; SaveButton.IsEnabled = Fields.IsEnabled = true; }
    }
}
