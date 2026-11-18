using System;
using System.Collections.Generic;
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
            if (!ValidGasTank(co))
            {
                return false;
            }
            if (co.HasCond(resource.VesselCond) || Available(co, resource) > GasFloorMols)
            {
                return true;
            }
            return !HasOtherGasMarker(co, resource) && !HasLiquidMarker(co);
        }
        return co.HasCond(resource.VesselCond) || Available(co, resource) > KgFloor;
    }

    internal static bool CanDestination(CondOwner co, ResourceDefinition resource)
    {
        if (!CanSource(co, resource, resource.MinTier))
        {
            return false;
        }
        // A dedicated tank accepts another gas only if that gas is already present. Generic
        // mixed-gas vessels have no specific gas/liquid marker and accept every gas species.
        if (resource.IsGas && !co.HasCond(resource.VesselCond) && Available(co, resource) <= GasFloorMols)
        {
            return !HasOtherGasMarker(co, resource) && !HasLiquidMarker(co);
        }
        return true;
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

    private static bool HasOtherGasMarker(CondOwner co, ResourceDefinition requested)
    {
        foreach (ResourceDefinition gas in ResourceCatalog.Gases)
        {
            if (gas != requested && !string.IsNullOrEmpty(gas.VesselCond) && co.HasCond(gas.VesselCond))
            {
                return true;
            }
        }
        return false;
    }

    private static bool HasLiquidMarker(CondOwner co)
    {
        foreach (ResourceDefinition liquid in ResourceCatalog.Liquids)
        {
            if (!string.IsNullOrEmpty(liquid.VesselCond) && co.HasCond(liquid.VesselCond))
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
        foreach (CondOwner destination in destinations)
        {
            needed += Capacity(destination, resource);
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

    internal static double Take(CondOwner source, ResourceDefinition resource, double sweptLiters, double cap)
    {
        double available = Drainable(source, resource);
        if (available <= Epsilon || cap <= Epsilon)
        {
            return 0.0;
        }
        double desired;
        if (resource.IsGas)
        {
            double partialPressure = source.GetCondAmount("StatGasPp" + resource.Species);
            if (partialPressure <= 0.0)
            {
                double volume = source.GetCondAmount("StatVolume");
                partialPressure = volume > 0.0 ? Available(source, resource) * R * Temperature(source) / volume : 0.0;
            }
            desired = sweptLiters / 1000.0 * partialPressure / (R * Temperature(source));
        }
        else
        {
            desired = sweptLiters / 1000.0 * resource.Density;
        }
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

    internal static double AddToDestinations(IList<CondOwner> destinations, ResourceDefinition resource, double amount, out double remaining)
    {
        double added = 0.0;
        remaining = Math.Max(0.0, amount);
        foreach (CondOwner destination in destinations)
        {
            if (remaining <= Epsilon)
            {
                break;
            }
            if (destination == null || destination.bDestroyed)
            {
                continue;
            }
            double accepted = Math.Min(Capacity(destination, resource), remaining);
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
        return added;
    }
}

// Ship's Water deliberately remains a soft dependency. Its Balance class accounts for
// user-configured capacities; without the mod, the ordinary StatVolume x density rule applies.
internal static class ShipsWaterIntegration
{
    private static bool _resolved;
    private static MethodInfo _capacity;
    private static bool _loggedFailure;

    internal static double TankCapacity(CondOwner tank)
    {
        if (!_resolved)
        {
            _resolved = true;
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.GetName().Name != "ShipsWater")
                {
                    continue;
                }
                Type balance = assembly.GetType("ShipsWater.Balance", false);
                _capacity = balance?.GetMethod("TankCapacity", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                break;
            }
        }
        if (_capacity == null)
        {
            return 0.0;
        }
        try
        {
            return Convert.ToDouble(_capacity.Invoke(null, new object[] { tank }));
        }
        catch (Exception ex)
        {
            if (!_loggedFailure)
            {
                _loggedFailure = true;
                Plugin.Log.LogWarning("[TankStations] Ship's Water capacity integration failed; using StatVolume. " + ex.Message);
            }
            return 0.0;
        }
    }
}
