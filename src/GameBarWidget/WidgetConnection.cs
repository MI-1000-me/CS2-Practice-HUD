#nullable enable
using System.IO.Pipes;
using System.Text.Json;
using PracticeHud.Core;
using PracticeHud.Transport;

namespace PracticeHud.Widget;

// One reader per activation. Only an initial absence of a host can request a launch.
internal sealed class WidgetConnection(string name, Func<Task> launch, Action<string, Exception?> trace)
{
    private volatile HudFrame? latest;
    private volatile bool connected;
    private volatile string hint = "正在连接桌面宿主…";
    public HudFrame? Latest => latest;
    public bool Connected => connected;
    public string Hint => hint;

    public async Task Run(CancellationToken stop)
    {
        bool initial = true;
        long launched = 0;
        string? lastError = null;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeClientStream(".", name, PipeDirection.In, PipeOptions.Asynchronous);
                await pipe.ConnectAsync(initial ? 300 : 800, stop);
                initial = false;
                // The desktop sends a heartbeat even while hidden. A connected handle alone
                // cannot tell us if the desktop is responsive or speaking the same protocol.
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop);
                while (!stop.IsCancellationRequested)
                {
                    deadline.CancelAfter(2500);
                    var frame = await WidgetWire.Read(pipe, deadline.Token);
                    deadline.Token.ThrowIfCancellationRequested();
                    latest = frame;
                    if (connected) continue;
                    launched = 0;
                    lastError = null;
                    hint = "宿主已断开。关闭此小组件后重新打开即可启动。";
                    connected = true;
                    trace("desktop connected " + WidgetWire.Leaf + (frame == null ? " hidden" : " visible"), null);
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (OperationCanceledException)
            {
                hint = "桌面宿主未响应，正在重连…";
                trace("desktop heartbeat timeout", null);
            }
            catch (TimeoutException) when (initial && !stop.IsCancellationRequested)
            {
                initial = false;
                hint = "正在启动桌面宿主…";
                try
                {
                    trace("starting packaged desktop", null);
                    if (stop.IsCancellationRequested) return;
                    await launch();
                    launched = Environment.TickCount64;
                }
                catch (Exception ex)
                {
                    trace("desktop launch failed", ex);
                    hint = "自动启动失败。请从桌面手动启动控制面板。";
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
                or TimeoutException or JsonException or PlatformNotSupportedException)
            {
                if (initial || launched != 0 && Environment.TickCount64 - launched > 8000)
                    hint = "未能连接。请检查桌面宿主或重新打开小组件。";
                initial = false;
                if (lastError != ex.Message) trace("desktop unavailable", ex);
                lastError = ex.Message;
            }
            finally
            {
                connected = false;
                latest = null;
            }
            try { await Task.Delay(450, stop); }
            catch (OperationCanceledException) { return; }
        }
    }
}
