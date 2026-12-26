// Compile as two small Windows entry points. Preserve the real host's file name:
// the local practice pipe checks the process name "PracticeHud.Desktop".
using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;

internal static class Entry
{
#if PANEL
    private const string Target = @"组件\Desktop\PracticeHud.Desktop.exe";
#else
    private const string Target = @"组件\Setup.exe";
#endif

    [STAThread]
    private static int Main(string[] args)
    {
        bool verify = args.Length == 1 && args[0] == "--verify";
        try
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Target);
            var info = new ProcessStartInfo(path, verify ? "--verify" : "") {
                WorkingDirectory = Path.GetDirectoryName(path), UseShellExecute = false
            };
            using (var child = Process.Start(info))
            {
                if (child == null) throw new IOException("无法打开程序。");
                if (!verify) return 0;
                return child.WaitForExit(20000) ? child.ExitCode : 2;
            }
        }
        catch (Exception ex)
        {
            if (!verify) MessageBox.Show("请将入口和「组件」文件夹放在一起。\n" + ex.Message,
                "CS2 Practice HUD", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return 1;
        }
    }
}
