using System.Text;
using System.Text.RegularExpressions;

namespace PracticeHud.GameEnvironment;

// Only the simple KeyValues grammar used by the supported Steam and CS2 files.
// Keep source offsets so edits never reserialize unrelated settings.
internal sealed record Entry(string Key, string Value, int Start, int End, List<Entry>? Children)
{
    public List<Entry> Block => Children ?? throw new InvalidDataException("缺少配置块。");
    public Entry? Find(string key)
    {
        var matches = Block.Where(x => x.Key.Equals(key,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        if (matches.Length > 1) throw new InvalidDataException("配置项重复。");
        return matches.FirstOrDefault();
    }
    public Entry Require(string key) => Find(key) ?? throw new InvalidDataException("配置结构不受支持。");
}

internal static class KeyValues
{
    private static readonly Regex Token = new("""\G(?:[\s\uFEFF]+|//[^\r\n]*|"([^"\\]|\\.)*"|[{}]|[^\s{}"]+)""",
        RegexOptions.CultureInvariant,TimeSpan.FromSeconds(2));

    public static Entry Parse(string text)
    {
        int offset=0;
        Match? Next()
        {
            while (offset < text.Length)
            {
                var token=Token.Match(text,offset);
                if (!token.Success) throw new InvalidDataException("配置引号不完整。");
                offset+=token.Length;
                if (token.ValueSpan.Trim().IsEmpty || token.ValueSpan[0]=='\uFEFF' ||
                    token.ValueSpan.StartsWith("//")) continue;
                return token;
            }
            return null;
        }
        static string Unquote(Match m) => m.Value[0]=='"' ?
            m.Value[1..^1].Replace(@"\\",@"\").Replace("\\\"","\"") : m.Value;
        List<Entry> Read(int depth)
        {
            if (depth>64) throw new InvalidDataException("配置嵌套过深。");
            var values=new List<Entry>();
            while (Next() is { } key)
            {
                if (key.Value=="}" && depth>0) return values;
                if (key.Value is "{" or "}" || Next() is not { } value || value.Value=="}")
                    throw new InvalidDataException("配置格式不完整。");
                var inner=value.Value=="{" ? Read(depth+1) : null;
                values.Add(new(Unquote(key),inner==null?Unquote(value):"",key.Index,offset,inner));
            }
            if (depth!=0) throw new InvalidDataException("配置括号不匹配。");
            return values;
        }
        return new("","",0,text.Length,Read(0));
    }
}

internal sealed class GameInfoEditor
{
    private const string Meta="csgo/addons/metamod", Bot="csgo/overrides/botprofile.vpk";
    private readonly string text;
    private readonly Encoding encoding;
    private readonly int anchor;
    private readonly List<(int Start,int Length)> edits=new();
    internal bool HasMeta { get; }
    internal bool HasBot { get; }
    internal GameInfoEditor(byte[] bytes)
    {
        encoding=bytes.AsSpan().StartsWith(Encoding.Unicode.Preamble) ? new UnicodeEncoding(false,false,true) :
            bytes.AsSpan().StartsWith(Encoding.BigEndianUnicode.Preamble) ? new UnicodeEncoding(true,false,true) :
            new UTF8Encoding(false,true);
        text=encoding.GetString(bytes); // Keep BOM if present.
        var doc=KeyValues.Parse(text);
        if (doc.Block.Count!=1) throw new InvalidDataException("存在额外配置入口。");
        var paths=doc.Require("GameInfo").Require("FileSystem").Require("SearchPaths").Block;
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var p in paths)
        {
            var path=p.Value.Replace('\\','/').ToLowerInvariant();
            string pair=p.Key.ToLowerInvariant()+" "+path;
            if(!seen.Add(pair) || p.Children!=null) throw new InvalidDataException("搜索路径重复或嵌套。");
            if (pair is "game core" or "mod csgo" or "game_lowviolence csgo_lv" or
                "addonroot csgo_addons" or "officialaddonroot csgo_community_addons") continue;
            if (pair!="game csgo" && pair!="game "+Meta && pair!="game "+Bot)
                throw new InvalidDataException("发现未知搜索路径，请先检查游戏配置。");
            int start=text.LastIndexOf('\n',p.Start)+1;
            int end=text.IndexOf('\n',p.End);
            if (end<0 || !text.AsSpan(start,p.Start-start).Trim().IsEmpty ||
                text.AsSpan(p.Start,p.End-p.Start).Contains('\n'))
                throw new InvalidDataException("加载入口不是独立行。");
            var tail=text.AsSpan(p.End,end-p.End).Trim();
            if (!tail.IsEmpty && !tail.StartsWith("//")) throw new InvalidDataException("加载入口包含额外指令。");
            if (path=="csgo") { anchor=start; continue; }
            if (anchor!=0) throw new InvalidDataException("加载入口顺序异常。");
            HasMeta |= path==Meta;
            HasBot |= path==Bot;
            edits.Add(tail.IsEmpty ? (start,end+1-start) : (p.Start,p.End-p.Start));
        }
        if (anchor==0 || !seen.Contains("game core")) throw new InvalidDataException("缺少 CS2 默认搜索路径。");
    }

    // Older panels left empty lines after both shared entries. Only remove them if
    // the result exactly reproduces the user's confirmed file for this installation.
    internal byte[]? RestoreSpacing(string fingerprint)
    {
        if (HasMeta || HasBot) return null;
        int start=anchor;
        for (int count=0;count<2 && start>0;count++)
        {
            if (text[--start]!='\n') break;
            if (start>0 && text[start-1]=='\r') start--;
            if (start>0 && text[start-1]!='\n') break;
            var candidate=encoding.GetBytes(text.Remove(start,anchor-start));
            if (EnvironmentDetector.Hash(candidate)==fingerprint) return candidate;
        }
        return null;
    }

    internal byte[] Render(bool practice,bool bots)
    {
        var result=new StringBuilder(text);
        if (practice)
        {
            var nl=text.Contains("\r\n")?"\r\n":"\n";
            string Line(string value)=>"\t\t\tGame\t"+value+nl;
            result.Insert(anchor,(bots?Line(Bot):"")+Line(Meta));
        }
        foreach (var (start,count) in edits.AsEnumerable().Reverse()) result.Remove(start,count);
        return encoding.GetBytes(result.ToString());
    }
}
