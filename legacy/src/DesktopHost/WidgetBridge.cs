using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using PracticeHud.Shared;

namespace PracticeHud.DesktopHost;

internal sealed class WidgetBridge
{
    // The registered package SID is tied to WidgetFrame.PackageFamily, not to a user
    // or version. Validate it against the installed app in Check-InstalledWidget.ps1.
    private static readonly SecurityIdentifier Package = new(
        "S-1-15-2-3692340012-3863281038-921465038-3515753251-3475373619-2227325857-122231639");

    public volatile WidgetFrame Latest = WidgetFrame.Hidden;
    public volatile bool Connected;
    public volatile string Status = "等待 Game Bar 小组件";

    private static NamedPipeServerStream Open(string? testPipe)
    {
        var acl = new PipeSecurity();
        using var identity = WindowsIdentity.GetCurrent();
        acl.SetAccessRuleProtection(true,false);
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),
            PipeAccessRights.FullControl, AccessControlType.Deny));
        acl.AddAccessRule(new PipeAccessRule(identity.User!,PipeAccessRights.FullControl,AccessControlType.Allow));
        acl.AddAccessRule(new PipeAccessRule(Package,
            PipeAccessRights.Read | PipeAccessRights.Synchronize,AccessControlType.Allow));
        // Windows resolves LOCAL\ inside the packaged widget's AppContainer.
        // A desktop server must qualify that same name for the current session.
        // Only the unpackaged build check uses a private, unredirected pipe.
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        var pipeName = testPipe ?? $@"Sessions\{process.SessionId}\AppContainerNamedObjects\{Package.Value}\{WidgetFrame.PipeLeaf}";
        return NamedPipeServerStreamAcl.Create(pipeName,PipeDirection.Out,1,
            PipeTransmissionMode.Byte,PipeOptions.Asynchronous,0,4096,acl);
    }

    public async Task Serve(CancellationToken stop,string? name=null)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await using var server = Open(name);
                Status = "等待 Game Bar 小组件";
                await server.WaitForConnectionAsync(stop);
                Connected = true;
                Status = "小组件已连接";
                WidgetFrame? last = null;
                long sent = 0;
                while (!stop.IsCancellationRequested)
                {
                    var frame = Latest;
                    if (!frame.Fresh) frame = WidgetFrame.Hidden;
                    if (last == null || frame != last with {Time=frame.Time} || Environment.TickCount64 - sent >= 125)
                    {
                        var bytes = System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(frame) + "\n");
                        await server.WriteAsync(bytes,stop);
                        sent = Environment.TickCount64;
                        last = frame;
                    }
                    await Task.Delay(frame.Active ? 8 : 45,stop);
                }
            }
            catch(OperationCanceledException) { return; }
            catch(Exception ex) { Status = "小组件通信中断 · " + ex.Message; }
            finally { Connected = false; }
            if (!stop.IsCancellationRequested) await Task.Delay(650,stop);
        }
    }
}
