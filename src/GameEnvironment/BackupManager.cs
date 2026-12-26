using System.Text;
using System.Text.Json;

namespace PracticeHud.GameEnvironment;

public sealed record OnlineBaseline(string BuildId, string GameInfo, string ModesHash);
internal sealed record SavedMode(GameMode Mode, bool Bots, string Fingerprint,
    OnlineBaseline? Online=null, string? BeforePractice=null);

internal sealed class BackupManager
{
    private readonly string state;
    private readonly string backups;
    internal BackupManager(string data,string root)
    {
        var id=EnvironmentDetector.Hash(Encoding.UTF8.GetBytes(Path.TrimEndingDirectorySeparator(root).ToUpperInvariant()));
        state=Path.Combine(data,id,"state.json");
        backups=Path.Combine(data,"backups",id);
    }

    internal SavedMode? Read()
    {
        try
        {
            var saved=JsonSerializer.Deserialize<SavedMode>(File.ReadAllBytes(state));
            if (saved?.Online is { } b && (string.IsNullOrWhiteSpace(b.BuildId) ||
                b.GameInfo?.Length!=64 || b.ModesHash?.Length!=64))
                throw new InvalidDataException("联机基准记录损坏。");
            return saved is {Mode:GameMode.Online or GameMode.Practice, Fingerprint.Length:64}
                ? saved : throw new InvalidDataException("模式记录损坏，请检查应用数据。");
        }
        catch(FileNotFoundException) { return null; }
        catch(DirectoryNotFoundException) { return null; }
        catch(JsonException) { throw new InvalidDataException("模式记录损坏，请检查应用数据。"); }
    }

    internal string Prepare(byte[] original)
    {
        Directory.CreateDirectory(backups);
        var path=Path.Combine(backups,$"{DateTime.UtcNow:yyyyMMddHHmmssfffffff}-{Guid.NewGuid():N}.pending");
        WriteNew(path,original);
        return path;
    }

    internal static void WriteNew(string path,byte[] bytes)
    {
        using var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        file.Write(bytes);
        file.Flush(true);
    }

    internal void Save(SavedMode value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(state)!);
        var temp=state+"."+Guid.NewGuid().ToString("N")+".tmp";
        WriteNew(temp,JsonSerializer.SerializeToUtf8Bytes(value));
        try { File.Move(temp,state,true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    internal void Commit(string pending,SavedMode value)
    {
        Save(value);
        // The switch is committed. Retention failures must never trigger a game rollback.
        try
        {
            File.Move(pending,Path.ChangeExtension(pending,"bak"));
            foreach(var old in Directory.EnumerateFiles(backups,"*.bak").OrderDescending().Skip(10))
                File.Delete(old);
        }
        catch(Exception e) when(EnvironmentDetector.Expected(e)) { /* Keep excess backups for the next switch. */ }
    }
}
