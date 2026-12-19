using System.Globalization;
using System.Text;

namespace PracticeHud.Core;

public static class PracticeCsv
{
    private static string Cell(string text)
    {
        // Treat external weapon and map names as text in spreadsheets.
        if (text.TrimStart() is { Length: > 0 } s && "=+-@".Contains(s[0])) text = "'" + text;
        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }

    public static string Format(IEnumerable<PracticeRun> runs)
    {
        var csv = new StringBuilder();
        csv.AppendLine("练习ID,开始时间,地图,合格,不合格,不确定,排除,急停率,枪次,武器,水平速度(u/s),分界(u/s),判定,原因");
        foreach (var run in runs)
        {
            var rate = run.Rate?.ToString("F2", CultureInfo.InvariantCulture);
            string summary = $"{run.Id},{run.Started:O},{Cell(run.Map)},{run.Good},{run.Bad},{run.Uncertain},{run.Excluded},{(rate == null ? "" : rate+"%")}";
            foreach (var s in run.Shots.Reverse())
            {
                var verdict = s.Verdict switch { Verdict.Good=>"合格", Verdict.Bad=>"不合格",
                    Verdict.Uncertain=>"不确定", _=>"排除" };
                csv.AppendLine(FormattableString.Invariant($"{summary},{s.Number},{Cell(WeaponNames.Display(s.Weapon))},{s.Speed:R},{s.Limit:R},{verdict},{Cell(s.Reason)}"));
            }
        }
        return csv.ToString();
    }
}
