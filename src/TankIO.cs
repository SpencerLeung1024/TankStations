using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;

namespace TankStations;

// Native-unit tank I/O. Gas amounts are mols; liquid amounts are kg. No item IDs are used.
internal static class TankIO
{
    internal const double R = 0.008314000442624092; // kPa m^3 / (mol K)
    internal const double DefaultTemp = 293.0;
    internal const double FillFraction = 0.999;
    internal const double GasFloorMols = 0.01;
    internal const double KgFloor = 0.01;
    internal const double Epsilon = 0.0001;

    internal static double Available(CondOwner co, ResourceDefinition resource)
    {
        if (co == null || co.bDestroyed || resource == null || !resource.Available || (resource.IsGas && co.GasContainer == null))
        {
            return 0.0;
        }
        return Math.Max(0.0, co.GetCondAmount(resource.Stat));
    }

    internal static double Drainable(CondOwner co, ResourceDefinition resource)
    {
        return Math.Max(0.0, Available(co, resource) - Floor(resource));
    }

    internal static double Floor(ResourceDefinition resource)
    {
        return resource.IsGas ? GasFloorMols : KgFloor;
    }

    internal static bool CanSource(CondOwner co, ResourceDefinition resource, int tier)
    {
        if (co == null || co.bDestroyed || resource == null || tier < resource.MinTier || !resource.Available)
        {
            return false;
        }
        if (resource.IsGas)
        {
            return ValidGasTank(co) && Available(co, resource) > GasFloorMols;
        }
        return co.HasCond(resource.VesselCond) || Available(co, resource) > KgFloor;
    }

    internal static bool CanDestination(CondOwner co, ResourceDefinition resource)
    {
        if (co == null || co.bDestroyed || resource == null || !resource.Available)
        {
            return false;
        }
        if (co.HasCond(resource.VesselCond))
        {
            return !resource.IsGas || ValidGasTank(co);
        }
        // IsVessel01 is the stock generic mixed-gas can marker. Every other IsVessel*
        // condition denotes a dedicated role, including liquid types this mod does not move.
        if (HasSpecificVesselMarker(co))
        {
            return false;
        }
        if (resource.IsGas)
        {
            if (!ValidGasTank(co))
            {
                return false;
            }
            return TransferRules.AcceptGenericGas(Plugin.GenericGasPolicy.Value, Available(co, resource), resource.Pollutant);
        }
        return Available(co, resource) > KgFloor;
    }

    internal static bool ValidGasTank(CondOwner co)
    {
        return co != null && co.GasContainer != null && co.HasCond("IsAirtight") &&
               co.GetCondAmount("StatVolume") > 0.0 && co.GetCondAmount("StatGasPressureMax") > 0.0;
    }

    internal static bool IsRoomCO(CondOwner co)
    {
        return co != null && co.currentRoom != null && ReferenceEquals(co.currentRoom.CO, co);
    }

    private static bool HasSpecificVesselMarker(CondOwner co)
    {
        if (co?.mapConds == null)
        {
            return false;
        }
        foreach (string condition in co.mapConds.Keys)
        {
            if (condition.StartsWith("IsVessel", StringComparison.Ordinal) && condition != "IsVessel01")
            {
                return true;
            }
        }
        return false;
    }

    internal static double Capacity(CondOwner co, ResourceDefinition resource)
    {
        if (co == null || co.bDestroyed || resource == null)
        {
            return 0.0;
        }
        if (!resource.IsGas)
        {
            return Math.Max(0.0, LiquidCapacityKg(co, resource) - Available(co, resource));
        }
        if (!ValidGasTank(co))
        {
            return 0.0;
        }
        double volume = co.GetCondAmount("StatVolume");
        double maxPressure = co.GetCondAmount("StatGasPressureMax");
        double temp = Temperature(co);
        double capacityMols = FillFraction * maxPressure * volume / (R * temp);
        double totalMols = co.GetCondAmount("StatGasMolTotal");
        if (co.GasContainer.mapGasMols1 != null && co.GasContainer.mapGasMols1.TryGetValue("StatGasMolTotal", out double mapped))
        {
            totalMols = mapped;
        }
        return Math.Max(0.0, capacityMols - totalMols);
    }

    internal static double Temperature(CondOwner co)
    {
        double temp = co?.GetCondAmount("StatGasTemp") ?? DefaultTemp;
        return temp > 0.0 ? temp : DefaultTemp;
    }

    private static double LiquidCapacityKg(CondOwner co, ResourceDefinition resource)
    {
        if (resource == ResourceCatalog.Water || resource == ResourceCatalog.WasteWater)
        {
            double integrated = ShipsWaterIntegration.TankCapacity(co);
            if (integrated > 0.0)
            {
                return FillFraction * integrated;
            }
        }
        double volume = co.GetCondAmount("StatVolume");
        return volume > 0.0 ? FillFraction * volume * resource.Density : 0.0;
    }

    internal static double Needed(IEnumerable<CondOwner> destinations, ResourceDefinition resource, bool dump)
    {
        if (dump)
        {
            return 1e12;
        }
        double needed = 0.0;
        HashSet<CondOwner> seen = new HashSet<CondOwner>();
        foreach (CondOwner destination in destinations)
        {
            if (destination != null && seen.Add(destination))
            {
                needed += Capacity(destination, resource);
            }
        }
        return needed;
    }

    internal static double SharedGasHeadroom(IEnumerable<CondOwner> destinations)
    {
        HashSet<CondOwner> seen = new HashSet<CondOwner>();
        double room = 0.0;
        foreach (CondOwner destination in destinations)
        {
            if (destination != null && seen.Add(destination) && ValidGasTank(destination))
            {
                room += Capacity(destination, ResourceCatalog.N2);
            }
        }
        return room;
    }

    internal static double Desired(CondOwner source, ResourceDefinition resource, double sweptLiters)
    {
        if (source == null || resource == null)
        {
            return 0.0;
        }
        if (!resource.IsGas)
        {
            return sweptLiters / 1000.0 * resource.Density;
        }
        double partialPressure = source.GetCondAmount("StatGasPp" + resource.Species);
        if (partialPressure <= 0.0)
        {
            double volume = source.GetCondAmount("StatVolume");
            partialPressure = volume > 0.0 ? Available(source, resource) * R * Temperature(source) / volume : 0.0;
        }
        return sweptLiters / 1000.0 * partialPressure / (R * Temperature(source));
    }

    internal static double Take(CondOwner source, ResourceDefinition resource, double sweptLiters, double cap)
    {
        double available = Drainable(source, resource);
        if (available <= Epsilon || cap <= Epsilon)
        {
            return 0.0;
        }
        double desired = Desired(source, resource, sweptLiters);
        double amount = Math.Min(Math.Min(desired, available), cap);
        if (amount <= Epsilon)
        {
            return 0.0;
        }
        return Remove(source, resource, amount);
    }

    internal static double Remove(CondOwner source, ResourceDefinition resource, double amount)
    {
        amount = Math.Min(Math.Max(0.0, amount), Available(source, resource));
        if (amount <= Epsilon)
        {
            return 0.0;
        }
        if (resource.IsGas)
        {
            source.GasContainer.AddGasMols(resource.Species, -amount);
        }
        else
        {
            source.AddCondAmount(resource.Stat, -amount);
        }
        return amount;
    }

    internal sealed class DestinationTransferException : Exception
    {
        internal DestinationTransferException(CondOwner destination, double added, double remaining, Exception inner)
            : base("Destination transfer failed after " + added.ToString("0.###") + " native units were delivered.", inner)
        {
            Destination = destination;
            Added = added;
            Remaining = remaining;
        }

        internal CondOwner Destination { get; }
        internal double Added { get; }
        internal double Remaining { get; }
    }

    internal static double AddToDestinations(
        IList<CondOwner> destinations,
        ResourceDefinition resource,
        double amount,
        out double remaining,
        Action<CondOwner, Exception> onDestinationError = null)
    {
        double added = 0.0;
        remaining = Math.Max(0.0, amount);
        foreach (CondOwner destination in destinations)
        {
            if (remaining <= Epsilon)
            {
                break;
            }
            double accepted = 0.0;
            double conditionBefore = 0.0;
            double mirrorBefore = 0.0;
            double pendingBefore = 0.0;
            try
            {
                if (destination == null || destination.bDestroyed)
                {
                    continue;
                }
                conditionBefore = destination.GetCondAmount(resource.Stat);
                if (resource.IsGas)
                {
                    mirrorBefore = GasAmount(destination.GasContainer.mapGasMols1, resource.Stat);
                    pendingBefore = GasAmount(destination.GasContainer.mapDGasMols, resource.Stat);
                }
                accepted = Math.Min(Capacity(destination, resource), remaining);
                if (accepted <= Epsilon)
                {
                    continue;
                }
                if (resource.IsGas)
                {
                    destination.GasContainer.AddGasMols(resource.Species, accepted);
                }
                else
                {
                    destination.AddCondAmount(resource.Stat, accepted);
                }
                added += accepted;
                remaining -= accepted;
            }
            catch (Exception ex)
            {
                // AddGasMols mutates its pending delta before Run performs later side effects.
                // Measure all three representations and use the greatest observed increase so a
                // partially completed Run cannot be mistaken for a second copy of the delivery.
                double measured = MeasureDelivery(destination, resource, accepted, conditionBefore, mirrorBefore, pendingBefore);
                added += measured;
                remaining = Math.Max(0.0, remaining - measured);
                onDestinationError?.Invoke(destination, ex);
                throw new DestinationTransferException(destination, added, remaining, ex);
            }
        }
        return added;
    }

    private static double GasAmount(Dictionary<string, double> values, string stat)
    {
        return values != null && values.TryGetValue(stat, out double amount) ? amount : 0.0;
    }

    private static double MeasureDelivery(
        CondOwner destination,
        ResourceDefinition resource,
        double accepted,
        double conditionBefore,
        double mirrorBefore,
        double pendingBefore)
    {
        if (accepted <= Epsilon)
        {
            return 0.0;
        }
        try
        {
            double conditionDelta = destination.GetCondAmount(resource.Stat) - conditionBefore;
            if (!resource.IsGas)
            {
                return TransferRules.MeasuredDelivery(accepted, conditionDelta, 0.0, 0.0);
            }
            double mirrorDelta = GasAmount(destination.GasContainer.mapGasMols1, resource.Stat) - mirrorBefore;
            double pendingDelta = GasAmount(destination.GasContainer.mapDGasMols, resource.Stat) - pendingBefore;
            return TransferRules.MeasuredDelivery(accepted, conditionDelta, mirrorDelta, pendingDelta);
        }
        catch
        {
            // If even measurement fails, do not claim that the remainder is safe to restore.
            // Treat the attempted amount as delivered to avoid duplicating it in the source.
            return accepted;
        }
    }

    internal static void Restore(CondOwner source, ResourceDefinition resource, double amount)
    {
        if (source == null || source.bDestroyed || resource == null || amount <= Epsilon)
        {
            return;
        }
        if (resource.IsGas)
        {
            source.GasContainer.AddGasMols(resource.Species, amount);
        }
        else
        {
            source.AddCondAmount(resource.Stat, amount);
        }
    }
}

// Ship's Water deliberately remains a soft dependency. Its Balance class accounts for
// user-configured capacities; without the mod, the ordinary StatVolume x density rule applies.
internal static class ShipsWaterIntegration
{
    private static readonly TimeSpan AbsentRetryDelay = TimeSpan.FromSeconds(5.0);
    private static bool _discoveryComplete;
    private static DateTime _retryDiscoveryAt;
    private static MethodInfo _capacity;
    private static bool _loggedFailure;

    internal static double DiscoveryMilliseconds { get; private set; }
    internal static long InvocationCount { get; private set; }
    internal static double TotalInvocationMilliseconds { get; private set; }

    internal static double TankCapacity(CondOwner tank)
    {
        if (_capacity == null && !_discoveryComplete && DateTime.UtcNow >= _retryDiscoveryAt)
        {
            Discover();
        }
        MethodInfo capacity = _capacity;
        if (capacity == null)
        {
            return 0.0;
        }
        Stopwatch timer = Stopwatch.StartNew();
        try
        {
            double result = Convert.ToDouble(capacity.Invoke(null, new object[] { tank }));
            if (double.IsNaN(result) || double.IsInfinity(result) || result <= 0.0)
            {
                _capacity = null;
                _discoveryComplete = true;
                Warn("TankCapacity returned a non-finite or nonpositive value; integration disabled");
                return 0.0;
            }
            return result;
        }
        catch (Exception ex)
        {
            // A broken signature or throwing implementation is disabled until restart rather
            // than throwing again on every water-tank capacity query.
            _capacity = null;
            _discoveryComplete = true;
            Warn("invocation failed: " + (ex.InnerException?.Message ?? ex.Message));
            return 0.0;
        }
        finally
        {
            timer.Stop();
            InvocationCount++;
            TotalInvocationMilliseconds += timer.Elapsed.TotalMilliseconds;
        }
    }

    private static void Discover()
    {
        Discover(AppDomain.CurrentDomain.GetAssemblies());
    }

    private static void Discover(IEnumerable<Assembly> assemblies)
    {
        Stopwatch timer = Stopwatch.StartNew();
        try
        {
            List<Assembly> matches = new List<Assembly>();
            foreach (Assembly assembly in assemblies)
            {
                if (assembly.GetName().Name == "ShipsWater")
                {
                    matches.Add(assembly);
                }
            }
            if (matches.Count == 0)
            {
                // Ship's Water may load after the first station tick. Absence is normal for a
                // soft dependency, so retry cheaply without emitting a compatibility warning.
                _retryDiscoveryAt = DateTime.UtcNow + AbsentRetryDelay;
                return;
            }
            _discoveryComplete = true;
            if (matches.Count != 1)
            {
                Warn($"expected one ShipsWater assembly but found {matches.Count}; integration disabled");
                return;
            }
            Type balance = matches[0].GetType("ShipsWater.Balance", false);
            if (balance == null)
            {
                Warn("ShipsWater.Balance is missing; integration disabled");
                return;
            }
            MethodInfo[] methods = balance.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                .Where(method => method.Name == "TankCapacity").ToArray();
            if (methods.Length != 1)
            {
                Warn($"expected one static TankCapacity method but found {methods.Length}; integration disabled");
                return;
            }
            MethodInfo method = methods[0];
            ParameterInfo[] parameters = method.GetParameters();
            if (parameters.Length != 1 || parameters[0].ParameterType != typeof(CondOwner) ||
                (method.ReturnType != typeof(float) && method.ReturnType != typeof(double)))
            {
                Warn("TankCapacity must be static and have the signature float|double TankCapacity(CondOwner); integration disabled");
                return;
            }
            _capacity = method;
        }
        catch (Exception ex)
        {
            _discoveryComplete = true;
            _capacity = null;
            Warn("discovery failed: " + ex.Message);
        }
        finally
        {
            timer.Stop();
            DiscoveryMilliseconds = timer.Elapsed.TotalMilliseconds;
        }
    }

    private static void Warn(string reason)
    {
        if (!_loggedFailure)
        {
            _loggedFailure = true;
            Plugin.Log?.LogWarning("[TankStations] Ship's Water capacity compatibility failure; using StatVolume x density. " + reason);
        }
    }
}
