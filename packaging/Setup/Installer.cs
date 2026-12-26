using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace PracticeHud.Setup;

internal sealed record Component(string Version, Dictionary<string,string> Files);
internal sealed record Catalog(Component Desktop, Component Training, string Api, int GameWire, int WidgetWire)
{
    internal static Catalog Read(Assembly assembly)
    {
        using var stream = assembly.GetManifestResourceStream("release.json")
            ?? throw new InvalidDataException("请使用打包脚本生成的完整安装包。");
        return JsonSerializer.Deserialize<Catalog>(stream) ?? throw new InvalidDataException("组件清单损坏。");
    }
}

// The target and allowed names come from the application, never from a saved receipt.
internal sealed class Installer(string source, string target, string data, Component package, Action check)
{
    private readonly string receipt = Path.Combine(data, "installed.json");
    internal static string Hash(byte[] value) => Convert.ToHexString(SHA256.HashData(value));

    internal static void CheckPath(string path)
    {
        var full = Path.GetFullPath(path);
        if (!Path.IsPathFullyQualified(path) || full.StartsWith(@"\\"))
            throw new IOException("需要本机绝对路径。");
        for (string? p=full; p!=null; p=Path.GetDirectoryName(p))
        {
            try
            {
                if ((File.GetAttributes(p) & FileAttributes.ReparsePoint)!=0)
                    throw new IOException("不支持符号链接或目录联接。");
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { }
        }
    }

    private static byte[]? Read(string path)
    {
        CheckPath(path);
        try { return File.ReadAllBytes(path); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    private Component? Installed()
    {
        if (Read(receipt) is not { } bytes) return null;
        var old = JsonSerializer.Deserialize<Component>(bytes);
        if (old?.Files==null || !old.Files.Keys.ToHashSet().SetEquals(package.Files.Keys))
            throw new InvalidDataException("安装记录与当前组件不兼容，请先检查原有安装。");
        return old;
    }

    internal string Status()
    {
        var installed = Installed();
        if (installed==null) return package.Files.Keys.Any(n=>File.Exists(Path.Combine(target,n)))
            ? "已有手动安装" : "未安装";
        if (installed.Files.Any(p=>Read(Path.Combine(target,p.Key)) is not { } b || Hash(b)!=p.Value))
            return "需要修复";
        return "已安装 " + installed.Version;
    }

    internal static void VerifySource(string source,Component package)
    {
        foreach (var (name, hash) in package.Files)
        {
            if (Path.GetFileName(name)!=name || !name.StartsWith("PracticeHud.",StringComparison.Ordinal) ||
                Read(Path.Combine(source,name)) is not { } bytes || Hash(bytes)!=hash)
                throw new InvalidDataException("组件缺失或内容不匹配，请重新解压完整安装包。");
        }
    }

    private sealed record Change(string Path, byte[]? Before, byte[]? After);
    private static bool Same(byte[]? a, byte[]? b) => a==null ? b==null : b!=null && a.AsSpan().SequenceEqual(b);

    private static void Replace(Change change)
    {
        var (path,before,after)=change;
        if (!Same(Read(path),before)) throw new IOException("文件已有外部改动，已停止操作。");
        if (after==null) { File.Delete(path); return; }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using (var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                stream.Write(after);
                stream.Flush(true);
            }
            if (!Same(Read(path),before)) throw new IOException("文件已有外部改动，已停止操作。");
            File.Move(temp,path,before!=null);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    // Both the staged package and the game plugin are small. Keep original bytes for rollback.
    internal string? Apply(bool remove)
    {
        CheckPath(data);
        CheckPath(target);
        check();
        Directory.CreateDirectory(data);
        string lockFile=Path.Combine(data,"install.lock");
        CheckPath(lockFile);
        using var lease=File.Open(lockFile,FileMode.OpenOrCreate,FileAccess.Write,FileShare.None);
        var old=Installed();
        if (remove && old==null) throw new IOException("没有安装记录，保留手动安装的文件。");
        if (!remove) VerifySource(source,package);
        var changes=new List<Change>();
        foreach (var (name,hash) in package.Files)
        {
            var path=Path.Combine(target,name);
            var before=Read(path);
            if (remove && before!=null && Hash(before)!=old!.Files[name])
                throw new IOException("检测到外部修改，未卸载。请先备份并核对文件。");
            byte[]? after=remove ? null : Read(Path.Combine(source,name));
            if (!remove && (after==null || Hash(after)!=hash)) throw new InvalidDataException("安装包已变化。");
            if (!Same(before,after)) changes.Add(new(path,before,after));
        }
        changes.Add(new(receipt,Read(receipt),remove ? null : JsonSerializer.SerializeToUtf8Bytes(package)));
        string? backup=null;
        foreach (var item in changes.Where(x=>x.Before!=null))
        {
            backup ??= Directory.CreateDirectory(Path.Combine(data,DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N"))).FullName;
            File.WriteAllBytes(Path.Combine(backup,Path.GetFileName(item.Path)),item.Before!);
        }
        var applied=new Stack<Change>();
        try
        {
            foreach (var change in changes)
            {
                check();
                Replace(change);
                applied.Push(change);
            }
            check();
            foreach (var (name,hash) in package.Files)
            {
                var bytes=Read(Path.Combine(target,name));
                if (remove ? bytes!=null : bytes==null || Hash(bytes)!=hash)
                    throw new IOException("操作后的文件校验失败。");
            }
        }
        catch(Exception error)
        {
            var failed=new List<string>();
            foreach (var edit in applied)
            {
                try { Replace(new(edit.Path,edit.After,edit.Before)); }
                catch { failed.Add(Path.GetFileName(edit.Path)); }
            }
            if (failed.Count!=0)
                throw new IOException($"回滚未完成，需核对 {string.Join("、",failed)}。备份目录 {backup ?? data}",error);
            throw;
        }
        return backup;
    }
}
