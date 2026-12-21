using System;
using PracticeHud.Core;
using System.Collections.Generic;

namespace PracticeHud.Desktop.Views;

// Display only. Keep the original mouse groups, verdicts and CSV intact.
internal static class BurstReview
{
    // 历史快照按新到旧存放。分组仍按最近优先，组内从首枪开始读。
    internal readonly record struct Range(int Start, int End)
    {
        public int Count => End - Start;
        public int First => End - 1;
        public IEnumerable<int> Chronological()
        {
            for (int i = First; i >= Start; --i) yield return i;
        }
    }

    internal static IEnumerable<Range> Groups(IReadOnlyList<ShotRow> rows)
    {
        for (int i = 0; i < rows.Count;)
        {
            int start = i++;
            while (i < rows.Count && Join(rows[i], rows[i-1])) ++i;
            yield return new Range(start, i);
        }
    }

    [Flags]
    internal enum Results { None = 0, Good = 1, Bad = 2, Other = 4, Default = Good | Bad }

    internal static bool Matches(IReadOnlyList<ShotRow> rows, Range burst, string query, Results results)
    {
        var first = rows[burst.First];
        var category = first.Group == 0 ? Results.Other : first.Verdict switch
        {
            Verdict.Good => Results.Good,
            Verdict.Bad => Results.Bad,
            _ => Results.Other
        };
        if ((results & category) == 0) return false;
        if (query.Length == 0) return true;
        // Older ungrouped records can include several weapons.
        for (int i = burst.Start; i < burst.End; i++)
        {
            string weapon = rows[i].Weapon;
            if (WeaponNames.Display(weapon).Contains(query, StringComparison.OrdinalIgnoreCase) ||
                weapon.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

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
