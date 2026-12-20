using PracticeHud.Core;

namespace PracticeHud.Desktop.Views;

// Display only. Keep the original mouse groups, verdicts and CSV intact.
internal static class BurstReview
{
    internal static bool Join(ShotRow older, ShotRow newer)
    {
        if (older.Group == 0 || newer.Group == 0) return older.Group == newer.Group;
        if (older.Weapon != newer.Weapon) return false;
        if (older.Group == newer.Group) return true;
        if (newer.Verdict != Verdict.Excluded || newer.Number != older.Number + 1 ||
            newer.ElapsedMs - older.ElapsedMs is not long delay || delay <= 0) return false;
        if (newer.Reason == "连续射击") return true;
        // Airborne classification takes precedence over burst classification.
        // Require both weapon cadence and rising recoil before joining across mouse edges.
        return newer.Reason == "非地面或刚落地" &&
            newer.Telemetry?.CycleSeconds is float cycle && cycle > 0 &&
            delay <= cycle * 1500 &&
            newer.Telemetry.RecoilIndex > older.Telemetry?.RecoilIndex;
    }
}
