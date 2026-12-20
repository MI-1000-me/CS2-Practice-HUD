namespace PracticeHud.Core;

// Window lengths and noise floors are training parameters, not engine constants.
public sealed record AnalysisPolicy(int LookbackMs = 1000, double MovingSpeed = 15,
    double MinimumDrop = 5, int LandingTicks = 3, int BurstTicks = 16, int AdjacentTicks = 1);
public enum MovementKind { Stationary, Moving, Braking, Airborne, Landing }
public sealed record MovementFacts(MovementKind Kind, double Speed, double PeakSpeed,
    double? Acceleration, double? DirectionChangeDegrees);

public static class MovementAnalyzer
{
    public static MovementFacts Analyze(MotionHistory history, MotionSample at, long previousShot,
        long lastAir, AnalysisPolicy policy)
    {
        double speed = at.Speed, peak = speed;
        double? acceleration = null, angle = null;
        for (int i = history.Count - 1; i >= 0; i--)
        {
            var s = history.At(i);
            if (s.Tick > at.Tick || s.Time > at.Time) continue;
            if (s.Tick <= previousShot || s.Tick <= lastAir || !s.Grounded ||
                (at.Time - s.Time).TotalMilliseconds > policy.LookbackMs) break;
            peak = Math.Max(peak, s.Speed);
            if (s.Time == at.Time || s.Tick == at.Tick) continue;
            acceleration ??= (speed - s.Speed) / (at.Time - s.Time).TotalSeconds;
            if (angle == null && speed > 0 && s.Speed > 0)
            {
                var dot = (double)s.Velocity.X * at.Velocity.X + (double)s.Velocity.Y * at.Velocity.Y;
                angle = Math.Acos(Math.Clamp(dot / (s.Speed * speed), -1, 1)) * 180 / Math.PI;
            }
        }
        var kind = !at.Grounded ? MovementKind.Airborne :
            lastAir >= 0 && at.Tick - lastAir < policy.LandingTicks ? MovementKind.Landing :
            peak < policy.MovingSpeed ? MovementKind.Stationary :
            peak - speed >= policy.MinimumDrop ? MovementKind.Braking : MovementKind.Moving;
        return new(kind, speed, peak, acceleration, angle);
    }
}
