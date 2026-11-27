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
        bool remoteShip = false)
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
        /*
        Gas("CO", "CO", "IsVesselCO"),
        Gas("CH4", "CH4", "IsVesselCH4"),
        Gas("NH3", "NH3", "IsVesselNH3"),
        Gas("H2SO4", "H2SO4", "IsVesselH2SO4"),
        Gas("H2", "H2", "IsVesselH2Gas"),
        new ResourceDefinition("H2OVapor", "H2O vapor", ResourcePhase.Gas, "H2O", "StatGasMolH2O", "IsVesselH2OVapor"),
        Gas("He2", "He2", "IsVesselHe2"),
        Gas("Smoke", "Smoke", "IsVesselSmoke")
        */

        // The conundrum (game state as of Ostranauts v1.1, 2026-11-18):
        // loot.json GasPrices
        /*
        "strName" : "GasPrices",
        "aCOs"    : [
            "CH4=1x2.2",
            "CO=1x1.1",
            "CO2=1x1.3",
            "He2=1x4.8",
            "He3=1x7.73",
            "H2=1x2.43",
            "H2O=1x5.6",
            "H2SO4=1x3.1",
            "O2=1x13.2",
            "N2=1x4.10",
            "NH3=1x3.40",
            "Smoke=1x0.40"
        ],
        */
        /*
        CH4: No in-game use. Is not a pollutant. Exists on Titan. Oddly, the entirety of Uranus and Neptune are made of CH4.
        CO: Is a pollutant. Produced from fires in a spaceship.
        CO2: Humans breathe it out. Is a pollutant in high concentrations. Has no other use (you can't convert it back to O2 in Ostranauts). Exists on Venus, Earth, and Mars.
        He2: No one knows what this is. It doesn't exist anywhere. It's not the recirculated helium-4 in ItmCanisterLHe01. That has StatLiqHe=1.0x1304.0.
        He3: Does not exist as a gas. The price, 7.73 USD per unit, is the same as StatSolidHe3=1.0x5216.0 in ItmCanisterLHe02.
        H2: Does not exist as a gas. Despite seemingly referring to light hydrogen (protium), the price, 2.43 USD per unit, is the same as StatLiqD2O=1.0x44722.8 in ItmCanisterLH02. Also Ostranauts has the long-standing quirk of fusion reactors treating the entire mass of D2O, oxygen and all, as fusable deuterium. Pay no attention to how heavy water is cheaper than light water.
        H2O: Does not exist as a gas. Valtora's Ship's Water mod uses 1.5x its price, 8.4 USD per unit, as the price of StatLiqH2O. Not the price of item LiquidWater (150 USD per 1/4 L, or 600 USD per L). In Ostranauts lore water is supposed to be this really valuable and rare good, despite being one of the most abundant compounds in the outer solar system. There's a really funny infinite money loop with Ship's Water where you can continually pull LiquidWater items out of water tanks and sell them, pocketing the difference.
        H2SO4: No in-game use. Is a pollutant. Exists on Venus.
        O2: Humans breathe it in. Exists on Earth and Mars.
        N2: RCS reaction mass and part of ship atmospherics. Exists on Venus, Earth, Mars, and Titan.
        NH3: No in-game use. Is a pollutant. Oddly, the entirety of Jupiter and Saturn are made of NH3.
        Smoke: Is a pollutant. Produced from fires in a spaceship.
        */
        // I want a tank station to fulfill two contradictory roles:
        // 1. Pull species out of available sources to fill specialized tanks on the ship
        // 2. Filter pollutants out of room air
        // CH4, CO, H2SO4, NH3, and Smoke have no designated tank.
        // But! We can't just use unmarked orange cans (ItmCanister01) because some stock ships use those under pumps for general (but breathable) room air when you need to vacuum out part of the ship.
        // We could go with the stock contaminant scrubber (ItmAtmoScrubber02) route which just deletes those species, but that's lame.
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

    private static ResourceDefinition Gas(string id, string displayName, string vesselCond, string destinationCT = null, bool remoteShip = false)
    {
        return new ResourceDefinition(id, displayName, ResourcePhase.Gas, id, "StatGasMol" + id, vesselCond, destinationCT, 0.0, remoteShip);
    }

    private static ResourceDefinition Liquid(string id, string displayName, string stat, string vesselCond, string destinationCT, double density, bool remoteShip = false)
    {
        return new ResourceDefinition(id, displayName, ResourcePhase.Liquid, null, stat, vesselCond, destinationCT, density, remoteShip);
    }
}
