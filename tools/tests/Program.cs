using TankStations;

int failures = 0;
int checks = 0;

void Check(string name, bool condition)
{
    checks++;
    if (condition)
    {
        Console.WriteLine("PASS " + name);
        return;
    }
    failures++;
    Console.Error.WriteLine("FAIL " + name);
}

void Close(string name, double expected, double actual, double tolerance = 1e-10)
{
    Check(name + $" (expected {expected:R}, got {actual:R})", Math.Abs(expected - actual) <= tolerance);
}

Check("generic None rejects empty ordinary gas", !TransferRules.AcceptGenericGas("None", 0.0, false));
Check("generic None rejects existing ordinary gas", !TransferRules.AcceptGenericGas("None", 1.0, false));
Check("generic None rejects pollutants", !TransferRules.AcceptGenericGas("None", 1.0, true));
Check("generic Current Contents rejects empty", !TransferRules.AcceptGenericGas("Current Contents", 0.0, false));
Check("generic Current Contents accepts existing ordinary gas", TransferRules.AcceptGenericGas("Current Contents", 1.0, false));
Check("generic Current Contents accepts existing pollutant", TransferRules.AcceptGenericGas("Current Contents", 1.0, true));
Check("generic Current Contents accepts a stock-style trace", TransferRules.AcceptGenericGas("Current Contents", 0.0001, false));
Check("generic Pollutants rejects empty ordinary gas", !TransferRules.AcceptGenericGas("Pollutants", 0.0, false));
Check("generic Pollutants rejects existing ordinary gas", !TransferRules.AcceptGenericGas("Pollutants", 1.0, false));
Check("generic Pollutants accepts empty pollutant", TransferRules.AcceptGenericGas("Pollutants", 0.0, true));
Check("generic Pollutants accepts existing pollutant", TransferRules.AcceptGenericGas("Pollutants", 1.0, true));
Check("unknown generic policy fails closed", !TransferRules.AcceptGenericGas("All Gases", 1.0, true));

Close("solar falloff at 1 AU", 1.0, TransferRules.InverseSquareFalloff(1.0, 0.004));
Close("solar falloff at 2 AU", 0.25, TransferRules.InverseSquareFalloff(2.0, 0.004));
Close("solar falloff at 10 AU", 0.01, TransferRules.InverseSquareFalloff(10.0, 0.004));
Close("solar radius clamps singularity", 2500.0, TransferRules.InverseSquareFalloff(0.0, 0.02));
Check("solar has no far-AU cutoff", TransferRules.InverseSquareFalloff(1_000_000.0, 0.004) > 0.0);
Close("invalid solar distance fails closed", 0.0, TransferRules.InverseSquareFalloff(double.NaN, 0.004));

Close("planet He3 at 100 kPa", 0.0375, TransferRules.PlanetBonusRate(0.0375, 100.0, 1.0));
Close("planet D2O at 100 kPa", 0.5, TransferRules.PlanetBonusRate(0.5, 100.0, 1.0));
Close("planet pressure scales linearly", 0.25, TransferRules.PlanetBonusRate(0.5, 50.0, 1.0));
Close("planet altitude applies once", 0.25, TransferRules.PlanetBonusRate(0.5, 100.0, 0.5));
Close("planet pressure and altitude multiply", 0.125, TransferRules.PlanetBonusRate(0.5, 50.0, 0.5));
Close("zero planet pressure yields zero", 0.0, TransferRules.PlanetBonusRate(0.5, 0.0, 1.0));
Close("zero altitude factor yields zero", 0.0, TransferRules.PlanetBonusRate(0.5, 100.0, 0.0));
Close("negative configured rate fails closed", 0.0, TransferRules.PlanetBonusRate(-1.0, 100.0, 1.0));

Close("failed add with no mutation delivers zero", 0.0, TransferRules.MeasuredDelivery(100.0, 0.0, 0.0, 0.0));
Close("fully processed gas add is counted once", 100.0, TransferRules.MeasuredDelivery(100.0, 100.0, 100.0, 100.0));
Close("pending full gas delta wins over partial condition", 100.0, TransferRules.MeasuredDelivery(100.0, 40.0, 40.0, 100.0));
Close("cleared pending delta leaves completed gas delivery", 100.0, TransferRules.MeasuredDelivery(100.0, 100.0, 100.0, 0.0));
Close("negative destination deltas are not delivery", 0.0, TransferRules.MeasuredDelivery(100.0, -1.0, -2.0, -3.0));
Close("measured delivery is capped at attempted amount", 100.0, TransferRules.MeasuredDelivery(100.0, 200.0, 0.0, 0.0));

Close("delivered sweep at full flow", 300.0, TransferRules.DeliveredSweptLiters(300.0, 300.0, 300.0));
Close("delivered sweep respects source/cap limits", 1.0, TransferRules.DeliveredSweptLiters(300.0, 300.0, 1.0));
Close("delivered sweep respects delivery shortfall", 150.0, TransferRules.DeliveredSweptLiters(300.0, 300.0, 150.0));
Close("delivered sweep clamps over-delivery", 300.0, TransferRules.DeliveredSweptLiters(300.0, 300.0, 600.0));
Close("delivered sweep is zero with no demand", 0.0, TransferRules.DeliveredSweptLiters(300.0, 0.0, 1.0));

const double secondsPerDay = 86400.0;
Close("solar He3 default kg/day at 1 AU", 12960.0, 0.15 * secondsPerDay, 1e-7);
Close("solar D2O default kg/day at 1 AU", 432.0, 0.005 * secondsPerDay, 1e-7);
Close("solar He3 default kg/day at 10 AU", 129.6, 0.15 * TransferRules.InverseSquareFalloff(10.0, 0.004) * secondsPerDay, 1e-7);
Close("solar D2O default kg/day at 10 AU", 4.32, 0.005 * TransferRules.InverseSquareFalloff(10.0, 0.004) * secondsPerDay, 1e-7);
Close("planet He3 default kg/day at 100 kPa", 3240.0, TransferRules.PlanetBonusRate(0.0375, 100.0, 1.0) * secondsPerDay, 1e-7);
Close("planet D2O default kg/day at 100 kPa", 43200.0, TransferRules.PlanetBonusRate(0.5, 100.0, 1.0) * secondsPerDay, 1e-7);

Console.WriteLine($"TransferRules: {checks - failures}/{checks} checks passed.");
return failures == 0 ? 0 : 1;
