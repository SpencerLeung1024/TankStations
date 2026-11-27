using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Ostranauts.ShipGUIs.Utilities;

namespace TankStations;

// Requirement-driven station scheduler. Sources and destinations are described by resource
// contents/capacity, not item IDs. Every source/resource pair shares the station's flow budget.
internal static class TankStation
{
    private const string InstalledCT = "TIsTankStationInstalled";
    private const string PoweredCond = "IsPowered";
    private const string SlowCond = "IsSlowModeOn";
    private const string ReverseCond = "IsReverseOn";
    private const string TurboCond = "IsTurboOn";
    private const string TurboMultCond = "IsTurbo";
    private const string DumpCond = "IsTankStationDump";
    private const string FilterCond = "IsTankStationFilter";
    private const string PumpingCond = "IsTankStationPumping";
    private const float MaxCatchupSeconds = 86400f;

    private sealed class Operation
    {
        internal ITransferSource Source;
        internal ResourceDefinition Resource;
        internal IList<CondOwner> Destinations;
    }

    private static double _lastEpoch = -1.0;
    private static readonly Dictionary<string, string> LastStatus = new Dictionary<string, string>();
    private static readonly Dictionary<string, double> RemoteRates = new Dictionary<string, double>();

    internal static double EffectiveLPerSec { get; private set; }
    internal static string RemoteTargetRegID { get; private set; }

    internal static double RemoteKgPerSec(ResourceDefinition resource)
    {
        return RemoteRates.TryGetValue(resource.Id, out double rate) ? rate : 0.0;
    }

    internal static void Run()
    {
        EffectiveLPerSec = 0.0;
        RemoteRates.Clear();
        RemoteTargetRegID = null;
        if (CrewSim.coPlayer == null)
        {
            _lastEpoch = -1.0;
            LastStatus.Clear();
            return;
        }
        CondTrigger installedTrigger = DataHandler.GetCondTrigger(InstalledCT);
        if (installedTrigger == null)
        {
            return;
        }

        List<CondOwner> stations = new List<CondOwner>();
        string playerID = CrewSim.coPlayer.strID;
        List<Ship> loadedShips = CrewSim.GetAllLoadedShips();
        if (loadedShips != null)
        {
            foreach (Ship ship in loadedShips)
            {
                if (ship != null && !ship.bDestroyed && CrewSim.system != null && CrewSim.system.GetShipOwner(ship.strRegID) == playerID)
                {
                    CollectStationsOn(ship, installedTrigger, stations);
                }
            }
        }
        if (stations.Count == 0 && CrewSim.coPlayer.ship != null && !CrewSim.coPlayer.ship.bDestroyed)
        {
            CollectStationsOn(CrewSim.coPlayer.ship, installedTrigger, stations);
        }
        if (stations.Count == 0)
        {
            _lastEpoch = StarSystem.fEpoch;
            return;
        }

        double epoch = StarSystem.fEpoch;
        if (_lastEpoch < 0.0)
        {
            _lastEpoch = epoch;
            return;
        }
        float dt = (float)(epoch - _lastEpoch);
        _lastEpoch = epoch;
        if (dt <= 0f)
        {
            return;
        }
        dt = Math.Min(dt, MaxCatchupSeconds);
        foreach (CondOwner station in stations)
        {
            try
            {
                ProcessOne(station, dt);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[TankStations] tick failed on " + station?.strID + ": " + ex);
            }
        }
    }

    private static void ProcessOne(CondOwner station, float dtGame)
    {
        if (station == null || station.bDestroyed)
        {
            return;
        }
        int tier = TierOf(station);
        if (tier == 0)
        {
            return;
        }
        if (station.GetCondAmount(PoweredCond) <= 0.0)
        {
            SetPumping(station, false);
            LogStatus(station, "IDLE: no power / switched OFF", 0);
            return;
        }

        Ship ship = station.ship;
        bool reverse = station.GetCondAmount(ReverseCond) > 0.0;
        bool dump = station.HasCond(DumpCond);
        bool filter = station.HasCond(FilterCond);
        List<CondOwner> hopper = station.GetCOsSafe(bAllowLocked: false) ?? new List<CondOwner>();
        List<CondOwner> shipTanks = ship == null ? new List<CondOwner>() : CollectTankCOs(ship, includeRCS: true, station);
        List<ITransferSource> sources = new List<ITransferSource>();
        List<CondOwner> destinationCOs;
        ShallowTransferSource shallowSource = null;

        if (reverse)
        {
            destinationCOs = hopper;
            AddCoSources(sources, shipTanks, remoteShipOnly: false);
        }
        else
        {
            destinationCOs = shipTanks;
            AddCoSources(sources, hopper, remoteShipOnly: false);

            if (filter && ship != null)
            {
                Room room = station.currentRoom ?? ship.GetRoomAtWorldCoords1(station.tf.position, bAllowDocked: false);
                if (room?.CO?.GasContainer != null)
                {
                    sources.Add(new CoTransferSource(room.CO));
                }
            }

            IReadOnlyList<Ship> docked = null;
            if (tier >= 3 && ship != null)
            {
                docked = ship.GetAllDockedShips();
                if (docked != null)
                {
                    foreach (Ship other in docked)
                    {
                        if (ValidOtherShip(other, ship))
                        {
                            AddCoSources(sources, CollectTankCOs(other, includeRCS: true, null), remoteShipOnly: false);
                        }
                    }
                }
            }

            if (tier >= 4 && ship?.objSS != null)
            {
                NavPOI target = GUIOrbitDraw.CrossHairTarget;
                Ship remote = target?.Ship;
                if (remote != null && ValidOtherShip(remote, ship) && (docked == null || !docked.Contains(remote)))
                {
                    double distance = ship.objSS.GetRangeTo(remote.objSS) * CrewSim.KM_PER_AU;
                    double factor = RangeFactor(distance);
                    if (factor > 0.0 && !RemoteSiphonBlocked(remote))
                    {
                        if (remote.ShipCO?.HasCond(ShallowFuel.VictimCond) == true)
                        {
                            StopVictim(remote); // marked targets cannot replot between station ticks
                        }
                        if (remote.LoadState >= Ship.Loaded.Edit)
                        {
                            AddCoSources(sources, CollectTankCOs(remote, includeRCS: true, null), remoteShipOnly: true, remoteTarget: remote, flowFactor: factor);
                        }
                        else
                        {
                            ShallowFuel.TemplateInv inventory = ShallowFuel.GetInventory(remote);
                            if (inventory != null)
                            {
                                shallowSource = new ShallowTransferSource(remote, inventory, factor);
                                sources.Add(shallowSource);
                            }
                        }
                    }
                }
                else if (target != null && target.Ship == null && target.bodyOrbit != null && Plugin.EnableFuelScoop.Value)
                {
                    double distanceAU = ship.objSS.GetDistance(target.bodyOrbit.dXReal, target.bodyOrbit.dYReal);
                    double distanceKm = distanceAU * CrewSim.KM_PER_AU;
                    double altitude = Math.Max(0.0, distanceKm - target.bodyOrbit.fRadiusKM);
                    double factor = RangeFactor(altitude);
                    double groundLevelAU = target.bodyOrbit.fRadiusKM / CrewSim.KM_PER_AU;
                    if (factor > 0.0)
                    {
                        sources.Add(new ScoopTransferSource(ScoopKind.Planet, target.bodyOrbit.GetAtmosphereAtDistance(groundLevelAU), factor));
                    }
                }
                else if (target != null && target.Ship == null && target.stellarObj == null && Plugin.EnableFuelScoop.Value)
                {
                    sources.Add(new ScoopTransferSource(ScoopKind.SolarWind, null));
                }
            }
        }

        Dictionary<ResourceDefinition, IList<CondOwner>> destinations = BuildDestinations(destinationCOs, tier);
        Dictionary<ResourceDefinition, double> need = new Dictionary<ResourceDefinition, double>();
        foreach (ResourceDefinition resource in ResourceCatalog.All)
        {
            if (resource.Available && destinations.TryGetValue(resource, out IList<CondOwner> destination))
            {
                need[resource] = TankIO.Needed(destination, resource, dump);
            }
        }

        List<Operation> operations = new List<Operation>();
        foreach (ITransferSource source in sources)
        {
            foreach (ResourceDefinition resource in ResourceCatalog.All)
            {
                if (tier < resource.MinTier || !resource.Available || (source.RemoteShipOnly && !resource.RemoteShip) ||
                    !need.TryGetValue(resource, out double resourceNeed) || resourceNeed <= TankIO.Epsilon ||
                    source.Available(resource) <= TankIO.Floor(resource))
                {
                    continue;
                }
                operations.Add(new Operation { Source = source, Resource = resource, Destinations = destinations[resource] });
            }
        }

        if (operations.Count == 0)
        {
            SetPumping(station, false);
            string message = sources.Count == 0 ? "IDLE: no sources (load tanks or enable Filter Mode)" : "IDLE: sources empty or destinations full";
            LogStatus(station, message, sources.Count);
            return;
        }

        double flowMultiplier = FlowMultiplier(station);
        double litersEach = FlowForTier(tier) * flowMultiplier * dtGame / operations.Count;
        double sharedGasHeadroom = dump ? 1e12 : TankIO.SharedGasHeadroom(destinationCOs);
        Dictionary<ResourceDefinition, double> moved = new Dictionary<ResourceDefinition, double>();
        HashSet<ShallowTransferSource> drainedShallow = new HashSet<ShallowTransferSource>();
        HashSet<Ship> drainedLoadedTargets = new HashSet<Ship>();

        foreach (Operation operation in operations)
        {
            ResourceDefinition resource = operation.Resource;
            double cap = need[resource];
            if (resource.IsGas && !dump)
            {
                cap = Math.Min(cap, sharedGasHeadroom);
            }
            if (cap <= TankIO.Epsilon)
            {
                continue;
            }
            double sweptLiters = litersEach * operation.Source.FlowFactor;
            double taken = operation.Source.Take(resource, sweptLiters, cap);
            if (taken <= TankIO.Epsilon)
            {
                continue;
            }
            if (resource.IsGas && !dump)
            {
                sharedGasHeadroom = Math.Max(0.0, sharedGasHeadroom - taken);
            }
            double added = TankIO.AddToDestinations(operation.Destinations, resource, taken, out double remaining);
            need[resource] = Math.Max(0.0, need[resource] - added);
            if (!dump && remaining > 0.01 && Plugin.VerboseLogging.Value)
            {
                Plugin.Log.LogWarning($"[TankStations] {station.strID}: destination capacity changed during {resource.DisplayName} transfer; {remaining:0.###} {resource.Unit} not delivered.");
            }
            double accounted = dump ? taken : added; // Dump mode is active even when every unit vents.
            if (accounted <= TankIO.Epsilon)
            {
                continue;
            }
            moved[resource] = (moved.TryGetValue(resource, out double old) ? old : 0.0) + accounted;
            Ship remoteTarget = operation.Source.RemoteTarget;
            if (remoteTarget != null)
            {
                RemoteTargetRegID = remoteTarget.strRegID;
                RemoteRates[resource.Id] = RemoteKgPerSec(resource) + resource.ToKg(accounted) / dtGame;
                EffectiveLPerSec += sweptLiters / dtGame;
                if (operation.Source is ShallowTransferSource shallow)
                {
                    drainedShallow.Add(shallow);
                }
                else
                {
                    drainedLoadedTargets.Add(remoteTarget);
                }
            }
        }

        foreach (ShallowTransferSource shallow in drainedShallow)
        {
            if (ShallowFuel.MaybeMarkVictim(shallow.Target, shallow.Inventory))
            {
                StopVictim(shallow.Target);
            }
        }
        foreach (Ship target in drainedLoadedTargets)
        {
            if (MaybeMarkLoadedVictim(target))
            {
                StopVictim(target);
            }
        }

        if (moved.Count == 0)
        {
            SetPumping(station, false);
            LogStatus(station, "IDLE: nothing moved (sources nearly empty or destinations full)", sources.Count);
            return;
        }
        SetPumping(station, true);
        StringBuilder status = new StringBuilder("PUMPING");
        foreach (KeyValuePair<ResourceDefinition, double> entry in moved)
        {
            if (entry.Value > TankIO.Epsilon)
            {
                status.Append($" {entry.Key.DisplayName} +{entry.Value:0.###} {entry.Key.Unit}");
            }
        }
        if (dump)
        {
            status.Append(" (DUMP)");
        }
        if (filter)
        {
            status.Append(" (FILTER)");
        }
        if (reverse)
        {
            status.Append(" (REVERSE)");
        }
        LogStatus(station, status.ToString(), sources.Count);
    }

    private static Dictionary<ResourceDefinition, IList<CondOwner>> BuildDestinations(List<CondOwner> tanks, int tier)
    {
        Dictionary<ResourceDefinition, IList<CondOwner>> result = new Dictionary<ResourceDefinition, IList<CondOwner>>();
        foreach (ResourceDefinition resource in ResourceCatalog.All)
        {
            if (tier < resource.MinTier || !resource.Available)
            {
                continue;
            }
            List<CondOwner> destinations = new List<CondOwner>();
            foreach (CondOwner tank in tanks)
            {
                if (TankIO.CanDestination(tank, resource))
                {
                    destinations.Add(tank);
                }
            }
            result[resource] = destinations;
        }
        return result;
    }

    private static void AddCoSources(List<ITransferSource> sources, IEnumerable<CondOwner> tanks, bool remoteShipOnly, Ship remoteTarget = null, double flowFactor = 1.0)
    {
        HashSet<CondOwner> seen = new HashSet<CondOwner>();
        foreach (ITransferSource existing in sources)
        {
            if (existing is CoTransferSource coSource && coSource.Co != null)
            {
                seen.Add(coSource.Co);
            }
        }
        foreach (CondOwner tank in tanks)
        {
            if (tank != null && !tank.bDestroyed && seen.Add(tank))
            {
                sources.Add(new CoTransferSource(tank, remoteShipOnly, remoteTarget, flowFactor));
            }
        }
    }

    private static List<CondOwner> CollectTankCOs(Ship ship, bool includeRCS, CondOwner excludedStation)
    {
        HashSet<CondOwner> unique = new HashSet<CondOwner>();
        List<CondOwner> result = new List<CondOwner>();
        if (includeRCS)
        {
            foreach (CondOwner can in ship.GetRCSCans())
            {
                if (ValidTankOnShip(can, ship, excludedStation) && unique.Add(can))
                {
                    result.Add(can); // RCS cans are prioritized for N2 and are added first.
                }
            }
        }
        List<CondOwner> all = ship.GetICOs1(null, bSubObjects: true, bAllowDocked: false, bAllowLocked: true);
        if (all != null)
        {
            foreach (CondOwner co in all)
            {
                if (ValidTankOnShip(co, ship, excludedStation) && co.HasCond("IsInstalled") && unique.Add(co))
                {
                    result.Add(co);
                }
            }
        }
        return result;
    }

    private static bool ValidTankOnShip(CondOwner co, Ship ship, CondOwner excludedStation)
    {
        return co != null && !co.bDestroyed && co.ship == ship && !TankIO.IsRoomCO(co) && (excludedStation == null || !IsInside(co, excludedStation));
    }

    private static bool ValidOtherShip(Ship other, Ship ours)
    {
        return other != null && other != ours && !other.bDestroyed && other.objSS != null && !other.IsStation();
    }

    private static double RangeFactor(double distanceKm)
    {
        float full = Plugin.T4FullRangeKm.Value;
        float max = Plugin.T4MaxRangeKm.Value;
        if (distanceKm > max)
        {
            return 0.0;
        }
        return distanceKm <= full ? 1.0 : Math.Min(1.0, full / Math.Max(1.0, distanceKm));
    }

    private static double FlowMultiplier(CondOwner station)
    {
        double multiplier = station.HasCond(TurboCond) ? Math.Max(0.0, station.GetCondAmount(TurboMultCond)) : 1.0;
        return station.HasCond(SlowCond) ? 0.1 : multiplier;
    }

    private static bool MaybeMarkLoadedVictim(Ship target)
    {
        if (target?.ShipCO == null)
        {
            return false;
        }
        if (target.ShipCO.HasCond(ShallowFuel.VictimCond))
        {
            return true;
        }
        bool rcsDead = target.GetRCSMax() > 0.0 && target.GetRCSRemain() <= 1.0;
        bool torchDead = target.bFusionReactorRunning &&
                         (LoadedResourceKg(target, ResourceCatalog.He3) <= TankIO.KgFloor ||
                          LoadedResourceKg(target, ResourceCatalog.D2O) <= TankIO.KgFloor);
        if (!rcsDead && !torchDead)
        {
            return false;
        }
        target.ShipCO.SetCondAmount(ShallowFuel.VictimCond, 1.0);
        return true;
    }

    private static double LoadedResourceKg(Ship target, ResourceDefinition resource)
    {
        double kg = 0.0;
        foreach (CondOwner tank in CollectTankCOs(target, includeRCS: false, null))
        {
            kg += resource.ToKg(TankIO.Available(tank, resource));
        }
        return kg;
    }

    private static void StopVictim(Ship target)
    {
        if (target?.objSS == null)
        {
            return;
        }
        if (target.objSS.HasNavData())
        {
            target.objSS.ResetNavData();
        }
        target.SetThrust(0.0);
        target.objSS.ResetAccelerations();
        if (target.bFusionReactorRunning)
        {
            target.bFusionReactorRunning = false;
        }
    }

    private static int TierOf(CondOwner co)
    {
        if (co.HasCond("IsTankStationT1")) return 1;
        if (co.HasCond("IsTankStationT2")) return 2;
        if (co.HasCond("IsTankStationT3")) return 3;
        if (co.HasCond("IsTankStationT4")) return 4;
        return 0;
    }

    private static float FlowForTier(int tier)
    {
        switch (tier)
        {
            case 1: return Plugin.FlowT1.Value;
            case 2: return Plugin.FlowT2.Value;
            case 3: return Plugin.FlowT3.Value;
            case 4: return Plugin.FlowT4.Value;
            default: return 0f;
        }
    }

    internal static bool RemoteSiphonBlocked(Ship target)
    {
        return !Plugin.SiphonUnvisitedDerelicts.Value && target.IsDerelict() && target.fLastVisit == 0.0;
    }

    private static void CollectStationsOn(Ship ship, CondTrigger trigger, List<CondOwner> output)
    {
        List<CondOwner> stations = ship.GetICOs1(trigger, bSubObjects: false, bAllowDocked: false, bAllowLocked: true);
        if (stations != null)
        {
            output.AddRange(stations);
        }
    }

    private static bool IsInside(CondOwner co, CondOwner container)
    {
        for (CondOwner parent = co.objCOParent; parent != null; parent = parent.objCOParent)
        {
            if (parent == container)
            {
                return true;
            }
        }
        return false;
    }

    private static void SetPumping(CondOwner station, bool pumping)
    {
        bool current = station.HasCond(PumpingCond);
        if (pumping && !current)
        {
            station.SetCondAmount(PumpingCond, 1.0);
        }
        else if (!pumping && current)
        {
            station.ZeroCondAmount(PumpingCond);
        }
    }

    private static void LogStatus(CondOwner station, string text, int sourceCount)
    {
        if (!Plugin.VerboseLogging.Value)
        {
            return;
        }
        string key = text + "|sources=" + sourceCount;
        if (!LastStatus.TryGetValue(station.strID, out string previous) || previous != key)
        {
            LastStatus[station.strID] = key;
            Plugin.Log.LogInfo("[TankStation " + station.strID + "] " + text);
        }
    }
}
