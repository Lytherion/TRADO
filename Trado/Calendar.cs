global using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace Trado;

sealed class Calendar
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(9) };
    readonly Dictionary<string, Dictionary<string, bool>> months = [];
    readonly SemaphoreSlim gate = new(1);
    readonly string file;
    readonly Func<string, Task<string>> fetch;
    public Calendar(string file, Func<string, Task<string>>? fetch = null)
    {
        this.file = file;
        this.fetch = fetch ?? (m => Http.GetStringAsync("https://www.szse.cn/api/report/exchange/onepersistenthour/monthList?month=" + m));
        if (!File.Exists(file)) return;
        try
        {
            var saved = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, bool>>>(File.ReadAllText(file));
            if (saved != null) foreach (var (key, days) in saved) if (days != null && Valid(key, days)) months[key] = days;
        }
        catch (Exception ex) { Log.Write(ex); }
    }
    static bool Valid(string key, Dictionary<string, bool> days) => DateTime.TryParseExact(key + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d)
        && days.Count == DateTime.DaysInMonth(d.Year, d.Month) && Enumerable.Range(1, days.Count).All(i => days.ContainsKey($"{key}-{i:00}"));
    public async Task<bool> Trading(DateTime date)
    {
        string key = date.ToString("yyyy-MM"); await gate.WaitAsync();
        try
        {
            if (!months.TryGetValue(key, out var days))
            {
                using var doc = JsonDocument.Parse(await fetch(key));
                days = doc.RootElement.GetProperty("data").EnumerateArray().ToDictionary(row => row.GetProperty("jyrq").GetString()!, row => row.GetProperty("jybz").ToString() switch { "1" => true, "0" => false, _ => throw new InvalidDataException() });
                if (!Valid(key, days)) throw new InvalidDataException("交易日历不完整");
                months[key] = days;
                try { File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(months)); File.Move(file + ".tmp", file, true); } catch (Exception e) { Log.Write(e); }
            }
            return days[date.ToString("yyyy-MM-dd")];
        }
        catch (Exception ex) { throw new InvalidOperationException($"无法获取 {key} 交易日历，请检查网络", ex); }
        finally { gate.Release(); }
    }
    public async Task<DateTime> Snooze(DateTime now, int minutes)
    {
        if (minutes is < 1 or > 525600) throw new ArgumentException("延后时间须在 1 分钟到 1 年之间");
        var due = now.AddMinutes(minutes); if (await Trading(due)) return due;
        return (await NextTradingDate(due)).AddHours(due.Hour).AddMinutes(due.Minute);
    }
    public async Task<DateTime> NextTradingDate(DateTime from)
    {
        for (int i = 1; i <= 366; i++)
        {
            var day = from.Date.AddDays(i);
            if (await Trading(day)) return day;
        }
        throw new InvalidDataException("未来一年内未找到交易日");
    }
}

static class Log
{
    public static string? Folder;
    public static void Write(Exception error)
    {
        if (Folder == null) return;
        try
        {
            var file = Path.Combine(Folder, "Trado.log");
            if (File.Exists(file) && new FileInfo(file).Length > 2000000)
            {
                for (int i = 2; i >= 1; i--)
                    if (File.Exists($"{file}.{i}")) File.Move($"{file}.{i}", $"{file}.{i + 1}", true);
                File.Move(file, file + ".1", true);
            }
            File.AppendAllText(file, $"{DateTime.Now:s} {error}\n");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
