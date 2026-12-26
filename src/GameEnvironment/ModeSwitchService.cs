namespace PracticeHud.GameEnvironment;

public sealed record ModeView(GameSnapshot Current, bool RestoreBots, bool ExternalChange, string? Notice)
{
    public OnlineBaseline? Baseline { get; init; }
    internal string? BeforePractice { get; init; }
    public bool CanRepairSpacing { get; internal init; }
    private bool HasVersion => ulong.TryParse(Current.Steam.BuildId,out var build) && build>0;
    public bool SameBuild => HasVersion && Baseline!=null && Baseline.BuildId==Current.Steam.BuildId;
    public bool MatchesOnline => Current.Mode==GameMode.Online && SameBuild &&
        Baseline!.GameInfo==Current.Fingerprint && Baseline.ModesHash==Current.ModesHash;
    public bool CanConfirm => Current.Mode==GameMode.Online && Current.Blocked==null &&
        !Current.Steam.MultipleInstalls && HasVersion && Current.ModesHash.Length==64 &&
        !MatchesOnline && !CanRepairSpacing;
    public string? CheckMessage
    {
        get
        {
            if(Current.Mode!=GameMode.Online) return null;
            if(MatchesOnline) return "gameinfo.gi 和模式配置与已确认的联机基准一致。";
            if(CanRepairSpacing) return "发现旧入口留下的空行。可恢复为已确认的原文件。";
            if(!HasVersion || Current.ModesHash.Length!=64)
                return "无法核对游戏版本或模式配置。";
            if(Baseline==null) return BeforePractice==Current.Fingerprint
                ? "已恢复练习前的 gameinfo.gi，尚未确认联机基准。"
                : "加载入口已关闭，尚未记录联机基准。";
            if(!SameBuild) return "CS2 版本已变化，旧基准不再适用。";
            if(Baseline.ModesHash!=Current.ModesHash) return "游戏模式配置已变化，HUD 不会修改这些文件。";
            return "gameinfo.gi 与已确认的联机基准不同。";
        }
    }

    public string? Denied(GameMode target)
    {
        if (Current.Blocked!=null) return Current.Blocked;
        if (target is not (GameMode.Online or GameMode.Practice)) return "目标模式不明确。";
        if (Current.Mode==target) return null;
        if (target==GameMode.Practice)
        {
            if (CanRepairSpacing) return "请先修复联机配置，以便练习结束后原样恢复。";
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
            var view=new ModeView(s,bots,external,notice)
            {
                Baseline=saved?.Online, BeforePractice=saved?.BeforePractice
            };
            if(s.Mode==GameMode.Online && view.SameBuild && !view.MatchesOnline &&
                view.Baseline!.ModesHash==s.ModesHash)
            {
                var editor=new GameInfoEditor(File.ReadAllBytes(EnvironmentDetector.GameInfo(s.Steam.Root)));
                view=view with { CanRepairSpacing=editor.RestoreSpacing(view.Baseline.GameInfo)!=null };
            }
            return view;
        }
        catch(Exception e) when(EnvironmentDetector.Expected(e))
        {
            var reason="无法读取本应用的模式记录，请检查环境目录。";
            return new(s with { Error=reason },false,false,reason);
        }
    }

    // Called only via explicit acknowledgement after the user verifies in Steam.
    // This records local file fingerprints, not a Steam or VAC attestation.
    public ModeView ConfirmOnline(ModeView expected)
    {
        if(!expected.CanConfirm) throw new InvalidOperationException("当前无法记录联机基准。");
        Directory.CreateDirectory(data);
        using var lease=File.Open(Path.Combine(data,"switch.lock"),FileMode.OpenOrCreate,FileAccess.Write,FileShare.None);
        var root=expected.Current.Steam.Root!;
        var actual=Inspect(root);
        if(actual!=expected || !actual.CanConfirm) throw new InvalidOperationException("配置已变化，请重新核对。");
        var s=actual.Current;
        var baseline=new OnlineBaseline(s.Steam.BuildId!,s.Fingerprint,s.ModesHash);
        new BackupManager(data,root).Save(new(s.Mode,actual.RestoreBots,s.Fingerprint,baseline));
        return Inspect(root);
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
        if(expected.Current.Mode==target && !expected.CanRepairSpacing) return expected;
        var path=EnvironmentDetector.GameInfo(root);
        var original=File.ReadAllBytes(path);
        if(EnvironmentDetector.Hash(original)!=expected.Current.Fingerprint)
            throw new InvalidOperationException("游戏文件已变化，请重新检测。");
        var editor=new GameInfoEditor(original);
        var practice=target==GameMode.Practice;
        var bytes=editor.Render(practice,expected.RestoreBots);
        if(!practice && expected.SameBuild && expected.Baseline!.ModesHash==expected.Current.ModesHash &&
            EnvironmentDetector.Hash(bytes)!=expected.Baseline.GameInfo)
        {
            var repaired=new GameInfoEditor(bytes).RestoreSpacing(expected.Baseline.GameInfo);
            if(expected.CanRepairSpacing && repaired==null)
                throw new InvalidOperationException("无法精确恢复联机基准，未修改文件。");
            bytes=repaired ?? bytes;
        }
        // A switch begun from an online file must be reversible byte for byte.
        if(practice && expected.Current.Mode==GameMode.Online &&
            !new GameInfoEditor(bytes).Render(false,false).AsSpan().SequenceEqual(original))
            throw new InvalidDataException("练习入口无法无损撤销。");
        var parsed=new GameInfoEditor(bytes);
        if(parsed.HasMeta!=practice || parsed.HasBot!=(practice && expected.RestoreBots))
            throw new InvalidDataException("未生成预期的搜索路径。");

        var backups=new BackupManager(data,root);
        var pending=backups.Prepare(original);
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp", displaced=temp+".old";
        try
        {
            BackupManager.WriteNew(temp,bytes);
            Recheck();
            File.Replace(temp,path,displaced);
            try
            {
                if(!File.ReadAllBytes(displaced).AsSpan().SequenceEqual(original))
                    throw new IOException("切换时发生了外部写入。");
                var after=detector.Inspect(root);
                var anticipated=expected.Current with
                {
                    Mode=target, Bots=practice && expected.RestoreBots, Fingerprint=EnvironmentDetector.Hash(bytes)
                };
                if(after!=anticipated)
                    throw new IOException("切换后验证失败。");
                backups.Commit(pending,new(target,expected.RestoreBots,after.Fingerprint,expected.Baseline,
                    practice && expected.Current.Mode==GameMode.Online ? expected.Current.Fingerprint : expected.BeforePractice));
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
            // A cleanup failure must not report a committed switch as failed.
            try { File.Delete(displaced); }
            catch(Exception e) when(EnvironmentDetector.Expected(e)) { /* Leave the old file for manual cleanup. */ }
            return Inspect(root);
        }
        finally { File.Delete(temp); }
    }
}
