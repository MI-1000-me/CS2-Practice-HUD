using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace PracticeHud.Transport;

public enum Kind { Map, Spawn, Sample, Shot, Death, MapEnd, Inactive, Heartbeat }

public sealed record Packet(Kind Kind, int Tick, long Milliseconds,
    string? Map = null, float X = 0, float Y = 0, float Z = 0, bool Grounded = false,
    string? Weapon = null, float MaxSpeed = 0, PracticeHud.Core.WeaponTelemetry? Telemetry = null);

internal sealed record Frame(int Version, long Sequence, Packet Payload);

internal static class Wire
{
    public const string Name = "CS2PracticeHud.v3";
    public const int MaxAgeMs = 750;
    private const int Limit = 4096;

    [DllImport("kernel32.dll")]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out int pid);
    [DllImport("kernel32.dll")]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out int pid);

    public static bool CheckPeer(PipeStream pipe, string name)
        => CheckPeer(pipe, name, out _);

    public static bool CheckPeer(PipeStream pipe, string name, out int pid)
    {
        pid = 0;
        try
        {
            bool valid = pipe is NamedPipeServerStream
                ? GetNamedPipeClientProcessId(pipe.SafePipeHandle, out pid)
                : GetNamedPipeServerProcessId(pipe.SafePipeHandle, out pid);
            if (!valid) return false;
            using var peer = Process.GetProcessById(pid);
            using var self = Process.GetCurrentProcess();
            return peer.SessionId == self.SessionId && peer.ProcessName.Equals(name, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        { return false; }
    }

    public static async Task Write(Stream stream, long sequence, Packet packet, CancellationToken token)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(new Frame(3, sequence, packet));
        if (json.Length > Limit) throw new InvalidDataException();
        var bytes = new byte[4 + json.Length];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, json.Length);
        json.CopyTo(bytes, 4);
        await stream.WriteAsync(bytes, token);
    }

    public static async Task<Packet> Read(Stream stream, long sequence, CancellationToken token)
    {
        var prefix = new byte[4];
        await stream.ReadExactlyAsync(prefix, token);
        int size = BinaryPrimitives.ReadInt32LittleEndian(prefix);
        if (size is < 1 or > Limit) throw new InvalidDataException();
        var bytes = new byte[size];
        await stream.ReadExactlyAsync(bytes, token);
        var frame = JsonSerializer.Deserialize<Frame>(bytes);
        if (frame is not { Version: 3, Payload: not null } || frame.Sequence != sequence)
            throw new InvalidDataException();
        return frame.Payload;
    }
}
