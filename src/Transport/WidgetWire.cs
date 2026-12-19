#nullable enable
using System.Buffers.Binary;
using System.Text.Json;
using PracticeHud.Core;

namespace PracticeHud.Transport;

// Null is an explicit hide command. Never send input history or shot details.
internal static class WidgetWire
{
    public const string Leaf = "CS2PracticeHud.Widget.v2";
    private const int MaxBytes = 4096;

    public static async Task Write(Stream stream, HudFrame? frame, CancellationToken ct)
    {
        byte[] data = JsonSerializer.SerializeToUtf8Bytes(frame);
        if (data.Length > MaxBytes) throw new InvalidDataException();
        byte[] length = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(length, data.Length);
        await stream.WriteAsync(length, ct);
        await stream.WriteAsync(data, ct);
    }

    public static async Task<HudFrame?> Read(Stream stream, CancellationToken ct)
    {
        byte[] length = new byte[4];
        await stream.ReadExactlyAsync(length, ct);
        int size = BinaryPrimitives.ReadInt32LittleEndian(length);
        if (size is <= 0 or > MaxBytes) throw new InvalidDataException();
        byte[] data = new byte[size];
        await stream.ReadExactlyAsync(data, ct);
        var f = JsonSerializer.Deserialize<HudFrame>(data);
        if (f == null) return null;
        static bool Color(string? s) => s is { Length: 7 } && s[0]=='#' && s.Skip(1).All(Uri.IsHexDigit);
        if (f.Keys is not { Count: 0 or 9 } || f.Keys.Any(k => k?.Label is not { Length: > 0 and <= 32 } || !Color(k.Color))
            || !Color(f.Background) || f.Speed?.Length > 40 || f.Rate?.Length > 16
            || f.Scale is < .5 or > 2 || f.Opacity is < 0 or > 1)
            throw new InvalidDataException();
        return f.Fresh(Environment.TickCount64) ? f : null;
    }
}
