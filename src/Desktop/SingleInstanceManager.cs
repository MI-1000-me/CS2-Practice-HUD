using System;
using System.Security.Principal;
using System.Threading;

namespace PracticeHud.Desktop;

// Acquire and release on the WPF thread: mutex ownership belongs to a thread.
internal sealed class SingleInstanceManager : IDisposable
{
    private readonly Mutex owner;
    private readonly EventWaitHandle accepting;
    private readonly EventWaitHandle show;
    private RegisteredWaitHandle? listener;
    private bool owns;

    internal SingleInstanceManager(string name)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var prefix = $@"Global\{name}.{identity.User!.Value}";
        owner = new Mutex(false, prefix + ".Owner");
        accepting = new EventWaitHandle(false, EventResetMode.ManualReset, prefix + ".Ready");
        show = new EventWaitHandle(false, EventResetMode.AutoReset, prefix + ".Show");
    }

    internal bool TryStart(bool background)
    {
        // A secondary instance must never read the journal, even during a slow shutdown.
        long deadline = Environment.TickCount64 + 10000;
        do
        {
            try { owns = owner.WaitOne(0); }
            catch (AbandonedMutexException) { owns = true; }
            if (owns)
            {
                accepting.Reset();
                show.Reset();
                return true;
            }
            if (accepting.WaitOne(25))
            {
                if (!background) show.Set();
                return false;
            }
        } while (Environment.TickCount64 < deadline);
        throw new TimeoutException("等待已有宿主启动或退出超时，请稍后重试。");
    }

    internal void Listen(Action open)
    {
        listener = ThreadPool.RegisterWaitForSingleObject(show, (_, _) => open(),
            null, Timeout.Infinite, false);
        accepting.Set();
    }

    internal void BeginExit()
    {
        if (!owns) return;
        accepting.Reset();
        listener?.Unregister(null);
        listener = null;
    }

    public void Dispose()
    {
        BeginExit();
        if (owns)
        {
            owner.ReleaseMutex();
            owns = false;
        }
        show.Dispose();
        accepting.Dispose();
        owner.Dispose();
    }
}
