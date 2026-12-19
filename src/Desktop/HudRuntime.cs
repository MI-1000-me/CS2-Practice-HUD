using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using PracticeHud.Core;
using PracticeHud.Transport;

namespace PracticeHud.Desktop;

internal sealed class HudRuntime : IDisposable
{
    private readonly DispatcherTimer timer = new();
    private readonly LocalInput input;
    private readonly HudStyle style;
    private KeyLayout? layout;
    internal Receiver Receiver { get; }
    internal HudCenter Center { get; }

    public HudRuntime()
    {
        style = LoadStyle();
        Center = new(style);
        var limits = new Dictionary<string,double>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in style.WeaponThresholds) limits[pair.Key] = pair.Value;
        Receiver = new(new ScoringRules(style.AutoThreshold, limits),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CS2PracticeHud", "practice-v1.json"));
        input = new(Receiver);
        timer.Tick += Refresh;
        timer.Interval = TimeSpan.FromMilliseconds(200);
        timer.Start();
    }

    private void Refresh(object? sender, EventArgs args)
    {
        var state = Receiver.State;
        bool enabled = input.Allowed();
        var interval = TimeSpan.FromMilliseconds(enabled ? 16 : 200);
        if (timer.Interval != interval) timer.Interval = interval;
        if (!enabled || state.Latest == null)
        {
            input.Suspend();
            Center.Hide();
            if (state.Map == null) layout = null;
            return;
        }

        layout ??= style.FollowJumpBindings && style.ShowKeys ? WheelInput.LoadLayout() : KeyLayout.Standard;
        var keys = style.ShowKeys ? input.Read(layout.Value) : default;
        state = Receiver.State;
        if (state.Latest == null || !input.Allowed()) { Center.Hide(); return; }
        Center.Publish(state.Latest.Value, keys, state.Score, state.Feedback, Environment.TickCount64);
    }

    private static HudStyle LoadStyle()
    {
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CS2PracticeHud", "config.json");
        try
        {
            if (!File.Exists(path)) return new();
            var value = JsonSerializer.Deserialize<HudStyle>(File.ReadAllText(path));
            if (value == null || value.WeaponThresholds == null) return new();
            foreach (var color in new[] { value.Background, value.Pressed, value.Good, value.Bad, value.Uncertain })
                if (color == null || !Regex.IsMatch(color, @"\A#[a-fA-F0-9]{6}\z")) return new();
            return value with
            {
                FeedbackMs = Math.Clamp(value.FeedbackMs,100,3000),
                Scale = Math.Clamp(value.Scale,.5,2),
                Opacity = Math.Clamp(value.Opacity,0,1)
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { return new(); }
    }

    public void Dispose()
    {
        timer.Stop();
        input.Dispose();
        Center.Hide();
    }
}
