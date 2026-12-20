namespace PracticeHud.GameEnvironment;

public sealed record ModeView(GameSnapshot Current, bool RestoreBots, bool ExternalChange, string? Notice)
{
    public string? Denied(GameMode target)
    {
        if (Current.Blocked!=null) return Current.Blocked;
        if (target is not (GameMode.Online or GameMode.Practice)) return "目标模式不明确。";
        if (Current.Mode==target) return null;
        if (target==GameMode.Practice)
        {
            if (!Current.MetaInstalled || !Current.SharpInstalled) return "缺少 Metamod 或 CounterStrikeSharp。";
            if (RestoreBots && !Current.BotResource) return "原有 botprofile 资源缺失。";
        }
        return null;
    }
}

public sealed class ModeSwitchService(string data, EnvironmentDetector detector)
{
    public ModeView Inspect(string? manual=null)
    {
        var s=detector.Inspect(manual);
        if(s.Mode==GameMode.Unknown || s.Steam.Root==null) return new(s,false,false,s.Blocked);
        try
        {
            var saved=new BackupManager(data,s.Steam.Root).Read();
            bool external=saved!=null && saved.Fingerprint!=s.Fingerprint;
            bool bots=s.Mode==GameMode.Online ? saved?.Bots==true : s.Bots;
            string? notice=s.Mode==GameMode.Conflict ? "仅发现人机资源入口，需手动选择目标修复。" :
                external ? "游戏配置已在外部更改，将保留其他改动。" : null;
            if (s.Mode==GameMode.Online && bots && !s.BotResource)
            {
                // A third-party uninstall must not make our own practice mode unusable.
                bots=false;
                notice="原人机资源已移除。切回练习时仅恢复 Metamod 入口。";
            }
            return new(s,bots,external,notice);
        }
        catch(Exception e) when(EnvironmentDetector.Expected(e))
        {
            var reason="无法读取本应用的模式记录，请检查环境目录。";
            return new(s with { Error=reason },false,false,reason);
        }
    }

    // No caller-supplied bytes or file names: always regenerate from a verified installation.
    public ModeView Switch(ModeView expected,GameMode target)
    {
        if(expected.Denied(target) is string error) throw new InvalidOperationException(error);
        var root=expected.Current.Steam.Root!;
        Directory.CreateDirectory(data);
        using var lease=File.Open(Path.Combine(data,"switch.lock"),FileMode.OpenOrCreate,FileAccess.Write,FileShare.None);
        void Recheck()
        {
            var observed=Inspect(root);
            if(observed!=expected || observed.Denied(target)!=null)
                throw new InvalidOperationException("配置、依赖或进程状态已变化，请重新检测。");
        }
        Recheck();
        if(expected.Current.Mode==target) return expected;
        var path=EnvironmentDetector.GameInfo(root);
        var original=File.ReadAllBytes(path);
        if(EnvironmentDetector.Hash(original)!=expected.Current.Fingerprint)
            throw new InvalidOperationException("游戏文件已变化，请重新检测。");
        var editor=new GameInfoEditor(original);
        var practice=target==GameMode.Practice;
        var bytes=editor.Render(practice,expected.RestoreBots);
        var parsed=new GameInfoEditor(bytes);
        if(parsed.HasMeta!=practice || parsed.HasBot!=(practice && expected.RestoreBots))
            throw new InvalidDataException("未生成预期的搜索路径。");

        var backups=new BackupManager(data,root);
        var pending=backups.Prepare(original);
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp", displaced=temp+".old";
        BackupManager.WriteNew(temp,bytes);
        try
        {
            Recheck();
            File.Replace(temp,path,displaced);
            try
            {
                if(!File.ReadAllBytes(displaced).AsSpan().SequenceEqual(original))
                    throw new IOException("切换时发生了外部写入。");
                var after=detector.Inspect(root);
                if(after.Blocked!=null || after.Mode!=target || after.Fingerprint!=EnvironmentDetector.Hash(bytes))
                    throw new IOException("切换后验证失败。");
                backups.Commit(pending,new(target,expected.RestoreBots,after.Fingerprint));
            }
            catch(Exception e) when(EnvironmentDetector.Expected(e))
            {
                // Restore what File.Replace actually displaced, never a stale template.
                if(File.Exists(displaced) && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes))
                {
                    File.Replace(displaced,path,null);
                    throw new IOException("切换失败，已回滚。"+e.Message,e);
                }
                throw new IOException("检测到外部改动，未覆盖。已保留待恢复备份和临时原件。",e);
            }
            File.Delete(displaced);
            return Inspect(root);
        }
        finally { File.Delete(temp); }
    }
}
