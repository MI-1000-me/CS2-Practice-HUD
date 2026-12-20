using System.IO.Pipes;
using System.Threading.Channels;
using PracticeHud.Transport;

namespace PracticeHud.ServerPlugin;

// One queue per connection. Never wait for the desktop on the game thread.
internal sealed class Publisher
{
    internal sealed class Connection
    {
        internal readonly Channel<Packet> Queue = Channel.CreateBounded<Packet>(256);
        public void Send(Packet packet)
        {
            if (!Queue.Writer.TryWrite(packet)) Queue.Writer.TryComplete(new IOException("Queue full"));
        }
    }

    public volatile Connection? Current;
    public volatile string? LastError;

    public async Task Run(CancellationToken stop, string pipeName = Wire.Name, string peer = "PracticeHud.Desktop")
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.ConnectAsync(750, stop);
                if (!Wire.CheckPeer(pipe, peer)) throw new IOException("Unexpected host");
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(stop);
                var connection = new Connection();
                LastError = null;
                Current = connection;
                var send = Drain(connection, pipe, linked.Token);
                // The reverse direction is reserved. EOF detects host exit even in menus.
                var watch = pipe.ReadAsync(new byte[1].AsMemory(), linked.Token).AsTask();
                await Task.WhenAny(send, watch);
                Current = null;
                linked.Cancel();
                await Task.WhenAll(send, watch);
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or OperationCanceledException
                or UnauthorizedAccessException or InvalidDataException or ArgumentException) { LastError = ex.Message; }
            finally { Current = null; }
            if (!stop.IsCancellationRequested) await Task.Delay(500, stop);
        }
    }

    internal static async Task Drain(Connection c, Stream pipe, CancellationToken token)
    {
        long sequence = 0;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        await foreach (var p in c.Queue.Reader.ReadAllAsync(token))
        {
            long age = Environment.TickCount64 - p.Milliseconds;
            if (age < 0 || age > Wire.MaxAgeMs) throw new IOException("Stale data");
            // Completing the queue cannot wake a pending pipe write. Bound it by the same
            // freshness budget as the receiver. A partially written frame ends this connection.
            deadline.CancelAfter(Wire.MaxAgeMs + 1 - (int)age);
            try { await Wire.Write(pipe, ++sequence, p, deadline.Token); }
            catch (OperationCanceledException ex) when (!token.IsCancellationRequested)
            { throw new IOException("Pipe write timed out", ex); }
            deadline.CancelAfter(Timeout.Infinite);
        }
    }
}
