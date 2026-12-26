using System.IO;
using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Windows;
using System.Windows.Media.Imaging;
using PracticeHud.Setup;

internal static class Checks
{
    static void Check(bool ok,string text)
    {
        if(!ok) throw new Exception(text);
        Console.WriteLine("PASS "+text);
    }
    static void Rejected(Action action,string text)
    {
        try { action(); }
        catch(Exception e) when(e is IOException or InvalidDataException) { Check(true,text); return; }
        throw new Exception("Expected rejection: "+text);
    }

    [STAThread]
    static void Main(string[] args)
    {
        var release=Path.GetFullPath(args.Single());
        string Find(string pattern)=>Directory.GetFiles(release,pattern).Single();
        foreach(var line in File.ReadAllLines(Find("SHA256SUMS.txt")))
        {
            string file=line[66..];
            Check(Path.GetFileName(file)==file && Installer.Hash(File.ReadAllBytes(Find(file)))==line[..64],"checksum "+file);
        }
        using var temp=new TempFolder();
        string At(string sub)=>Path.Combine(temp.Path,sub);
        var bundle=At("解压 release");
        ZipFile.ExtractToDirectory(Find("CS2PracticeHUD-*.zip"),bundle);
        // WPF resolves BAML by assembly name. Read the release resource without loading
        // a second copy of Setup into the test process.
        var contents=File.ReadAllBytes(Find("release.json"));
        using(var pe=new PEReader(File.OpenRead(Path.Combine(bundle,"Setup.dll"))))
        {
            var metadata=pe.GetMetadataReader();
            var resource=metadata.ManifestResources.Select(metadata.GetManifestResource)
                .Single(r=>metadata.GetString(r.Name)=="release.json");
            var section=pe.GetSectionData(pe.PEHeaders.CorHeader!.ResourcesDirectory.RelativeVirtualAddress);
            var reader=section.GetReader((int)resource.Offset,section.Length-(int)resource.Offset);
            Check(reader.ReadBytes(reader.ReadInt32()).SequenceEqual(contents),"embedded release catalog");
        }
        var catalog=JsonSerializer.Deserialize<Catalog>(contents)!;
        Check(catalog.GameWire==3 && catalog.WidgetWire==2 && catalog.Desktop.Files.Count==7 &&
            catalog.Training.Files.Count==2 && Version.TryParse(catalog.Api,out _),"protocols, API and component boundaries");
        int Verify()
        {
            var start=new System.Diagnostics.ProcessStartInfo(Path.Combine(bundle,"Setup.exe"),"--verify")
            {
                UseShellExecute=false, WorkingDirectory=bundle, WindowStyle=System.Diagnostics.ProcessWindowStyle.Hidden
            };
            using var p=System.Diagnostics.Process.Start(start)!;
            if(!p.WaitForExit(15000)) throw new Exception("Setup verification timed out");
            return p.ExitCode;
        }
        Check(Verify()==0,"actual packaged Setup.exe verifies both payloads");
        var desktopSource=Path.Combine(bundle,"Desktop");
        var pluginSource=Path.Combine(bundle,"Training","PracticeHud.ServerPlugin");
        var desktop=At("Programs/CS2PracticeHUD/Desktop");
        var plugin=At("fake game/addons/counterstrikesharp/plugins/PracticeHud.ServerPlugin");
        var state=At("local/Desktop");
        var app=new Installer(desktopSource,desktop,state,catalog.Desktop,()=>{});
        var training=new Installer(pluginSource,plugin,At("local/Training"),catalog.Training,()=>{});
        string[] allowed=["Setup.exe","Setup.dll","Setup.runtimeconfig.json","Setup.deps.json",
            "PracticeHud.GameEnvironment.dll","使用说明.txt",
            ..catalog.Desktop.Files.Keys.Select(n=>Path.Combine("Desktop",n)),
            ..catalog.Training.Files.Keys.Select(n=>Path.Combine("Training","PracticeHud.ServerPlugin",n))];
        Check(allowed.ToHashSet().SetEquals(Directory.GetFiles(bundle,"*",SearchOption.AllDirectories)
            .Select(f=>Path.GetRelativePath(bundle,f))),"only installer, desktop and plugin in player archive");
        void CheckZip(string pattern,string prefix,Component component)
        {
            using var zip=ZipFile.OpenRead(Find(pattern));
            Check(zip.Entries.Count==component.Files.Count && zip.Entries.All(e=>
            {
                using var data=e.Open();
                return e.FullName==prefix+e.Name && Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data))==component.Files[e.Name];
            }),"independent archive "+pattern);
        }
        CheckZip("Desktop-*.zip","",catalog.Desktop);
        CheckZip("PracticeHud.ServerPlugin-*.zip","PracticeHud.ServerPlugin/",catalog.Training);
        using(var package=ZipFile.OpenRead(Find("*.msix")))
        {
            Check(package.Entries.All(e=>!e.FullName.Contains("Diagnostics") && !e.FullName.Contains("ServerPlugin")
                && !e.FullName.EndsWith(".pfx") && !e.FullName.EndsWith(".pdb")),"MSIX excludes plugins and development files");
        }

        var window=new SetupWindow(catalog,temp.Path);
        var view=(FrameworkElement)window.Content;
        ((System.Windows.Controls.ScrollViewer)view).Background=window.Background;
        view.Measure(new Size(575,475));
        view.Arrange(new Rect(0,0,575,475));
        view.UpdateLayout();
        Check(window.Install.IsEnabled && !window.Open.IsEnabled && !window.Remove.IsEnabled,"fresh WPF installer offers desktop first");
        if(Environment.GetEnvironmentVariable("HUD_SETUP_CAPTURE") is { } capture)
        {
            var bitmap=new RenderTargetBitmap(575,475,96,96,System.Windows.Media.PixelFormats.Pbgra32);
            bitmap.Render(view);
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var output=File.Create(capture);
            encoder.Save(output);
        }
        window.Close();
        var user=At("local/practice-v1.json");
        Directory.CreateDirectory(At("local"));
        File.WriteAllText(user,"history");
        var config=At("fake game/gameinfo.gi");
        Directory.CreateDirectory(At("fake game"));
        File.WriteAllText(config,"online");
        app.Apply(false);
        Check(app.Status()=="已安装 "+catalog.Desktop.Version && !Directory.Exists(plugin),"desktop installs without game changes");
        var exe=Path.Combine(desktop,"PracticeHud.Desktop.exe");
        var menu=At("模拟开始菜单");
        Check(StartMenu.Update(menu,exe,false) && StartMenu.Update(menu,exe,false) &&
            File.Exists(Path.Combine(menu,"CS2 Practice HUD.lnk")),"shortcut created and reused in isolated folder");
        Check(!StartMenu.Update(menu,At("unrelated.exe"),true) && StartMenu.Update(menu,exe,true) &&
            Directory.GetFiles(menu).Length==0,"unrelated shortcut protected, owned shortcut removable");

        var other=Path.Combine(desktop,"user-file.txt");
        File.WriteAllText(other,"keep");
        File.Delete(exe);
        Check(app.Status()=="需要修复","missing executable detected");
        app.Apply(false);
        Check(File.Exists(exe),"repair missing desktop file");
        var key=catalog.Desktop.Files.Keys.First();
        var original=File.ReadAllBytes(Path.Combine(desktopSource,key));
        File.WriteAllText(Path.Combine(desktopSource,key),"mismatch");
        Check(Verify()==1,"packaged executable rejects tampered files");
        Rejected(()=>app.Apply(false),"modified distribution rejected");
        Check(app.Status().StartsWith("已安装"),"failed package check leaves current installation unchanged");
        var v2=catalog.Desktop with { Version="2",Files=new(catalog.Desktop.Files) };
        v2.Files[key]=Installer.Hash(File.ReadAllBytes(Path.Combine(desktopSource,key)));
        var next=new Installer(desktopSource,desktop,state,v2,()=>{});
        int calls=0;
        var interrupted=new Installer(desktopSource,desktop,state,v2,()=>
        {
            if(++calls==3) throw new IOException("Concurrent game start");
        });
        Rejected(()=>interrupted.Apply(false),"interrupted upgrade");
        Check(calls==3 && app.Status()=="已安装 "+catalog.Desktop.Version &&
            File.ReadAllBytes(Path.Combine(desktop,key)).SequenceEqual(original),"rollback restores previous version and bytes");
        var backup=next.Apply(false);
        Check(next.Status()=="已安装 2" && backup!=null && File.ReadAllBytes(Path.Combine(backup,key)).SequenceEqual(original),
            "upgrade retains prior files");
        File.WriteAllBytes(Path.Combine(desktopSource,key),original);
        var blocked=new Installer(pluginSource,plugin,At("local/Training"),catalog.Training,()=>throw new IOException("CS2"));
        Rejected(()=>blocked.Apply(false),"running game guard stops plugin writes");
        Check(!Directory.Exists(plugin),"no folder created on blocked installation");
        Directory.CreateDirectory(plugin);
        var dll=Path.Combine(plugin,"PracticeHud.ServerPlugin.dll");
        File.WriteAllText(dll,"manual plugin");
        Rejected(()=>training.Apply(true),"unmanaged manual plugin not uninstalled");
        var saved=training.Apply(false);
        Check(saved!=null && File.ReadAllText(Path.Combine(saved,Path.GetFileName(dll)))=="manual plugin" &&
            training.Status()=="已安装 "+catalog.Training.Version,"existing plugin backed up, independent installation");
        File.WriteAllText(dll,"external edit");
        Rejected(()=>training.Apply(true),"external edit prevents removal");
        Check(File.ReadAllText(dll)=="external edit","externally changed DLL retained");
        training.Apply(false);
        next.Apply(true);
        Check(File.Exists(dll) && !File.Exists(exe) && File.ReadAllText(other)=="keep","desktop removal preserves plugin and unrelated files");
        var mod=Path.Combine(plugin,"another-mod.txt");
        File.WriteAllText(mod,"keep");
        training.Apply(true);
        Check(!File.Exists(dll) && File.ReadAllText(mod)=="keep" && File.ReadAllText(config)=="online" &&
            File.ReadAllText(user)=="history","uninstall preserves other mods, game configuration and practice data");
    }

    private sealed class TempFolder : IDisposable
    {
        private readonly DirectoryInfo folder=Directory.CreateTempSubdirectory("PracticeHud-Packaging-");
        public string Path => folder.FullName;
        public void Dispose() => folder.Delete(true);
    }
}
