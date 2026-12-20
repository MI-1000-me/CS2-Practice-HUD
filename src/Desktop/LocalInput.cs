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
    private int lastMask;
    private bool failed;
    private static readonly string[] Keys = ["W","A","S","D","LMB","RMB","SPACE","SHIFT","CTRL"];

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
        if (!active) receiver.Log?.Info("HUD", $"Input enabled layout={layout}");
        active = true;
        wheel ??= new WheelInput(Allowed, receiver.Journal.Groups, receiver.Log);
        bool pulse = wheel.Update(layout);
        if (failed != wheel.Failed)
        {
            failed = wheel.Failed;
            receiver.Log?.Info("Input", failed ? "Mouse registration failed" : "Mouse registration restored", failed ? "WARN" : "INFO");
        }
        // 仅复用练习键位白名单。鼠标按键由原始输入回调记录。
        if (receiver.Log is { } log && Allowed())
        {
            int mask = JumpBindings.Mask(KeyLayout.Standard, Down, false);
            long now = Environment.TickCount64;
            for (int i = 0; i < Keys.Length; i++)
            {
                if (i is 4 or 5 || ((mask ^ lastMask) & (1 << i)) == 0) continue;
                log.Detail("INPUT", $"ms={now} key={Keys[i]} state={((mask & (1 << i)) == 0 ? "UP" : "DOWN")} source=poll");
            }
            lastMask = mask;
        }
        return showKeys ? new(layout, JumpBindings.Mask(layout, Down, pulse)) : default;
    }

    public void Suspend()
    {
        wheel?.Update(KeyLayout.Standard,false);
        if (active)
        {
            receiver.Journal.Groups.Break();
            receiver.Log?.Info("HUD", "Input suspended");
            lastMask = 0;
        }
        active = false;
    }

    public void Dispose() => wheel?.Dispose();
}
