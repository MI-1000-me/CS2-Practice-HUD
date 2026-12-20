using System.Globalization;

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
        using var csv = new StringWriter(CultureInfo.InvariantCulture);
        Write(csv,runs);
        return csv.ToString();
    }

    public static void Write(TextWriter csv, IEnumerable<PracticeRun> runs)
    {
        csv.WriteLine("练习ID,开始时间,地图,合格,不合格,不确定,排除,急停率,枪次,武器,水平速度(u/s),分界(u/s),判定,原因,组号,相对时间(ms),分组依据,判定来源,状态,场次时长(ms),明细完整,验证合格,验证不合格,验证急停率(%),移动状态,峰值速度,加速度,转角(度),模式,最大速度,移动不准确度,站立不准确度,蹲姿不准确度,射击间隔(s),惩罚,站立恢复,蹲姿恢复,后坐力指数");
        foreach (var run in runs)
        {
            var rate = run.Rate?.ToString("F2", CultureInfo.InvariantCulture);
            string summary = $"{run.Id},{run.Started:O},{Cell(run.Map)},{run.Good},{run.Bad},{run.Uncertain},{run.Excluded},{(rate == null ? "" : rate+"%")}";
            foreach (var s in run.Shots.Reverse())
            {
                var t = s.Telemetry;
                var m = s.Movement;
                int? group = s.Group > 0 ? s.Group : null;
                csv.Write(FormattableString.Invariant($"{summary},{s.Number},{Cell(WeaponNames.Display(s.Weapon))},{s.Speed:R},{s.Limit:R},{ReviewLabels.Result(s.Verdict)},{Cell(s.Reason)}"));
                csv.Write(FormattableString.Invariant($",{group},{s.ElapsedMs},{ReviewLabels.Input(s)},{ReviewLabels.Source(s.Source)},{ReviewLabels.Status(run.Status)},{run.DurationMs},{(run.Total == run.Shots.Count ? "是":"否")},{run.VerifiedGood},{run.VerifiedBad},{run.VerifiedRate:F2}"));
                csv.WriteLine(FormattableString.Invariant($",{m?.Kind},{m?.PeakSpeed},{m?.Acceleration},{m?.DirectionChangeDegrees},{t?.Mode},{t?.MaxSpeed},{t?.Move},{t?.Stand},{t?.Crouch},{t?.CycleSeconds},{t?.Penalty},{t?.RecoveryStand},{t?.RecoveryCrouch},{t?.RecoilIndex}"));
            }
        }
    }
}
