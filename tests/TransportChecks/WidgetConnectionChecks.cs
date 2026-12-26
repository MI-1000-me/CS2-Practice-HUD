using System.IO.Pipes;
using PracticeHud.Core;
using PracticeHud.Transport;
using PracticeHud.Widget;

internal static class WidgetConnectionChecks
{
    public static async Task Run(Action<bool, string> check, HudFrame sample)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var token = stop.Token;
        int launches = 0;
        async Task WaitFor(Func<bool> condition)
        {
            while (!condition()) await Task.Delay(10, token);
        }
        async Task Connection(bool alreadyRunning)
        {
            string name = "HudWidgetClient." + Guid.NewGuid().ToString("N");
            NamedPipeServerStream Listen() => new(name, PipeDirection.Out, 1,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
            NamedPipeServerStream? server = alreadyRunning ? Listen() : null;
            var client = new WidgetConnection(name,
                () => { Interlocked.Increment(ref launches); return Task.CompletedTask; }, (_, _) => { });
            var worker = client.Run(lifetime.Token);
            try
            {
                if (!alreadyRunning)
                {
                    await WaitFor(() => Volatile.Read(ref launches) > 0);
                    server = Listen();
                }
                await server!.WaitForConnectionAsync(token);
                check(!client.Connected, "a pipe handle is not a decoded frame");
                await WidgetWire.Write(server, null, token);
                await WaitFor(() => client.Connected);
                check(client.Latest == null && launches == (alreadyRunning ? 0 : 1),
                    alreadyRunning ? "reuse running desktop without launching" : "activate missing desktop once and accept hidden heartbeat");
                await WidgetWire.Write(server, sample with { SampleMs = Environment.TickCount64 }, token);
                await WaitFor(() => client.Latest != null);
                check(sample.SameContent(client.Latest), "widget client decodes desktop content");
                if (alreadyRunning)
                {
                    // A partial length-prefixed frame must not keep the widget connected.
                    await server.WriteAsync(new byte[] { 4, 0, 0, 0, (byte)'n' }, token);
                    await WaitFor(() => !client.Connected && client.Latest == null);
                    check(client.Hint.Contains("未响应"), "heartbeat timeout hides and disconnects");
                    server.Dispose();
                    server = Listen();
                    await server.WaitForConnectionAsync(token);
                    await WidgetWire.Write(server, null, token);
                    await WaitFor(() => client.Connected);
                    check(launches == 0, "reconnect after stalled frame without launching a host");
                }
                server.Dispose();
                await WaitFor(() => !client.Connected && client.Latest == null);
                await Task.Delay(1500, token);
                check(launches == (alreadyRunning ? 0 : 1), "tray exit does not relaunch desktop");
            }
            finally
            {
                lifetime.Cancel();
                server?.Dispose();
                await worker.WaitAsync(TimeSpan.FromSeconds(2));
            }
        }
        await Connection(true);
        await Connection(false);
    }
}
