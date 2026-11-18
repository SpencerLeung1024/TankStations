using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace TankStations;

// Allows finetuning of tank station gameplay through the BepInEx configuration manager in-game

[BepInPlugin("com.ostranauts.tankstations", "Tank Stations", "0.2.0")]
public class Plugin : BaseUnityPlugin
{
    public const string PluginGuid = "com.ostranauts.tankstations";

    public const string PluginName = "Tank Stations";

    public const string PluginVersion = "0.2.0";

    public static ManualLogSource Log;

    public static ConfigEntry<float> FlowT1;

    public static ConfigEntry<float> FlowT2;

    public static ConfigEntry<float> FlowT3;

    public static ConfigEntry<float> FlowT4;

    public static ConfigEntry<float> TickIntervalSeconds;

    public static ConfigEntry<float> KioskT2Chance;

    public static ConfigEntry<float> DerelictT1Chance;

    public static ConfigEntry<float> DerelictT2Chance;

    public static ConfigEntry<float> HaulerT3Chance;

    public static ConfigEntry<float> PirateT4Chance;

    public static ConfigEntry<float> T4FullRangeKm;

    public static ConfigEntry<float> T4MaxRangeKm;

    public static ConfigEntry<bool> EnableFuelScoop;

    public static ConfigEntry<float> PlanetD2OShare;

    public static ConfigEntry<float> SolarHe3Share;

    public static ConfigEntry<float> PlanetScoopMultiplier;

    public static ConfigEntry<float> SolarScoopMultiplier;

    public static ConfigEntry<bool> KeepDrainVictims;

    public static ConfigEntry<bool> SiphonUnvisitedDerelicts;

    public static ConfigEntry<bool> NavLabelEnabled;

    public static ConfigEntry<bool> VerboseLogging;

    private float _timer;

    private void Awake()
    {
        Log = Logger;
        FlowT1 = Config.Bind("Balance", "Tier 1 Flow L/s", 5f, new ConfigDescription("Mk I transfer rate in swept source liters per game-second.", new AcceptableValueRange<float>(1e-3f, 1e6f)));
        FlowT2 = Config.Bind("Balance", "Tier 2 Flow L/s", 100f, new ConfigDescription("Mk II transfer rate in swept source liters per game-second.", new AcceptableValueRange<float>(1e-3f, 1e6f)));
        FlowT3 = Config.Bind("Balance", "Tier 3 Flow L/s", 200f, new ConfigDescription("Mk III transfer rate in swept source liters per game-second.", new AcceptableValueRange<float>(1e-3f, 1e6f)));
        FlowT4 = Config.Bind("Balance", "Tier 4 Flow L/s", 300f, new ConfigDescription("Mk IV transfer rate in swept source liters per game-second.", new AcceptableValueRange<float>(1e-3f, 1e6f)));
        TickIntervalSeconds = Config.Bind("Plumbing", "Tick Seconds", 2f, new ConfigDescription("How often (in real seconds) stations pump.", new AcceptableValueRange<float>(0.5f, 30f)));
        KioskT2Chance = Config.Bind("Kiosk", "Tier 2 Stock Chance", 0.3f, new ConfigDescription("Chance (0-1) that a supplies kiosk restock includes a Tank Station Mk II. Mk I is always stocked.", new AcceptableValueRange<float>(0f, 1f)));
        DerelictT1Chance = Config.Bind("Salvage", "Derelict Tier 1 Chance", 0.3f, new ConfigDescription("Chance (0-1) that a generated derelict ship has a Tank Station Mk I installed.", new AcceptableValueRange<float>(0f, 1f)));
        DerelictT2Chance = Config.Bind("Salvage", "Derelict Tier 2 Chance", 0.07f, new ConfigDescription("Chance (0-1) that a generated derelict ship has a Tank Station Mk II installed.", new AcceptableValueRange<float>(0f, 1f)));
        HaulerT3Chance = Config.Bind("Salvage", "Hauler Tier 3 Chance", 1f, new ConfigDescription("Chance (0-1) that a generated hauler ship has a Tank Station Mk III installed.", new AcceptableValueRange<float>(0f, 1f)));
        PirateT4Chance = Config.Bind("Salvage", "Pirate Tier 4 Chance", 0.05f, new ConfigDescription("Chance (0-1) that a generated Ceres pirate ship has a Tank Station Mk IV installed.", new AcceptableValueRange<float>(0f, 1f)));
        T4FullRangeKm = Config.Bind("Balance", "Full Flow Range Km", 50f, new ConfigDescription("Mk IV remote drain runs at full flow out to this range.", new AcceptableValueRange<float>(1f, 1e6f)));
        T4MaxRangeKm = Config.Bind("Balance", "Max Range Km", 500f, new ConfigDescription("Mk IV remote drain stops entirely beyond this range.", new AcceptableValueRange<float>(1f, 1e6f)));
        EnableFuelScoop = Config.Bind("Balance", "Enable Fuel Scoop", true, "Allow a Mk IV to scoop a selected planetary atmosphere or solar wind when empty space is selected. Remote ship siphoning is controlled separately by power and target selection.");
        PlanetD2OShare = Config.Bind("Balance", "Planetary D2O Share", 0.8f, new ConfigDescription("Fraction of Mk IV planetary liquid scoop flow allocated to D2O. Atmospheric gases are also collected at their actual partial pressures.", new AcceptableValueRange<float>(0f, 1f)));
        SolarHe3Share = Config.Bind("Balance", "Solar Wind He3 Share", 0.8f, new ConfigDescription("Fraction of Mk IV solar-wind scoop flow allocated to He3.", new AcceptableValueRange<float>(0f, 1f)));
        PlanetScoopMultiplier = Config.Bind("Balance", "Planetary Scoop Multiplier", 1f, new ConfigDescription("Multiplier for all Mk IV planetary atmosphere and D2O scooping.", new AcceptableValueRange<float>(0f, 100f)));
        SolarScoopMultiplier = Config.Bind("Balance", "Solar Scoop Multiplier", 1f, new ConfigDescription("Multiplier for Mk IV solar-wind He3 scooping.", new AcceptableValueRange<float>(0f, 100f)));
        KeepDrainVictims = Config.Bind("Balance", "Keep Drain Victims", true, "Ships drained by a Mk IV are kept alive (blocked from AI fuel-despawn cleanup) so you can board them. Disable to let them despawn normally.");
        SiphonUnvisitedDerelicts = Config.Bind("Balance", "Siphon Unvisited Derelicts", true, "Allow the Mk IV to siphon derelicts you have never boarded. Contents are estimated from the ship template: the random 0-100% post-break-in fill is NOT applied and combat-destroyed tanks are not subtracted, so you may get more fuel than the realized ship would have had. Disable for stricter salvage.");
        NavLabelEnabled = Config.Bind("UI", "Nav Siphon Label", true, "Show a readout beside the crosshair target on the nav map when a powered Mk IV could siphon it (remaining kg and current drain rate).");
        VerboseLogging = Config.Bind("Debug", "Verbose Logging", true, "Log per-station status changes to the BepInEx log. Safe to turn off once everything is confirmed working.");
        Harmony.CreateAndPatchAll(typeof(Plugin).Assembly, PluginGuid);
        KioskStock.Install();
        Log.LogInfo($"{PluginName} {PluginVersion} loaded. T1 {FlowT1.Value} L/s, T2 {FlowT2.Value} L/s, tick every {TickIntervalSeconds.Value}s.");
    }

    private void Update()
    {
        _timer -= Time.deltaTime;
        if (_timer > 0f)
        {
            return;
        }
        _timer = TickIntervalSeconds.Value;
        try
        {
            TankStation.Run();
        }
        catch (Exception ex)
        {
            Log.LogError("Tank station tick failed: " + ex);
        }
    }
}
