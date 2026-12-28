namespace Trado;

enum HolidayShift { Skip, Earlier, Later }

enum Kind { Task, Rule, Note }

sealed record Item(Kind Kind)
{
    public long Id { get; init; }
    public string Title { get; init; } = "";
    public string Description { get; init; } = "";
    public string Tags { get; init; } = "";
    public DateTime? Start { get; init; }
    public DateTime? Due { get; init; }
    public bool Done { get; init; }
    public bool Notified { get; init; }
    public long? RuleId { get; init; }
    public DateTime Created { get; init; } = DateTime.Now;
    public DateTime? Completed { get; init; }
    public string Repeat { get; init; } = "daily";
    public int[] Days { get; init; } = [];
    public bool Active { get; init; } = true;
    public int Interval { get; init; } = 1;
    public DateTime? Until { get; init; }
    public DateTime? Last { get; init; }

    // Zero selects calendar dates. Negative ranks count from the end of the period.
    public int Rank { get; init; }
    public int QuarterMonth { get; init; } = 1;
    public HolidayShift Shift { get; init; }

    bool Eligible(DateTime day) => Active && !(day > Until || Last >= day || day < Created.Date);

    static DateTime PeriodStart(string repeat, DateTime day) => repeat switch
    {
        "weekly" => day.AddDays(-(((int)day.DayOfWeek + 6) % 7)),
        "monthly" => new(day.Year, day.Month, 1),
        "quarterly" => new(day.Year, 1 + (day.Month - 1) / 3 * 3, 1),
        _ => throw new InvalidDataException("无法识别的循环类型：" + repeat)
    };

    bool InCycle(DateTime day)
    {
        var start = PeriodStart(Repeat, Created.Date);
        var current = PeriodStart(Repeat, day);
        int months = (current.Year - start.Year) * 12 + current.Month - start.Month;
        int periods = Repeat == "weekly" ? (current - start).Days / 7 : months / (Repeat == "quarterly" ? 3 : 1);
        return periods % Interval == 0;
    }

    public bool Matches(DateTime day)
    {
        day = day.Date;
        if (!Eligible(day) || Rank != 0) return false;
        if (Repeat == "daily") return (day - Created.Date).Days % Interval == 0;
        if (!InCycle(day)) return false;
        if (Repeat == "weekly") return Days.Contains(((int)day.DayOfWeek + 6) % 7);
        return (Repeat != "quarterly" || (day.Month - 1) % 3 + 1 == QuarterMonth) && Days.Contains(day.Day);
    }

    // The scheduler already checked that today is a trading day.
    public async Task<bool> MatchesTradingDay(DateTime today, Calendar calendar)
    {
        today = today.Date;
        if (!Eligible(today)) return false;
        if (Rank != 0)
        {
            if (!InCycle(today)) return false;
            var start = PeriodStart(Repeat, today);
            int step = -Math.Sign(Rank);
            int count = 1;
            for (var d = today.AddDays(step); PeriodStart(Repeat, d) == start; d = d.AddDays(step))
            {
                if (count > Math.Abs(Rank)) return false;
                if (await calendar.Trading(d)) count++;
            }
            return count == Math.Abs(Rank);
        }
        if (Matches(today)) return true;
        if (Shift == HolidayShift.Skip) return false;
        // Only the contiguous closure next to today can shift onto today, even across quarters.
        int direction = Shift == HolidayShift.Earlier ? 1 : -1;
        for (int i = 1; i <= 366; i++)
        {
            var d = today.AddDays(direction * i);
            if (d < Created.Date || d > Until || await calendar.Trading(d)) return false;
            if (Matches(d)) return true;
        }
        throw new InvalidDataException("无法确定连续休市区间");
    }

    public string Pattern
    {
        get
        {
            var period = Repeat switch { "weekly" => "周", "monthly" => "月", "quarterly" => "季度", _ => "个交易日" };
            string label = Interval == 1 ? "每" + period : $"每 {Interval} {period}";
            if (Rank != 0) label += (Rank < 0 ? "倒数" : "") + $"第 {Math.Abs(Rank)} 个交易日";
            else if (Repeat != "daily")
            {
                if (Repeat == "quarterly") label += $"第 {QuarterMonth} 个月";
                label += Repeat == "weekly" ? string.Join("、", Days.Select(d => "一二三四五六日"[d])) : " " + string.Join("、", Days) + " 日";
                label += Shift switch { HolidayShift.Earlier => " · 休市提前", HolidayShift.Later => " · 休市顺延", _ => " · 休市跳过" };
            }
            return label + (Until.HasValue ? $" · 至 {Until:yyyy-MM-dd}" : "") + (!Active ? " · 已停用" : "");
        }
    }
}
