using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using PracticeHud.Core;

namespace PracticeHud.Transport;

[System.Runtime.Versioning.SupportedOSPlatform("windows")]

internal sealed class WidgetBridge(HudCenter center, DiagnosticLog? log = null)
{
    // The registered package SID is tied to CS2PracticeHUD.Widget_9k1a1ht476yn0, not to a user
    // or version. Recheck before changing package identity.
    private static readonly SecurityIdentifier Package = new(
        "S-1-15-2-3692340012-3863281038-921465038-3515753251-3475373619-2227325857-122231639");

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
        var pipeName = testPipe ?? $@"Sessions\{process.SessionId}\AppContainerNamedObjects\{Package.Value}\{WidgetWire.Leaf}";
        return NamedPipeServerStreamAcl.Create(pipeName,PipeDirection.Out,1,
            PipeTransmissionMode.Byte,PipeOptions.Asynchronous,0,4096,acl);
    }

    public async Task Serve(CancellationToken stop, string? name = null)
    {
        bool warned = false;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await using var server = Open(name);
                await server.WaitForConnectionAsync(stop);
                warned = false;
                log?.Info("Widget", "Display pipe connected");
                HudFrame? last = null;
                long sent = -1;
                while (!stop.IsCancellationRequested)
                {
                    var frame = center.Latest?.Frame;
                    long now = Environment.TickCount64;
                    if (frame?.Fresh(now) != true) frame = null;
                    if (sent < 0 || now - sent >= 125 || !(frame?.SameContent(last) ?? last == null))
                    {
                        await WidgetWire.Write(server, frame, stop);
                        sent = now;
                        last = frame;
                    }
                    await Task.Delay(frame == null ? 45 : 8, stop);
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                if (!warned && !stop.IsCancellationRequested)
                    log?.Info("Widget", $"Display pipe unavailable reason={ex.GetType().Name}", "WARN");
                warned = true;
                await Task.Delay(350, stop);
            }
        }
    }
}
