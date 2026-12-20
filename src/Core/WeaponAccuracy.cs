namespace PracticeHud.Core;

public sealed record ScoringRules(bool Automatic = true, IReadOnlyDictionary<string,double>? Overrides = null,
    double ReferencePercent = 34, AnalysisPolicy? Policy = null)
{
    public double? Limit(string weapon, double maximum) =>
        new Cs2WeaponAccuracyModel(this).Evaluate(weapon, maximum, null).Limit;
}

public readonly record struct AccuracyDecision(double? Limit, RatingSource Source);

public interface IWeaponAccuracyModel
{
    AccuracyDecision Evaluate(string weapon, double maximum, WeaponTelemetry? telemetry);
}

// Until the movement-only penalty curve is validated, expose training references only.
public sealed class Cs2WeaponAccuracyModel(ScoringRules rules) : IWeaponAccuracyModel
{
    public AccuracyDecision Evaluate(string weapon, double maximum, WeaponTelemetry? telemetry)
    {
        var name = weapon.StartsWith("weapon_", StringComparison.OrdinalIgnoreCase) ? weapon[7..] : weapon;
        if (rules.Overrides is { Count: > 0 } limits)
        {
            if (!limits.TryGetValue(name,out var manual) &&
                !(limits is Dictionary<string,double> d && d.Comparer.Equals(StringComparer.OrdinalIgnoreCase)))
            {
                foreach (var pair in limits)
                    if (name.Equals(pair.Key,StringComparison.OrdinalIgnoreCase)) { manual=pair.Value; break; }
            }
            if (double.IsFinite(manual) && manual > 0) return new(manual, RatingSource.Manual);
        }
        maximum = telemetry?.MaxSpeed ?? maximum;
        if (rules.Automatic && double.IsFinite(maximum) && maximum > 0 && rules.ReferencePercent is > 0 and <= 100)
            return new(maximum * rules.ReferencePercent / 100, RatingSource.Reference);
        return new(null, RatingSource.Unknown);
    }
}
