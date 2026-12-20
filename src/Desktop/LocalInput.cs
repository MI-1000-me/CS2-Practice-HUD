using System;
using System.Runtime.InteropServices;
using PracticeHud.Core;
using PracticeHud.Transport;

namespace PracticeHud.Desktop;

// Dispatcher-owned. Do not register the wheel or query keys outside active local play.
internal sealed class LocalInput(Receiver receiver) : IDisposable
{
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint id);

    private static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;
    private WheelInput? wheel;
    private bool active;

    private static int ForegroundPid()
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out var pid);
        return (int)pid;
    }

    public bool Allowed()
    {
        if (!receiver.State.Fresh(Environment.TickCount64)) return false;
        var pid = ForegroundPid();
        return pid > 0 && pid == receiver.PeerPid;
    }

    public KeyState Read(KeyLayout layout, bool showKeys)
    {
        if (!Allowed()) { Suspend(); return default; }
        active = true;
        wheel ??= new WheelInput(Allowed, receiver.Journal.Groups);
        bool pulse = wheel?.Update(layout) ?? false;
        return showKeys ? new(layout, JumpBindings.Mask(layout, Down, pulse)) : default;
    }

    public void Suspend()
    {
        wheel?.Update(KeyLayout.Standard,false);
        if (active) receiver.Journal.Groups.Break();
        active = false;
    }

    public void Dispose() => wheel?.Dispose();
}
