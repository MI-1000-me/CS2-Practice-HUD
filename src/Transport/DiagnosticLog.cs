using System.IO.Compression;
using System.Text.Json;
using System.Threading.Channels;
using PracticeHud.Core;

namespace PracticeHud.Transport;

// 只有后台任务持有写入流。保留控制消息，过载时只丢弃普通记录。
internal sealed class DiagnosticLog : IAsyncDisposable
{
    private readonly Channel<Action> work = Channel.CreateUnbounded<Action>(
        new UnboundedChannelOptions { SingleReader = true });
    private readonly Task pump;
    private readonly Queue<string> recent = new();
    private readonly string latest, detail;
    private StreamWriter? run, trace;
    private readonly int capacity;
    private int queued, dropped;
    private bool practiceStarted;
    private volatile bool failed;
    private int revision;
    public int Revision => Volatile.Read(ref revision);
    public bool Failed => failed || Volatile.Read(ref dropped) != 0;
    public string Folder { get; }
    public string[] Recent() { lock (recent) return recent.ToArray(); }

    public DiagnosticLog(string dataDir, int capacity = 8192)
    {
        this.capacity = capacity;
        Folder = Path.Combine(dataDir, "logs");
        latest = Path.Combine(Folder, "latest.log");
        detail = Path.Combine(Folder, "practice-debug.log");
        pump = Task.Run(WriteLoop);
        Info("System", $"Starting date={DateTimeOffset.Now:yyyy-MM-ddzzz} runtime={Environment.Version} version={typeof(DiagnosticLog).Assembly.GetName().Version}");
    }

    private void Remember(string line)
    {
        lock (recent)
        {
            if (recent.Count == 500) recent.Dequeue();
            recent.Enqueue(line);
            Interlocked.Increment(ref revision);
        }
    }

    public void Info(string source, string message, string level = "INFO") =>
        Queue($"{source}/{level}", message, false);

    public void Detail(string type, FormattableString fields) =>
        Queue(type, FormattableString.Invariant(fields), true);

    private void Queue(string type, string message, bool practice)
    {
        var line = $"[{DateTime.Now:HH:mm:ss.fff}] [{type}] {message.ReplaceLineEndings(" ")}";
        if (!practice) Remember(line);
        if (Interlocked.Increment(ref queued) <= capacity && work.Writer.TryWrite(() =>
        {
            Interlocked.Decrement(ref queued);
            (practice ? trace : run)?.WriteLine(line);
        })) return;
        Interlocked.Decrement(ref queued);
        if (Interlocked.Increment(ref dropped) == 1)
            Remember($"[{DateTime.Now:HH:mm:ss.fff}] [Log/WARN] Queue full, dropping events");
    }

    public void BeginPractice()
    {
        work.Writer.TryWrite(() =>
        {
            practiceStarted = true;
            var old = trace;
            trace = null;
            old?.Dispose();
            // 新文件替换旧文件，正在导出的只读句柄仍能读取上一局。
            var temp = detail + ".new";
            Directory.CreateDirectory(Folder);
            File.WriteAllText(temp, "");
            // Windows refuses overwrite-by-move while a ZIP snapshot holds the old file open.
            // Replace keeps that handle on the old data. The first practice has no file to replace.
            if (File.Exists(detail)) File.Replace(temp, detail, null);
            else File.Move(temp, detail);
            trace = Open(detail);
        });
    }

    private static StreamWriter Open(string path) =>
        new(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read | FileShare.Delete));

    private void Rotate()
    {
        run?.Dispose();
        run = null;
        Directory.CreateDirectory(Folder);
        if (File.Exists(latest)) File.Move(latest, latest + ".1", true);
        run = Open(latest);
    }

    private void Guard(Action operation)
    {
        try { operation(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            if (!failed) Remember($"[{DateTime.Now:HH:mm:ss.fff}] [Log/ERROR] Incomplete log: {e.GetType().Name}");
            failed = true;
        }
    }

    private async Task WriteLoop()
    {
        Guard(Rotate);
        while (await work.Reader.WaitToReadAsync())
        {
            await Task.Delay(100);
            for (int i = 0; i < 4096 && work.Reader.TryRead(out var action); i++) Guard(action);
            Guard(() =>
            {
                run?.Flush();
                if (run?.BaseStream.Length >= 5 * 1024 * 1024) Rotate();
            });
            Guard(() => trace?.Flush());
        }
        Guard(() => run?.Dispose());
        Guard(() => trace?.Dispose());
    }

    public async ValueTask DisposeAsync()
    {
        Info("System", $"Stopping dropped={Volatile.Read(ref dropped)}");
        work.Writer.TryComplete();
        await pump.ConfigureAwait(false);
    }

    // 在写入队列中固定长度。压缩在队列外进行，避免大文件拖慢采集。
    private sealed record Part(string Name, FileStream Stream, long Length);
    public async Task ExportAsync(string destination, ScoringRules rules)
    {
        int lost = 0;
        var ready = new TaskCompletionSource<List<Part>>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!work.Writer.TryWrite(() =>
        {
            var parts = new List<Part>();
            try
            {
                run?.Flush();
                trace?.Flush();
                foreach (var file in new[] { latest, detail })
                {
                    if (file == latest && run == null || file == detail && practiceStarted && trace == null) continue;
                    if (!File.Exists(file)) continue;
                    var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    parts.Add(new(Path.GetFileName(file), stream, stream.Length));
                }
                lost = Volatile.Read(ref dropped);
                ready.SetResult(parts);
            }
            catch (Exception e)
            {
                foreach (var part in parts) part.Stream.Dispose();
                ready.SetException(e);
            }
        })) throw new IOException("Log closed");
        var files = await ready.Task.ConfigureAwait(false);
        var temp = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var zip = ZipFile.Open(temp, ZipArchiveMode.Create))
            {
                var buffer = new byte[65536];
                foreach (var part in files)
                {
                    using var output = zip.CreateEntry(part.Name, CompressionLevel.Fastest).Open();
                    for (long left = part.Length; left > 0;)
                    {
                        int count = (int)Math.Min(buffer.Length, left);
                        part.Stream.ReadExactly(buffer, 0, count);
                        output.Write(buffer, 0, count);
                        left -= count;
                    }
                }
                using var config = zip.CreateEntry("config-snapshot.json").Open();
                JsonSerializer.Serialize(config, new {
                    rules.Automatic, rules.ReferencePercent, Policy = rules.Policy ?? new(),
                    Limits = rules.Overrides?.Where(x => WeaponNames.Keys.Contains(x.Key, StringComparer.OrdinalIgnoreCase)
                        && double.IsFinite(x.Value)).ToDictionary(),
                    Runtime = Environment.Version.ToString(), OS = Environment.OSVersion.VersionString,
                    Dropped = lost, Incomplete = failed || lost != 0
                });
            }
            File.Move(temp, destination, true);
        }
        finally
        {
            foreach (var part in files) part.Stream.Dispose();
            File.Delete(temp);
        }
    }
}
