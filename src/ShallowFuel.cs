using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace TankStations;

// Fuel model for ships whose item COs are not loaded. Resource identity and units come from
// ResourceCatalog; this class only handles shallow fields, the persistent drain ledger, and
// reconciliation when the real tanks appear.
internal static class ShallowFuel
{
    internal const string VictimCond = "IsTankDrainVictim";
    private const double D2OPerHe3 = 0.667;
    private const double RtaPmax = 41400.0;
    private const double RtaTemp = 293.0;

    internal sealed class TemplateInv
    {
        private readonly Dictionary<ResourceDefinition, double> _kg = new Dictionary<ResourceDefinition, double>();
        private readonly Dictionary<ResourceDefinition, double> _virtualVolume = new Dictionary<ResourceDefinition, double>();

        internal double BakedFusionSec;
        internal double He3Rate;
        internal double D2ORate;
        internal bool N2Exact; // only an explicitly permitted unvisited-derelict estimate may use RCS capacity

        internal double Kg(ResourceDefinition resource)
        {
            return _kg.TryGetValue(resource, out double value) ? value : 0.0;
        }

        internal void AddKg(ResourceDefinition resource, double amount)
        {
            _kg[resource] = Kg(resource) + amount;
        }

        internal void SetKg(ResourceDefinition resource, double amount)
        {
            _kg[resource] = amount;
        }

        internal void SetVirtualVolume(ResourceDefinition resource, double volume)
        {
            _virtualVolume[resource] = volume;
        }

        internal double VirtualVolumeM3(ResourceDefinition resource)
        {
            return _virtualVolume.TryGetValue(resource, out double value) ? value : 0.0;
        }
    }

    private static readonly Dictionary<string, TemplateInv> Cache = new Dictionary<string, TemplateInv>();

    internal static void Invalidate(string regID)
    {
        if (regID != null)
        {
            Cache.Remove(regID);
        }
    }

    internal static double GetLedgerKg(CondOwner shipCO, ResourceDefinition resource)
    {
        return shipCO?.GetCondAmount(resource.LedgerCond) ?? 0.0;
    }

    private static IEnumerable<ResourceDefinition> ReconciliationResources()
    {
        yield return ResourceCatalog.O2; // legacy v0.1 ledger
        foreach (ResourceDefinition resource in ResourceCatalog.ShallowResources)
        {
            yield return resource;
        }
    }

    internal static bool HasAnyLedger(Ship ship)
    {
        if (ship?.ShipCO == null)
        {
            return false;
        }
        foreach (ResourceDefinition resource in ReconciliationResources())
        {
            if (GetLedgerKg(ship.ShipCO, resource) > TankIO.KgFloor)
            {
                return true;
            }
        }
        return false;
    }

    internal static double AvailableKg(Ship target, TemplateInv inventory, ResourceDefinition resource)
    {
        if (target == null || inventory == null || resource == null)
        {
            return 0.0;
        }
        double ledger = GetLedgerKg(target.ShipCO, resource);
        if (resource == ResourceCatalog.N2)
        {
            // RCS max is N2-equivalent capacity and shallow remass is whole-mixture mass.
            // Never inflate a previously visited/saved inventory with those capacity views.
            double template = inventory.N2Exact ? inventory.Kg(resource) : Math.Max(inventory.Kg(resource), target.GetRCSMax());
            return Math.Max(0.0, Math.Min(template - ledger, target.fShallowRCSRemass));
        }
        if (resource == ResourceCatalog.He3 || resource == ResourceCatalog.D2O)
        {
            if (inventory.BakedFusionSec <= 0.0)
            {
                return Math.Max(0.0, inventory.Kg(resource) - ledger); // liquid cargo on a non-torch ship
            }
            double rate = resource == ResourceCatalog.He3 ? inventory.He3Rate : inventory.D2ORate;
            if (rate <= 0.0)
            {
                return 0.0; // a real torch duration exists but its burn accounting is unknown
            }
            return Math.Max(0.0, inventory.Kg(resource) - BurnedSeconds(target, inventory) * rate - ledger);
        }
        return Math.Max(0.0, inventory.Kg(resource) - ledger);
    }

    private static double BurnedSeconds(Ship target, TemplateInv inventory)
    {
        double drainedTorch = target.ShipCO?.GetCondAmount("StatTankDrainTorch") ?? 0.0;
        return Math.Max(0.0, inventory.BakedFusionSec - Math.Max(0.0, target.fShallowFusionRemain) - drainedTorch);
    }

    internal static double RemoveKg(Ship target, TemplateInv inventory, ResourceDefinition resource, double kgWant)
    {
        if (target?.ShipCO == null || inventory == null || kgWant <= 0.0)
        {
            return 0.0;
        }
        double amount = Math.Min(kgWant, AvailableKg(target, inventory, resource));
        if (amount <= TankIO.KgFloor)
        {
            return 0.0;
        }
        if (resource == ResourceCatalog.N2)
        {
            target.fShallowRCSRemass = Math.Max(0.0, target.fShallowRCSRemass - amount);
        }
        target.ShipCO.AddCondAmount(resource.LedgerCond, amount);
        if (resource == ResourceCatalog.He3 || resource == ResourceCatalog.D2O)
        {
            RecomputeFusionSeconds(target, inventory);
        }
        return amount;
    }

    private static void RecomputeFusionSeconds(Ship target, TemplateInv inventory)
    {
        double before = Math.Max(0.0, target.fShallowFusionRemain);
        double after = before;
        if (inventory.He3Rate > 0.0)
        {
            after = Math.Min(after, AvailableKg(target, inventory, ResourceCatalog.He3) / inventory.He3Rate);
        }
        if (inventory.D2ORate > 0.0)
        {
            after = Math.Min(after, AvailableKg(target, inventory, ResourceCatalog.D2O) / inventory.D2ORate);
        }
        after = Math.Max(0.0, after);
        if (after < before)
        {
            target.ShipCO?.AddCondAmount("StatTankDrainTorch", before - after);
            target.fShallowFusionRemain = after;
        }
    }

    internal static bool MaybeMarkVictim(Ship target, TemplateInv inventory)
    {
        if (target?.ShipCO == null || inventory == null || target.ShipCO.HasCond(VictimCond))
        {
            return true;
        }
        bool rcsDead = target.fShallowRCSRemass <= 1.0 && target.GetRCSMax() > 0.0;
        bool torchDead = target.fShallowFusionRemain <= 60.0 && inventory.BakedFusionSec > 0.0;
        if (rcsDead || torchDead)
        {
            target.ShipCO.SetCondAmount(VictimCond, 1.0);
            return true;
        }
        return false;
    }

    internal static TemplateInv GetInventory(Ship target)
    {
        if (target == null)
        {
            return null;
        }
        string regID = target.strRegID;
        if (regID != null && Cache.TryGetValue(regID, out TemplateInv inventory))
        {
            return inventory;
        }
        inventory = BuildInventory(target);
        if (regID != null)
        {
            Cache[regID] = inventory;
        }
        return inventory;
    }

    private static TemplateInv BuildInventory(Ship target)
    {
        TemplateInv inventory = new TemplateInv();
        bool approximateUnvisitedDerelict = target.IsDerelict() && target.fLastVisit == 0.0 && Plugin.SiphonUnvisitedDerelicts.Value;
        inventory.N2Exact = !approximateUnvisitedDerelict;
        JsonShip template = null;
        string templateName = target.json?.strName;
        if (!inventory.N2Exact && !string.IsNullOrEmpty(templateName) && DataHandler.dictShips.TryGetValue(templateName, out JsonShip pristine))
        {
            template = pristine; // estimates are allowed only for genuinely unvisited targets
        }
        template = template ?? target.json;
        if (template == null)
        {
            return inventory;
        }
        inventory.BakedFusionSec = Math.Max(0.0, template.fShallowFusionRemain);
        if (template.aItems != null)
        {
            foreach (JsonItem item in template.aItems)
            {
                if (item?.strName == null)
                {
                    continue;
                }
                foreach (ResourceDefinition resource in ResourceCatalog.ShallowResources)
                {
                    double kg = ReadContentKg(item, resource);
                    if (kg > 0.0)
                    {
                        inventory.AddKg(resource, kg);
                    }
                }
            }
        }

        double he3Kg = inventory.Kg(ResourceCatalog.He3);
        double d2oKg = inventory.Kg(ResourceCatalog.D2O);
        if (inventory.BakedFusionSec > 0.0 && he3Kg > 0.0 && d2oKg > 0.0)
        {
            if (d2oKg / D2OPerHe3 >= he3Kg)
            {
                inventory.He3Rate = he3Kg / inventory.BakedFusionSec;
                inventory.D2ORate = inventory.He3Rate * D2OPerHe3;
            }
            else
            {
                inventory.D2ORate = d2oKg / inventory.BakedFusionSec;
                inventory.He3Rate = inventory.D2ORate / D2OPerHe3;
            }
        }

        foreach (ResourceDefinition resource in ResourceCatalog.ShallowResources)
        {
            if (!resource.IsGas || resource.MolarMass <= 0.0)
            {
                continue;
            }
            double kg = inventory.Kg(resource);
            if (kg > 0.0)
            {
                inventory.SetVirtualVolume(resource, kg / resource.MolarMass * TankIO.R * RtaTemp / RtaPmax);
            }
        }
        double shallowMax = Math.Max(0.0, target.fShallowRCSRemassMax);
        if (!inventory.N2Exact && shallowMax > inventory.Kg(ResourceCatalog.N2))
        {
            inventory.SetKg(ResourceCatalog.N2, shallowMax);
            inventory.SetVirtualVolume(ResourceCatalog.N2, shallowMax / ResourceCatalog.N2.MolarMass * TankIO.R * RtaTemp / RtaPmax);
        }
        return inventory;
    }

    private static double ReadContentKg(JsonItem item, ResourceDefinition resource)
    {
        if (!resource.Available || !DataHandler.dictCOs.TryGetValue(item.strName, out JsonCondOwner definition) || definition?.aStartingConds == null)
        {
            return 0.0;
        }
        double native;
        JsonCondOwnerSave save = null;
        bool hasSave = item.strID != null && DataHandler.dictCOSaves != null &&
                       DataHandler.dictCOSaves.TryGetValue(item.strID, out save) && save?.aConds != null;
        if (hasSave)
        {
            // A saved condition list replaces starting conditions. Missing content means empty,
            // not "restore the definition's full tank"; DEFAULT alone explicitly requests defaults.
            native = FindStat(save.aConds, resource.Stat, definition.aStartingConds);
        }
        else
        {
            native = FindStat(definition.aStartingConds, resource.Stat, null);
        }
        if (native <= TankIO.Floor(resource))
        {
            return 0.0;
        }
        return resource.ToKg(native);
    }

    private static double FindStat(string[] conds, string stat, string[] defaultConds)
    {
        double found = -1.0;
        foreach (string entry in conds)
        {
            if (entry == null)
            {
                continue;
            }
            if (entry == "DEFAULT" && defaultConds != null)
            {
                double fallback = FindStat(defaultConds, stat, null);
                if (fallback >= 0.0)
                {
                    found = found >= 0.0 ? found + fallback : fallback;
                }
                continue;
            }
            double parsed = ParseCond(entry, stat);
            if (parsed >= 0.0)
            {
                found = found >= 0.0 ? found + parsed : parsed;
            }
        }
        return found;
    }

    private static double ParseCond(string entry, string stat)
    {
        if (!entry.StartsWith(stat, StringComparison.Ordinal) || entry.Length <= stat.Length || entry[stat.Length] != '=')
        {
            return -1.0;
        }
        string value = entry.Substring(stat.Length + 1);
        int separator = value.IndexOf('x');
        if (separator < 0 ||
            !double.TryParse(value.Substring(0, separator), NumberStyles.Float, CultureInfo.InvariantCulture, out double coefficient) ||
            !double.TryParse(value.Substring(separator + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out double amount))
        {
            return -1.0;
        }
        return coefficient * amount;
    }

    internal static void ReconcileOnLoad(Ship ship)
    {
        try
        {
            if (ship == null || ship.ShipCO == null || !HasAnyLedger(ship))
            {
                return;
            }
            StringBuilder log = new StringBuilder();
            foreach (ResourceDefinition resource in ReconciliationResources())
            {
                if (!resource.Available)
                {
                    continue;
                }
                double kg = GetLedgerKg(ship.ShipCO, resource);
                if (kg <= TankIO.KgFloor)
                {
                    continue;
                }
                double remaining = SubtractFromRealTanks(ship, resource, resource.FromKg(kg));
                log.Append(' ').Append(resource.DisplayName).Append(' ').Append(kg.ToString("0.##", CultureInfo.InvariantCulture)).Append(" kg");
                if (remaining > TankIO.Epsilon)
                {
                    Plugin.Log.LogInfo($"[TankStations] Reconcile: {ship.strRegID} had {remaining:0.##} {resource.Unit} less {resource.DisplayName} than its ledger (salvage variance).");
                }
                ship.ShipCO.ZeroCondAmount(resource.LedgerCond);
            }
            ship.ShipCO.ZeroCondAmount("StatTankDrainTorch");
            Invalidate(ship.strRegID);
            Plugin.Log.LogInfo($"[TankStations] Reconciled drain ledger on {ship.strRegID}:{log}");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError("[TankStations] ReconcileOnLoad failed: " + ex);
        }
    }

    private static double SubtractFromRealTanks(Ship ship, ResourceDefinition resource, double nativeAmount)
    {
        List<CondOwner> tanks = new List<CondOwner>();
        if (resource == ResourceCatalog.N2)
        {
            foreach (CondOwner can in ship.GetRCSCans())
            {
                if (can != null && can.ship == ship && !tanks.Contains(can))
                {
                    tanks.Add(can);
                }
            }
        }
        List<CondOwner> all = ship.GetICOs1(null, bSubObjects: true, bAllowDocked: false, bAllowLocked: true);
        if (all != null)
        {
            foreach (CondOwner co in all)
            {
                if (co != null && co.HasCond("IsInstalled") && !tanks.Contains(co))
                {
                    tanks.Add(co);
                }
            }
        }
        double remaining = nativeAmount;
        foreach (CondOwner tank in tanks)
        {
            if (remaining <= TankIO.Epsilon)
            {
                break;
            }
            if (tank == null || tank.bDestroyed || TankIO.IsRoomCO(tank) || !TankIO.CanSource(tank, resource, resource.MinTier))
            {
                continue;
            }
            remaining -= TankIO.Remove(tank, resource, Math.Min(remaining, TankIO.Available(tank, resource)));
        }
        return remaining;
    }
}
