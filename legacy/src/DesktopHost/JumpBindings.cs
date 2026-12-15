using System.Text.RegularExpressions;
using PracticeHud.Shared;

namespace PracticeHud.DesktopHost;

internal static class JumpBindings
{
    // Read only direct binds from the active Steam user's VCFG. Never execute cfg commands.
    public static KeyLayout Parse(IEnumerable<string> lines)
    {
        bool bindings = false, down = false, up = false;
        string space = "+jump", s = "+back";
        foreach (var line in lines)
        {
            if (!bindings) {
                bindings = line.Trim().Equals("\"bindings\"", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (line.TrimStart().StartsWith('}')) break;
            var pair = Regex.Match(line, "^\\s*\"(SPACE|S|MWHEELDOWN|MWHEELUP)\"\\s+\"([^\"]*)\"",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!pair.Success) continue;
            var action = pair.Groups[2].Value.Trim().ToLowerInvariant();
            switch (pair.Groups[1].Value.ToUpperInvariant()) {
                case "SPACE": space = action; break;
                case "S": s = action; break;
                case "MWHEELDOWN": down = action == "+jump"; break;
                case "MWHEELUP": up = action == "+jump"; break;
            }
        }
        if (!down && !up) return KeyLayout.Standard;
        KeyLayout layout = KeyLayout.Standard;
        if (space == "+back" && s != "+back") layout |= KeyLayout.SpaceBack;
        if (space == "+jump") layout |= KeyLayout.AlsoSpaceJump;
        if (down) layout |= KeyLayout.WheelDown;
        if (up) layout |= KeyLayout.WheelUp;
        return layout;
    }

    public static int Mask(KeyLayout layout, Func<int,bool> down, bool wheel)
    {
        int mask = 0;
        for (int i=0;i<WidgetFrame.VKeys.Length;i++) {
            int vk = WidgetFrame.VKeys[i];
            if (i == 2 && (layout & KeyLayout.SpaceBack) != 0) vk = 0x20;
            if (i == 6 && (layout & KeyLayout.Wheel) != 0) {
                if (wheel || ((layout & KeyLayout.AlsoSpaceJump) != 0 && down(0x20))) mask |= 1 << i;
            } else if (down(vk)) mask |= 1 << i;
        }
        return mask;
    }
}

internal sealed class WheelPulse
{
    private long _until;
    public void Push(KeyLayout layout, short delta, long now)
    {
        if (delta == 0) return;
        if ((layout & (delta < 0 ? KeyLayout.WheelDown : KeyLayout.WheelUp)) != 0)
            _until = now + 140;
    }
    public void Clear() => _until = 0;
    public bool Active(long now) => now < _until;
}
