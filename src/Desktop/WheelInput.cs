using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using Microsoft.Win32;
using PracticeHud.Core;
using PracticeHud.Transport;

namespace PracticeHud.Desktop;

internal sealed class WheelInput : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Device { public ushort Page, Usage; public uint Flags; public IntPtr Target; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Header { public uint Type, Size; public IntPtr Device, Param; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MousePacket
    {
        public Header Header;
        public uint FlagsAndPadding;
        public ushort ButtonFlags;
        public short ButtonData;
        public uint Buttons;
        public int X, Y;
        public uint Extra;
    }
    [DllImport("user32.dll",SetLastError=true)]
    private static extern bool RegisterRawInputDevices(ref Device device, uint count, uint size);
    [DllImport("user32.dll")]
    private static extern uint GetRawInputData(IntPtr input, uint command, out MousePacket data, ref uint size, uint header);
    private static readonly uint HeaderSize = (uint)Marshal.SizeOf<Header>();
    private static readonly uint PacketSize = (uint)Marshal.SizeOf<MousePacket>();
    private readonly HwndSource _window = new(new HwndSourceParameters("Practice HUD wheel") {
        ParentWindow = new IntPtr(-3), WindowStyle = 0, Width = 0, Height = 0
    });
    private readonly WheelPulse _pulse = new();
    private KeyLayout _layout;
    private bool _registered;
    private long _retry;
    public bool Failed => !_registered;
    [DllImport("user32.dll")] private static extern int GetMessageTime();
    private readonly ShootingGroups groups;
    private readonly DiagnosticLog? log;
    public WheelInput(Func<bool> allowed, ShootingGroups groups, DiagnosticLog? log = null)
    {
        this.groups = groups;
        this.log = log;
        _allowed = allowed; _window.AddHook(Read);
    }
    private readonly Func<bool> _allowed;
    public bool Update(KeyLayout layout, bool enable = true)
    {
        var next = layout & KeyLayout.Wheel;
        if (_layout != next) { _layout = next; _pulse.Clear(); _retry = 0; }
        var now = Environment.TickCount64;
        if (!enable) _pulse.Clear();
        if (_registered != enable && now >= _retry) {
            // RIDEV_INPUTSINK while practicing. Never suppress legacy mouse messages.
            var device = new Device { Page=1, Usage=2, Flags=enable ? 0x100u : 1u,
                Target=enable ? _window.Handle : IntPtr.Zero };
            if (RegisterRawInputDevices(ref device,1,(uint)Marshal.SizeOf<Device>())) _registered = enable;
            else _retry = now + 2000;
        }
        return enable && _pulse.Active(now);
    }
    private IntPtr Read(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != 0xFF || !_registered) return IntPtr.Zero;
        if (!_allowed()) { groups.Break(); return IntPtr.Zero; }
        uint size = PacketSize;
        if (GetRawInputData(lParam,0x10000003,out var packet,ref size,HeaderSize) == PacketSize &&
            packet.Header.Type == 0)
        {
            var now = Environment.TickCount64;
            long at = now - unchecked((int)now - GetMessageTime());
            if (log != null && packet.ButtonFlags != 0)
            {
                if ((packet.ButtonFlags & 1) != 0) log.Detail("INPUT", $"ms={at} key=LMB state=DOWN");
                if ((packet.ButtonFlags & 2) != 0) log.Detail("INPUT", $"ms={at} key=LMB state=UP");
                if ((packet.ButtonFlags & 4) != 0) log.Detail("INPUT", $"ms={at} key=RMB state=DOWN");
                if ((packet.ButtonFlags & 8) != 0) log.Detail("INPUT", $"ms={at} key=RMB state=UP");
                if ((packet.ButtonFlags & 0x400) != 0) log.Detail("INPUT", $"ms={at} key=WHEEL delta={packet.ButtonData}");
            }
            if ((packet.ButtonFlags & 1) != 0) groups.Mouse(true,at);
            if ((packet.ButtonFlags & 2) != 0) groups.Mouse(false,at);
            if ((packet.ButtonFlags & 0x400) != 0) _pulse.Push(_layout,packet.ButtonData,now);
        }
        return IntPtr.Zero;
    }
    public void Dispose() { Update(0,false); _window.RemoveHook(Read); _window.Dispose(); }

    public static KeyLayout LoadLayout()
    {
        try {
            using var steam = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            using var session = steam?.OpenSubKey("ActiveProcess");
            if (steam?.GetValue("SteamPath") is string path && session?.GetValue("ActiveUser") is int id && id != 0) {
                var file = Path.Combine(path,"userdata",unchecked((uint)id).ToString(),"730","local","cfg","cs2_user_keys_0_slot0.vcfg");
                return JumpBindings.Parse(File.ReadLines(file));
            }
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException) {}
        return KeyLayout.Standard;
    }
}
