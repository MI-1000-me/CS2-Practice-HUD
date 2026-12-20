namespace PracticeHud.Core;

public static class ReviewLabels
{
    public static string Result(Verdict value) => value switch {
        Verdict.Good=>"合格", Verdict.Bad=>"不合格", Verdict.Uncertain=>"不确定", _=>"排除" };
    public static string Source(RatingSource value) => value switch {
        RatingSource.Reference=>"自动参考", RatingSource.Manual=>"手动分界",
        RatingSource.Verified=>"已验证", RatingSource.Legacy=>"旧版", _=>"未知" };
    public static string Status(RunEnd value) => value switch {
        RunEnd.Active=>"练习中", RunEnd.MapEnd=>"已结束", RunEnd.Exit=>"退出",
        RunEnd.Interrupted=>"中断", _=>"旧版" };
    public static string Input(ShotRow row) => row.Group == 0 ? "未记录" : row.Inferred ? "推断" : "鼠标";
}
