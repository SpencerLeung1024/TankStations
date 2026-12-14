using System;
using System.Collections.Generic;
using System.Reflection;

namespace TankStations;

internal enum ResourcePhase
{
    Gas,
    Liquid
}

// The single resource registry used by hopper, docked, remote, filter, scoop, and UI code.
// Optional mods are represented by their data conds, never by an assembly reference.
internal sealed class ResourceDefinition
{
    private readonly FieldInfo _atmosphereField;

    internal ResourceDefinition(
        string id,
        string displayName,
        ResourcePhase phase,
        string species,
        string stat,
        string vesselCond,
        string destinationCT = null,
        double density = 0.0,
        bool remoteShip = false,
        bool pollutant = false)
    {
        Id = id;
        DisplayName = displayName;
        Phase = phase;
        Species = species;
        Stat = stat;
        VesselCond = vesselCond;
        DestinationCT = destinationCT;
        Density = density;
        RemoteShip = remoteShip;
        Pollutant = pollutant;
        MinTier = phase == ResourcePhase.Gas ? 1 : 2;
        LedgerCond = "StatTankDrain" + id;
        if (phase == ResourcePhase.Gas)
        {
            _atmosphereField = typeof(JsonAtmosphere).GetField("f" + species, BindingFlags.Public | BindingFlags.Instance);
        }
    }

    internal string Id { get; }

    internal string DisplayName { get; }

    internal ResourcePhase Phase { get; }

    internal string Species { get; }

    internal string Stat { get; }

    internal string VesselCond { get; }

    internal string DestinationCT { get; }

    internal string LedgerCond { get; }

    internal double Density { get; }

    internal bool RemoteShip { get; }

    internal bool Pollutant { get; }

    internal int MinTier { get; }

    internal string Unit => Phase == ResourcePhase.Gas ? "mol" : "kg";

    internal bool IsGas => Phase == ResourcePhase.Gas;

    internal double MolarMass => IsGas ? GasContainer.GetGasMass(Species, 1.0) : 0.0;

    internal bool Available => DataHandler.GetCond(Stat) != null;

    internal double ToKg(double nativeAmount)
    {
        return IsGas ? nativeAmount * MolarMass : nativeAmount;
    }

    internal double FromKg(double kg)
    {
        double molarMass = MolarMass;
        return IsGas && molarMass > 0.0 ? kg / molarMass : kg;
    }

    internal double AtmosphereKpa(JsonAtmosphere atmosphere)
    {
        if (atmosphere == null || _atmosphereField == null)
        {
            return 0.0;
        }
        return Convert.ToDouble(_atmosphereField.GetValue(atmosphere));
    }
}

internal static class ResourceCatalog
{
    internal static readonly ResourceDefinition O2 = Gas("O2", "O2", "IsVesselO2", "TIsRTAO2Installed");
    internal static readonly ResourceDefinition N2 = Gas("N2", "N2", "IsVesselN2", "TIsRTAN2Installed", remoteShip: true);
    internal static readonly ResourceDefinition CO2 = Gas("CO2", "CO2", "IsVesselCO2", "TIsRTACO2Installed");
    internal static readonly ResourceDefinition He3 = Liquid("He3", "He3", "StatSolidHe3", "IsVesselHe3", "TIsCanisterLHe02Installed", GUIStationRefuel.DENSITY_HE3, remoteShip: true);
    internal static readonly ResourceDefinition D2O = Liquid("D2O", "D2O", "StatLiqD2O", "IsVesselH2", "TIsCanisterLH02Installed", GUIStationRefuel.DENSITY_D2O, remoteShip: true);
    internal static readonly ResourceDefinition Water = Liquid("H2O", "H2O", "StatLiqH2O", "IsVesselWater", "TIsWaterVesselInstalled", 1000.0);
    internal static readonly ResourceDefinition WasteWater = Liquid("H2OWaste", "waste H2O", "StatLiqH2OWaste", "IsVesselWasteWater", "TIsWasteVesselInstalled", 1000.0);

    internal static readonly List<ResourceDefinition> Gases = new List<ResourceDefinition>
    {
        O2,
        N2,
        CO2,
        Gas("CO", "CO", "IsVesselCO", pollutant: true),
        Gas("H2SO4", "H2SO4", "IsVesselH2SO4", pollutant: true),
        Gas("NH3", "NH3", "IsVesselNH3", pollutant: true),
        Gas("Smoke", "Smoke", "IsVesselSmoke", pollutant: true)
    };

    internal static readonly List<ResourceDefinition> Liquids = new List<ResourceDefinition>
    {
        He3,
        D2O,
        Water,
        WasteWater
    };

    internal static readonly List<ResourceDefinition> All = BuildAll();
    internal static readonly List<ResourceDefinition> ShallowResources = All.FindAll(r => r.RemoteShip);

    private static List<ResourceDefinition> BuildAll()
    {
        List<ResourceDefinition> all = new List<ResourceDefinition>(Gases);
        all.AddRange(Liquids);
        return all;
    }

    private static ResourceDefinition Gas(string id, string displayName, string vesselCond, string destinationCT = null, bool remoteShip = false, bool pollutant = false)
    {
        return new ResourceDefinition(id, displayName, ResourcePhase.Gas, id, "StatGasMol" + id, vesselCond, destinationCT, 0.0, remoteShip, pollutant);
    }

    private static ResourceDefinition Liquid(string id, string displayName, string stat, string vesselCond, string destinationCT, double density, bool remoteShip = false)
    {
        return new ResourceDefinition(id, displayName, ResourcePhase.Liquid, null, stat, vesselCond, destinationCT, density, remoteShip);
    }
}
