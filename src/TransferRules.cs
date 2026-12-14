using System;

namespace TankStations;

// Pure policy/math rules kept separate from Unity objects so the offline test runner can
// compile and exercise this exact production source without loading the game.
internal static class TransferRules
{
    internal static bool AcceptGenericGas(string policy, double currentContents, bool pollutant)
    {
        switch (policy)
        {
            case "Current Contents":
                return currentContents > 0.0;
            case "Pollutants":
                return pollutant;
            default:
                return false;
        }
    }

    internal static double PlanetBonusRate(double configuredKgPerSec, double groundKpa, double altitudeFactor)
    {
        if (configuredKgPerSec <= 0.0 || groundKpa <= 0.0 || altitudeFactor <= 0.0)
        {
            return 0.0;
        }
        return configuredKgPerSec * groundKpa / 100.0 * altitudeFactor;
    }

    internal static double MeasuredDelivery(double accepted, double conditionDelta, double mirrorDelta, double pendingDelta)
    {
        if (accepted <= 0.0 || double.IsNaN(accepted))
        {
            return 0.0;
        }
        double measured = Math.Max(NonnegativeFinite(conditionDelta), Math.Max(NonnegativeFinite(mirrorDelta), NonnegativeFinite(pendingDelta)));
        return Math.Min(accepted, measured);
    }

    private static double NonnegativeFinite(double value)
    {
        return double.IsNaN(value) || double.IsInfinity(value) || value <= 0.0 ? 0.0 : value;
    }

    internal static double DeliveredSweptLiters(double requestedSweptLiters, double desiredNative, double addedNative)
    {
        if (requestedSweptLiters <= 0.0 || desiredNative <= 0.0 || addedNative <= 0.0 ||
            double.IsNaN(requestedSweptLiters) || double.IsNaN(desiredNative) || double.IsNaN(addedNative))
        {
            return 0.0;
        }
        return requestedSweptLiters * Math.Min(1.0, addedNative / desiredNative);
    }

    internal static double InverseSquareFalloff(double distanceAU, double minimumAU)
    {
        if (double.IsNaN(distanceAU) || double.IsInfinity(distanceAU) || distanceAU < 0.0)
        {
            return 0.0;
        }
        double effectiveAU = Math.Max(Math.Max(distanceAU, minimumAU), 1e-9);
        double factor = 1.0 / (effectiveAU * effectiveAU);
        return double.IsNaN(factor) || double.IsInfinity(factor) || factor <= 0.0 ? 0.0 : factor;
    }
}
