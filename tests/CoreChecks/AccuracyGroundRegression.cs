using System.Globalization;

internal static class AccuracyGroundRegression
{
    private const double FormulaTolerance = 1e-7;
    private const string Header = "weapon,speed,max_speed,move_base,observed_delta";

    // These expectations are fixed from the independently measured CSV/report, not
    // generated from the candidate curve. The interval endpoints are kept at their
    // source precision instead of the report's three-decimal display precision.
    private static readonly IReadOnlyDictionary<string, WeaponExpectation> Weapons =
        new Dictionary<string, WeaponExpectation>(StringComparer.Ordinal)
        {
            ["weapon_ak47"] = new(215, 0.17506, 88, 28,
                70.49619962330736, 73.79941134418686),
            ["weapon_deagle"] = new(230, 0.04810, 75, 14,
                75.97612160241054, 85.80976527220608),
            ["weapon_m4a1"] = new(225, 0.13788, 107, 37,
                75.21985258458098, 77.2755635527766),
            ["weapon_tec9"] = new(240, 0.00381, 67, 9,
                73.32371387358867, 84.87859970456992)
        };

    internal static void Validate(string path) => ValidateLines(File.ReadAllLines(path));

    internal static string MutationFailure(string path)
    {
        var lines = File.ReadAllLines(path);
        var fields = lines[1].Split(',');
        fields[4] = "0.001";
        lines[1] = string.Join(',', fields);

        try
        {
            ValidateLines(lines);
        }
        catch (InvalidDataException error)
        {
            return error.Message;
        }

        throw new Exception("mutated accuracy sample was accepted");
    }

    private static void ValidateLines(IReadOnlyList<string> lines)
    {
        if (lines.Count == 0 || !string.Equals(lines[0], Header, StringComparison.Ordinal))
            Fail(1, "<header>", "columns", Header, lines.Count == 0 ? "<missing>" : lines[0]);

        var rows = new Dictionary<string, List<AccuracyRow>>(StringComparer.Ordinal);
        foreach (var weapon in Weapons.Keys)
            rows.Add(weapon, []);

        for (var index = 1; index < lines.Count; index++)
        {
            var lineNumber = index + 1;
            var fields = lines[index].Split(',');
            var weapon = fields.Length == 0 || fields[0].Length == 0 ? "<missing>" : fields[0];
            if (fields.Length != 5)
                Fail(lineNumber, weapon, "column_count", "5", fields.Length.ToString(CultureInfo.InvariantCulture));
            if (!Weapons.TryGetValue(weapon, out var expectedWeapon))
                Fail(lineNumber, weapon, "weapon", string.Join('|', Weapons.Keys), weapon);

            var speed = ParseFinite(fields[1], lineNumber, weapon, "speed");
            var maxSpeed = ParseFinite(fields[2], lineNumber, weapon, "max_speed");
            var moveBase = ParseFinite(fields[3], lineNumber, weapon, "move_base");
            var observedDelta = ParseFinite(fields[4], lineNumber, weapon, "observed_delta");

            RequireEqual(lineNumber, weapon, "max_speed", expectedWeapon.MaxSpeed, maxSpeed);
            RequireEqual(lineNumber, weapon, "move_base", expectedWeapon.MoveBase, moveBase);
            if (speed < 0 || speed > maxSpeed)
                Fail(lineNumber, weapon, "speed_range", $"0..{Format(maxSpeed)}", Format(speed));
            if (observedDelta < 0 || observedDelta > moveBase)
                Fail(lineNumber, weapon, "observed_delta_range", $"0..{Format(moveBase)}", Format(observedDelta));

            // This only evaluates the report's candidate curve against measured
            // observed_delta. It is not a production scoring rule or an equality
            // decision for the 34% reference boundary.
            var x = Math.Clamp((speed - 0.34 * maxSpeed) / (0.61 * maxSpeed), 0, 1);
            var candidate = moveBase * Math.Pow(x, 0.25);
            if (Math.Abs(observedDelta - candidate) > FormulaTolerance)
                Fail(lineNumber, weapon, "candidate_formula", Format(observedDelta), Format(candidate));

            rows[weapon].Add(new(lineNumber, speed, observedDelta));
        }

        var total = rows.Values.Sum(group => group.Count);
        if (total != 337)
            Fail(1, "<all>", "sample_count", "337", total.ToString(CultureInfo.InvariantCulture));

        foreach (var (weapon, expected) in Weapons)
        {
            var group = rows[weapon];
            var anchorLine = group.Count == 0 ? 1 : group[0].LineNumber;
            if (group.Count != expected.SampleCount)
                Fail(anchorLine, weapon, "sample_count", expected.SampleCount.ToString(CultureInfo.InvariantCulture),
                    group.Count.ToString(CultureInfo.InvariantCulture));

            var zeroRows = group.Where(row => row.ObservedDelta == 0).ToArray();
            var positiveRows = group.Where(row => row.ObservedDelta > 0).ToArray();
            if (zeroRows.Length != expected.ZeroCount)
                Fail(anchorLine, weapon, "zero_delta_count", expected.ZeroCount.ToString(CultureInfo.InvariantCulture),
                    zeroRows.Length.ToString(CultureInfo.InvariantCulture));
            if (zeroRows.Length == 0 || positiveRows.Length == 0)
                Fail(anchorLine, weapon, "critical_interval", "zero and positive observations", "missing endpoint");

            var highestZero = zeroRows.MaxBy(row => row.Speed)!;
            var lowestPositive = positiveRows.MinBy(row => row.Speed)!;
            RequireEqual(highestZero.LineNumber, weapon, "highest_zero_speed", expected.HighestZeroSpeed, highestZero.Speed);
            RequireEqual(lowestPositive.LineNumber, weapon, "lowest_positive_speed", expected.LowestPositiveSpeed, lowestPositive.Speed);

            var reference = 0.34 * expected.MaxSpeed;
            if (!(highestZero.Speed < reference && reference < lowestPositive.Speed))
                Fail(anchorLine, weapon, "observed_critical_interval",
                    $"{Format(highestZero.Speed)} < {Format(reference)} < {Format(lowestPositive.Speed)}",
                    $"{Format(highestZero.Speed)} .. {Format(lowestPositive.Speed)}");
        }
    }

    private static double ParseFinite(string text, int line, string weapon, string field)
    {
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ||
            !double.IsFinite(value))
            Fail(line, weapon, field, "finite invariant-culture number", text);
        return value;
    }

    private static void RequireEqual(int line, string weapon, string field, double expected, double actual)
    {
        if (actual != expected)
            Fail(line, weapon, field, Format(expected), Format(actual));
    }

    private static string Format(double value) => value.ToString("G17", CultureInfo.InvariantCulture);

    private static void Fail(int line, string weapon, string field, string expected, string actual) =>
        throw new InvalidDataException(
            $"accuracy-ground failure: line={line}, weapon={weapon}, field={field}, expected={expected}, actual={actual}");

    private sealed record WeaponExpectation(double MaxSpeed, double MoveBase, int SampleCount, int ZeroCount,
        double HighestZeroSpeed, double LowestPositiveSpeed);
    private sealed record AccuracyRow(int LineNumber, double Speed, double ObservedDelta);
}
