namespace PracticeHud.Core;

public static class WeaponNames
{
    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["tec9"]="Tec-9", ["deagle"]="沙漠之鹰", ["mp9"]="MP9", ["ak47"]="AK-47",
        ["m4a1"]="M4A4", ["m4a1_silencer"]="M4A1-S", ["awp"]="AWP", ["glock"]="格洛克 18",
        ["usp_silencer"]="USP 消音版", ["hkp2000"]="P2000", ["elite"]="双持贝瑞塔",
        ["p250"]="P250", ["fiveseven"]="FN57", ["cz75a"]="CZ75 自动手枪", ["revolver"]="R8 左轮手枪",
        ["mac10"]="MAC-10", ["mp7"]="MP7", ["mp5sd"]="MP5-SD", ["ump45"]="UMP-45",
        ["p90"]="P90", ["bizon"]="PP-野牛", ["galilar"]="加利尔 AR", ["famas"]="法玛斯",
        ["aug"]="AUG", ["sg556"]="SG 553", ["ssg08"]="SSG 08", ["scar20"]="SCAR-20",
        ["g3sg1"]="G3SG1", ["nova"]="新星", ["xm1014"]="XM1014", ["mag7"]="MAG-7",
        ["sawedoff"]="截短霰弹枪", ["m249"]="M249", ["negev"]="内格夫"
    };

    public static IEnumerable<string> Keys => Names.Keys;

    public static string Display(string weapon)
    {
        if (string.IsNullOrWhiteSpace(weapon)) return "未知武器";
        var key = weapon.StartsWith("weapon_", StringComparison.OrdinalIgnoreCase) ? weapon[7..] : weapon;
        return Names.GetValueOrDefault(key, key);
    }
}
