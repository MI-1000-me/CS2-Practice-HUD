using System.Text;
using System.Text.Json;

namespace PracticeHud.GameEnvironment;

internal sealed record SavedMode(GameMode Mode, bool Bots, string Fingerprint);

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
        if (!File.Exists(state)) return null;
        try
        {
            var saved=JsonSerializer.Deserialize<SavedMode>(File.ReadAllBytes(state));
            return saved is {Mode:GameMode.Online or GameMode.Practice, Fingerprint.Length:64}
                ? saved : throw new InvalidDataException("模式记录损坏，请检查应用数据。");
        }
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

    internal void Commit(string pending,SavedMode value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(state)!);
        var temp=state+"."+Guid.NewGuid().ToString("N")+".tmp";
        WriteNew(temp,JsonSerializer.SerializeToUtf8Bytes(value));
        File.Move(temp,state,true);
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
