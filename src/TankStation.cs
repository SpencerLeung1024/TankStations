using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using Ostranauts.ShipGUIs.Utilities;

namespace TankStations;

// Requirement-driven station scheduler. Sources and destinations are described by resource
// contents/capacity, not item IDs. Ordinary operations share the station's swept-liter budget;
// scoop fuel bonuses have independent kg/s budgets.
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
    private static readonly Dictionary<string, Dictionary<ResourceDefinition, double>> TransferRates = new Dictionary<string, Dictionary<ResourceDefinition, double>>();
    private static readonly Dictionary<string, double> TransferFlows = new Dictionary<string, double>();
    private static bool _dockedHealthy = true;
    private static bool _targetingHealthy = true;
    private static bool _remoteHealthy = true;
    private static bool _scoopHealthy = true;
    private static int _profileStationCount;
    private static int _profileShipScans;
    private static int _profileScannedCOs;

    internal static string ShipTelemetryKey(Ship pumpingShip, Ship target)
    {
        return "ship:" + (pumpingShip?.strRegID ?? "missing") + ":" + (target?.strRegID ?? "missing");
    }

    internal static string PlanetTelemetryKey(Ship pumpingShip, BodyOrbit body)
    {
        return "planet:" + (pumpingShip?.strRegID ?? "missing") + ":" + (body?.strName ?? "missing");
    }

    internal static string SolarTelemetryKey(Ship pumpingShip)
    {
        return "solar:" + (pumpingShip?.strRegID ?? "missing");
    }

    internal static double TransferKgPerSec(string telemetryKey, ResourceDefinition resource)
    {
        return telemetryKey != null && resource != null && TransferRates.TryGetValue(telemetryKey, out Dictionary<ResourceDefinition, double> rates) &&
               rates.TryGetValue(resource, out double rate)
            ? rate
            : 0.0;
    }

    internal static double EffectiveLPerSec(string telemetryKey)
    {
        return telemetryKey != null && TransferFlows.TryGetValue(telemetryKey, out double flow) ? flow : 0.0;
    }

    internal static void Run()
    {
        Stopwatch timer = Stopwatch.StartNew();
        _profileStationCount = 0;
        _profileShipScans = 0;
        _profileScannedCOs = 0;
        long waterCallsBefore = ShipsWaterIntegration.InvocationCount;
        double waterMsBefore = ShipsWaterIntegration.TotalInvocationMilliseconds;
        try
        {
            RunInner();
        }
        finally
        {
            timer.Stop();
            if (Plugin.ProfileLogging.Value)
            {
                Plugin.Log.LogInfo($"[TankStations] Profile: {timer.Elapsed.TotalMilliseconds:0.###} ms real; " +
                                   $"stations={_profileStationCount}; ship scans={_profileShipScans}; returned COs={_profileScannedCOs}; " +
                                   $"Ship's Water discovery={ShipsWaterIntegration.DiscoveryMilliseconds:0.###} ms, " +
                                   $"calls={ShipsWaterIntegration.InvocationCount - waterCallsBefore}, " +
                                   $"invoke={ShipsWaterIntegration.TotalInvocationMilliseconds - waterMsBefore:0.###} ms.");
            }
        }
    }

    private static void RunInner()
    {
        TransferRates.Clear();
        TransferFlows.Clear();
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
        _profileStationCount = stations.Count;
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
        List<CondOwner> dockedTanks = new List<CondOwner>();
        IReadOnlyList<Ship> docked = null;
        bool dockedScanFailed = tier >= 4 && !_dockedHealthy;

        if (tier >= 3 && ship != null && _dockedHealthy)
        {
            try
            {
                docked = ship.GetAllDockedShips();
                if (docked != null)
                {
                    HashSet<Ship> seenShips = new HashSet<Ship>();
                    HashSet<CondOwner> seenTanks = new HashSet<CondOwner>();
                    foreach (Ship other in docked)
                    {
                        if (ValidOtherShip(other, ship) && seenShips.Add(other))
                        {
                            foreach (CondOwner tank in CollectTankCOs(other, includeRCS: true, null))
                            {
                                if (tank != null && seenTanks.Add(tank))
                                {
                                    dockedTanks.Add(tank);
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                dockedScanFailed = true;
                dockedTanks.Clear();
                FeatureFailed("Docked-ship transfer", ref _dockedHealthy, ex);
            }
        }

        List<CondOwner> destinationCOs;
        ScoopTransferSource scoopSource = null;
        string scoopTelemetryKey = null;
        if (reverse)
        {
            // Reverse fills the hopper and docked ships from our own ship. It never fills
            // the local room or any T4 remote/scoop target.
            destinationCOs = new List<CondOwner>(hopper);
            destinationCOs.AddRange(dockedTanks);
            AddCoSources(sources, shipTanks, remoteShipOnly: false);
        }
        else
        {
            destinationCOs = shipTanks;
            AddCoSources(sources, hopper, remoteShipOnly: false);
            AddCoSources(sources, dockedTanks, remoteShipOnly: false, docked: true);

            if (filter && ship != null)
            {
                Room room = station.currentRoom ?? ship.GetRoomAtWorldCoords1(station.tf.position, bAllowDocked: false);
                if (room?.CO?.GasContainer != null)
                {
                    sources.Add(new CoTransferSource(room.CO));
                }
            }

            NavPOI target = null;
            if (tier >= 4 && ship?.objSS != null && _targetingHealthy)
            {
                try
                {
                    target = GUIOrbitDraw.CrossHairTarget;
                }
                catch (Exception ex)
                {
                    FeatureFailed("T4 target selection", ref _targetingHealthy, ex);
                }
            }
            Ship remote = target?.Ship;
            if (remote != null && _remoteHealthy)
            {
                try
                {
                    List<ITransferSource> remoteSources = new List<ITransferSource>();
                    if (ValidOtherShip(remote, ship) && !dockedScanFailed && (docked == null || !docked.Contains(remote)))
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
                                AddCoSources(remoteSources, CollectTankCOs(remote, includeRCS: true, null), remoteShipOnly: true, remoteTarget: remote, flowFactor: factor);
                            }
                            else
                            {
                                ShallowFuel.TemplateInv inventory = ShallowFuel.GetInventory(remote);
                                if (inventory != null)
                                {
                                    remoteSources.Add(new ShallowTransferSource(remote, inventory, factor));
                                }
                            }
                        }
                    }
                    sources.AddRange(remoteSources);
                }
                catch (Exception ex)
                {
                    FeatureFailed("Selected-ship siphoning", ref _remoteHealthy, ex);
                }
            }
            else if (target != null && target.Ship == null && Plugin.EnableFuelScoop.Value && _scoopHealthy)
            {
                try
                {
                    if (target.bodyOrbit != null)
                    {
                        BodyOrbit body = CrewSim.system?.GetBO(target.bodyOrbit.strName) ?? target.bodyOrbit;
                        body.UpdateTime(StarSystem.fEpoch);
                        ship.objSS.UpdateTime(StarSystem.fEpoch);
                        double distanceAU = ship.objSS.GetDistance(body.dXReal, body.dYReal);
                        double distanceKm = distanceAU * CrewSim.KM_PER_AU;
                        double altitude = Math.Max(0.0, distanceKm - body.fRadiusKM);
                        double factor = RangeFactor(altitude);
                        if (factor > 0.0)
                        {
                            // The T4 conduit samples the ground-level atmosphere by design.
                            JsonAtmosphere ground = body.GetAtmosphereAtDistance(body.fRadius);
                            scoopSource = new ScoopTransferSource(ScoopKind.Planet, ground, factor);
                            scoopTelemetryKey = PlanetTelemetryKey(ship, body);
                            sources.Add(scoopSource);
                        }
                    }
                    else if (target.stellarObj == null && TrySolarFalloff(ship, out _, out double solarFactor))
                    {
                        scoopSource = new ScoopTransferSource(ScoopKind.SolarWind, null, solarFactor);
                        scoopTelemetryKey = SolarTelemetryKey(ship);
                        sources.Add(scoopSource);
                    }
                }
                catch (Exception ex)
                {
                    scoopSource = null;
                    scoopTelemetryKey = null;
                    FeatureFailed("Planetary/solar scooping", ref _scoopHealthy, ex);
                }
            }
        }

        Dictionary<ResourceDefinition, IList<CondOwner>> destinations = BuildDestinations(destinationCOs, tier);
        if (reverse && dockedTanks.Count > 0 && _dockedHealthy)
        {
            try
            {
                // Preflight optional destinations before withdrawing anything. A capacity/API
                // failure can therefore fall back to hopper-only transfer in this same tick.
                foreach (ResourceDefinition resource in ResourceCatalog.All)
                {
                    if (!destinations.TryGetValue(resource, out IList<CondOwner> resourceDestinations))
                    {
                        continue;
                    }
                    foreach (CondOwner destination in resourceDestinations)
                    {
                        if (dockedTanks.Contains(destination))
                        {
                            _ = TankIO.Capacity(destination, resource);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                FeatureFailed("Docked-ship destination preflight", ref _dockedHealthy, ex);
                destinationCOs = hopper;
                destinations = BuildDestinations(destinationCOs, tier);
            }
        }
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
            try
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
            catch (Exception ex)
            {
                if (!DisableOptionalSource(source, scoopSource, ex))
                {
                    throw;
                }
            }
        }

        if (operations.Count == 0 && scoopSource == null)
        {
            SetPumping(station, false);
            string message = sources.Count == 0 ? "IDLE: no sources (load tanks or enable Filter Mode)" : "IDLE: sources empty or destinations full";
            LogStatus(station, message, sources.Count);
            return;
        }

        double flowMultiplier = FlowMultiplier(station);
        double litersEach = operations.Count > 0 ? FlowForTier(tier) * flowMultiplier * dtGame / operations.Count : 0.0;
        double sharedGasHeadroom = dump ? 1e12 : TankIO.SharedGasHeadroom(EligibleGasDestinations(destinations));
        Dictionary<ResourceDefinition, double> moved = new Dictionary<ResourceDefinition, double>();
        HashSet<ShallowTransferSource> drainedShallow = new HashSet<ShallowTransferSource>();
        HashSet<Ship> drainedLoadedTargets = new HashSet<Ship>();

        foreach (Operation operation in operations)
        {
            if ((operation.Source.RemoteTarget != null && !_remoteHealthy) || (ReferenceEquals(operation.Source, scoopSource) && !_scoopHealthy) ||
                (IsDockedSource(operation.Source) && !_dockedHealthy))
            {
                continue;
            }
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
            double desired;
            double taken;
            try
            {
                desired = operation.Source.Desired(resource, sweptLiters);
                taken = operation.Source.Take(resource, sweptLiters, cap);
            }
            catch (Exception ex)
            {
                if (DisableOptionalSource(operation.Source, scoopSource, ex))
                {
                    continue;
                }
                throw;
            }
            if (taken <= TankIO.Epsilon)
            {
                continue;
            }
            if (resource.IsGas && !dump)
            {
                sharedGasHeadroom = Math.Max(0.0, sharedGasHeadroom - taken);
            }
            double added;
            double remaining;
            try
            {
                added = TankIO.AddToDestinations(
                    operation.Destinations,
                    resource,
                    taken,
                    out remaining,
                    (destination, ex) => HandleDestinationError(destination, ex, ship, reverse, dockedTanks));
            }
            catch (TankIO.DestinationTransferException ex)
            {
                if (!dump && ex.Remaining > TankIO.Epsilon)
                {
                    if (operation.Source is CoTransferSource coSource)
                    {
                        try
                        {
                            TankIO.Restore(coSource.Co, resource, ex.Remaining);
                        }
                        catch (Exception restoreException)
                        {
                            Plugin.Log.LogError($"[TankStations] Failed to restore {ex.Remaining:0.###} {resource.Unit} to {coSource.DebugName} after a destination failure. {restoreException}");
                        }
                    }
                    else
                    {
                        Plugin.Log.LogError($"[TankStations] {ex.Remaining:0.###} {resource.Unit} could not be restored to non-CO source {operation.Source.DebugName} after a destination failure.");
                    }
                }
                throw;
            }
            need[resource] = Math.Max(0.0, need[resource] - added);
            if (!dump && remaining > 0.01 && Plugin.VerboseLogging.Value)
            {
                Plugin.Log.LogWarning($"[TankStations] {station.strID}: destination capacity changed during {resource.DisplayName} transfer; {remaining:0.###} {resource.Unit} not delivered.");
            }
            // Dump mode measures removal from the source, not delivery; venting still counts as pumping.
            double accounted = dump ? taken : added;
            if (accounted <= TankIO.Epsilon)
            {
                continue;
            }
            double deliveredSweptLiters = TransferRules.DeliveredSweptLiters(sweptLiters, desired, added);
            AddMoved(moved, resource, accounted);
            Ship remoteTarget = operation.Source.RemoteTarget;
            if (remoteTarget != null)
            {
                if (added > TankIO.Epsilon)
                {
                    RecordTransfer(ShipTelemetryKey(ship, remoteTarget), resource, added, deliveredSweptLiters, dtGame);
                }
                if (operation.Source is ShallowTransferSource shallow)
                {
                    drainedShallow.Add(shallow);
                }
                else
                {
                    drainedLoadedTargets.Add(remoteTarget);
                }
            }
            else if (ReferenceEquals(operation.Source, scoopSource) && added > TankIO.Epsilon)
            {
                RecordTransfer(scoopTelemetryKey, resource, added, deliveredSweptLiters, dtGame);
            }
        }

        try
        {
            ProcessScoopBonuses(scoopSource, scoopTelemetryKey, destinations, need, dump, dtGame, moved);
        }
        catch (Exception ex)
        {
            FeatureFailed("Planetary/solar scoop bonus execution", ref _scoopHealthy, ex);
        }
        if (_remoteHealthy)
        {
            try
            {
                TrackDrainedVictims(drainedShallow, drainedLoadedTargets);
            }
            catch (Exception ex)
            {
                FeatureFailed("Drain-victim protection", ref _remoteHealthy, ex);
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

    private static void ProcessScoopBonuses(
        ScoopTransferSource scoop,
        string telemetryKey,
        Dictionary<ResourceDefinition, IList<CondOwner>> destinations,
        Dictionary<ResourceDefinition, double> need,
        bool dump,
        float dtGame,
        Dictionary<ResourceDefinition, double> moved)
    {
        if (scoop == null || !_scoopHealthy)
        {
            return;
        }
        foreach (ResourceDefinition resource in ResourceCatalog.Liquids)
        {
            double rate = scoop.BonusKgPerSec(resource);
            if (rate <= 0.0 || !resource.Available || !destinations.TryGetValue(resource, out IList<CondOwner> destination))
            {
                continue;
            }
            double requested = rate * dtGame;
            double offered = dump ? requested : Math.Min(requested, need[resource]);
            if (offered <= TankIO.Epsilon)
            {
                continue;
            }
            double added = TankIO.AddToDestinations(destination, resource, offered, out _);
            need[resource] = Math.Max(0.0, need[resource] - added);
            double accounted = dump ? offered : added;
            if (accounted > TankIO.Epsilon)
            {
                AddMoved(moved, resource, accounted);
            }
            if (added > TankIO.Epsilon)
            {
                // Independent kg/s bonuses never contribute artificial swept liters.
                RecordTransfer(telemetryKey, resource, added, 0.0, dtGame);
            }
        }
    }

    private static void TrackDrainedVictims(HashSet<ShallowTransferSource> drainedShallow, HashSet<Ship> drainedLoadedTargets)
    {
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
    }

    private static void AddMoved(Dictionary<ResourceDefinition, double> moved, ResourceDefinition resource, double amount)
    {
        moved[resource] = (moved.TryGetValue(resource, out double old) ? old : 0.0) + amount;
    }

    private static void RecordTransfer(string telemetryKey, ResourceDefinition resource, double added, double sweptLiters, double dtGame)
    {
        if (telemetryKey == null || added <= TankIO.Epsilon || dtGame <= 0f)
        {
            return;
        }
        if (!TransferRates.TryGetValue(telemetryKey, out Dictionary<ResourceDefinition, double> rates))
        {
            rates = new Dictionary<ResourceDefinition, double>();
            TransferRates[telemetryKey] = rates;
        }
        rates[resource] = (rates.TryGetValue(resource, out double old) ? old : 0.0) + resource.ToKg(added) / dtGame;
        TransferFlows[telemetryKey] = (TransferFlows.TryGetValue(telemetryKey, out double flow) ? flow : 0.0) + sweptLiters / dtGame;
    }

    private static List<CondOwner> EligibleGasDestinations(Dictionary<ResourceDefinition, IList<CondOwner>> destinations)
    {
        HashSet<CondOwner> seen = new HashSet<CondOwner>();
        List<CondOwner> result = new List<CondOwner>();
        foreach (ResourceDefinition gas in ResourceCatalog.Gases)
        {
            if (!destinations.TryGetValue(gas, out IList<CondOwner> tanks))
            {
                continue;
            }
            foreach (CondOwner tank in tanks)
            {
                if (tank != null && seen.Add(tank))
                {
                    result.Add(tank);
                }
            }
        }
        return result;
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
            HashSet<CondOwner> seen = new HashSet<CondOwner>();
            foreach (CondOwner tank in tanks)
            {
                if (tank != null && seen.Add(tank) && TankIO.CanDestination(tank, resource))
                {
                    destinations.Add(tank);
                }
            }
            result[resource] = destinations;
        }
        return result;
    }

    private static void AddCoSources(List<ITransferSource> sources, IEnumerable<CondOwner> tanks, bool remoteShipOnly, Ship remoteTarget = null, double flowFactor = 1.0, bool docked = false)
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
                sources.Add(new CoTransferSource(tank, remoteShipOnly, remoteTarget, flowFactor, docked));
            }
        }
    }

    private static List<CondOwner> CollectTankCOs(Ship ship, bool includeRCS, CondOwner excludedStation)
    {
        HashSet<CondOwner> unique = new HashSet<CondOwner>();
        List<CondOwner> result = new List<CondOwner>();
        if (includeRCS)
        {
            List<CondOwner> rcsCans = ship.GetRCSCans();
            ProfileScan(rcsCans?.Count ?? 0);
            if (rcsCans != null)
            {
                foreach (CondOwner can in rcsCans)
                {
                    if (ValidTankOnShip(can, ship, excludedStation) && unique.Add(can))
                    {
                        result.Add(can); // RCS cans are prioritized for N2 and are added first.
                    }
                }
            }
        }
        List<CondOwner> all = ship.GetICOs1(null, bSubObjects: true, bAllowDocked: false, bAllowLocked: true);
        ProfileScan(all?.Count ?? 0);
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

    internal static bool TrySolarFalloff(Ship pumpingShip, out double distanceAU, out double factor)
    {
        distanceAU = 0.0;
        factor = 0.0;
        StarSystem system = CrewSim.system;
        ShipSitu situ = pumpingShip?.objSS;
        if (system == null || situ == null)
        {
            return false;
        }
        BodyOrbit sol = system.GetBO("Sol") ?? system.boStar;
        if (sol == null)
        {
            return false;
        }
        sol.UpdateTime(StarSystem.fEpoch);
        situ.UpdateTime(StarSystem.fEpoch);
        distanceAU = situ.GetDistance(sol.dXReal, sol.dYReal);
        if (double.IsNaN(distanceAU) || double.IsInfinity(distanceAU) || distanceAU < 0.0)
        {
            return false;
        }
        factor = TransferRules.InverseSquareFalloff(distanceAU, sol.fRadius);
        return factor > 0.0;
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
        ProfileScan(stations?.Count ?? 0);
        if (stations != null)
        {
            output.AddRange(stations);
        }
    }

    private static void ProfileScan(int returnedCOs)
    {
        _profileShipScans++;
        _profileScannedCOs += returnedCOs;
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

    private static void HandleDestinationError(CondOwner destination, Exception ex, Ship pumpingShip, bool reverse, List<CondOwner> dockedTanks)
    {
        if (reverse && destination != null && destination.ship != pumpingShip && dockedTanks.Contains(destination) && _dockedHealthy)
        {
            // TankIO rethrows immediately after this callback. The current tick stops rather
            // than risking conservation errors; later ticks run without docked destinations.
            FeatureFailed("Docked-ship destination execution", ref _dockedHealthy, ex);
        }
    }

    private static bool IsDockedSource(ITransferSource source)
    {
        return source is CoTransferSource coSource && coSource.Docked;
    }

    private static bool DisableOptionalSource(ITransferSource source, ScoopTransferSource scoop, Exception ex)
    {
        if (IsDockedSource(source))
        {
            FeatureFailed("Docked-ship source execution", ref _dockedHealthy, ex);
            return true;
        }
        if (source.RemoteTarget != null)
        {
            FeatureFailed("Selected-ship source execution", ref _remoteHealthy, ex);
            return true;
        }
        if (ReferenceEquals(source, scoop))
        {
            FeatureFailed("Planetary/solar gas source execution", ref _scoopHealthy, ex);
            return true;
        }
        return false;
    }

    private static void FeatureFailed(string feature, ref bool healthy, Exception ex)
    {
        healthy = false;
        Plugin.Log.LogError($"[TankStations] {feature} failed and is disabled until restart; core hopper/ship transfer continues. {ex}");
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
