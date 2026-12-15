namespace PracticeHud.Shared;

[Flags]
public enum KeyLayout
{
    Standard = 0, SpaceBack = 1, WheelDown = 2, WheelUp = 4, AlsoSpaceJump = 8,
    Wheel = WheelDown | WheelUp
}

// Only the nine display keys and render values leave the desktop host.
public sealed record WidgetFrame(long Time, bool Active, int Keys, string Feedback,
    string Speed, string Rate, string Background, string Pressed, double Opacity,
    double Scale, bool ShowKeys, bool ShowSpeed, bool ShowRate, KeyLayout Layout = KeyLayout.Standard)
{
    public const string PipeLeaf = "CS2PracticeHud.Widget.v1";
    public const string Pipe = @"LOCAL\" + PipeLeaf;
    public const string PackageFamily = "CS2PracticeHUD.Widget_9k1a1ht476yn0";
    public static readonly string[] Labels = ["W","A","S","D","LMB","RMB","SPACE","SHIFT","CTRL"];
    public static readonly int[] VKeys = [0x57,0x41,0x53,0x44,1,2,0x20,0x10,0x11];
    public string Label(int i)
    {
        if (i == 2 && (Layout & KeyLayout.SpaceBack) != 0) return "空格";
        if (i != 6 || (Layout & KeyLayout.Wheel) == 0) return Labels[i];
        var direction = (Layout & KeyLayout.Wheel) switch {
            KeyLayout.WheelDown => "↓", KeyLayout.WheelUp => "↑", _ => "↕"
        };
        return ((Layout & KeyLayout.AlsoSpaceJump) != 0 ? "空格 / 滚轮" : "滚轮") + direction;
    }
    public static readonly WidgetFrame Hidden = new(0,false,0,"","","","#000000","#FFFFFF",0,1,false,false,false);
    public bool Fresh => Active && Environment.TickCount64 - Time is >= 0 and < 400;
    public string Fill(int i) => i == 4 && Feedback.Length != 0 ? Feedback :
        (Keys & (1 << i)) != 0 ? Pressed : Background;
}
