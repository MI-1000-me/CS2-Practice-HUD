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

    public HudRuntime(string dataDir, string? testScope, DiagnosticLog log)
    {
        style = LoadStyle(dataDir, log);
        Center = new(style);
        var limits = new Dictionary<string,double>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in style.WeaponThresholds) limits[pair.Key] = pair.Value;
        Receiver = new(testScope == null ? Wire.Name : testScope + ".Game", "cs2",
            new ScoringRules(style.AutoThreshold, limits), Path.Combine(dataDir, "practice-v1.json"), log);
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
        var keys = input.Read(layout.Value,style.ShowKeys);
        state = Receiver.State;
        if (state.Latest == null || !input.Allowed()) { Center.Hide(); return; }
        Center.Publish(state.Latest.Value, keys, state.Score, state.Feedback, Environment.TickCount64);
    }

    private static HudStyle LoadStyle(string dataDir, DiagnosticLog log)
    {
        string path = Path.Combine(dataDir, "config.json");
        try
        {
            if (!File.Exists(path)) { log.Info("Config", "Using default style"); return new(); }
            var value = JsonSerializer.Deserialize<HudStyle>(File.ReadAllText(path));
            if (value == null || value.WeaponThresholds == null) throw new JsonException();
            foreach (var color in new[] { value.Background, value.Pressed, value.Good, value.Bad, value.Uncertain })
                if (color == null || !Regex.IsMatch(color, @"\A#[a-fA-F0-9]{6}\z")) throw new JsonException();
            log.Info("Config", "Style loaded");
            return value with
            {
                FeedbackMs = Math.Clamp(value.FeedbackMs,100,3000),
                Scale = Math.Clamp(value.Scale,.5,2),
                Opacity = Math.Clamp(value.Opacity,0,1)
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { log.Info("Config", $"Style fallback reason={ex.GetType().Name}", "WARN"); return new(); }
    }

    public void Dispose()
    {
        timer.Stop();
        input.Dispose();
        Center.Hide();
    }
}
