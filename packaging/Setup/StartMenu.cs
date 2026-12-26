using System.IO;

namespace PracticeHud.Setup;

// Use Windows' shortcut API without replacing a user's existing shortcut.
internal static class StartMenu
{
    internal static bool Update(string folder,string executable,bool remove)
    {
        executable=Path.GetFullPath(executable);
        string path=Path.Combine(folder,"CS2 Practice HUD.lnk");
        if (remove && !File.Exists(path)) return true;
        var type=Type.GetTypeFromProgID("WScript.Shell",throwOnError:true)!;
        dynamic shell=Activator.CreateInstance(type)!;
        if(File.Exists(path))
        {
            dynamic existing=shell.CreateShortcut(path);
            if(!string.Equals((string)existing.TargetPath,executable,StringComparison.OrdinalIgnoreCase)
                || !string.IsNullOrEmpty((string)existing.Arguments)) return false;
            if(remove) File.Delete(path);
            return true;
        }
        Directory.CreateDirectory(folder);
        string temp=Path.Combine(folder,Guid.NewGuid().ToString("N")+".lnk");
        try
        {
            dynamic shortcut=shell.CreateShortcut(temp);
            shortcut.TargetPath=executable;
            shortcut.WorkingDirectory=Path.GetDirectoryName(executable)!;
            shortcut.Save();
            File.Move(temp,path);
            return true;
        }
        finally { if(File.Exists(temp)) File.Delete(temp); }
    }
}
