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

    public static ConfigEntry<float> PlanetHe3KgPerSec;

    public static ConfigEntry<float> PlanetD2OKgPerSec;

    public static ConfigEntry<float> SolarHe3KgPerSec;

    public static ConfigEntry<float> SolarD2OKgPerSec;

    public static ConfigEntry<string> GenericGasPolicy;

    public static ConfigEntry<bool> KeepDrainVictims;

    public static ConfigEntry<bool> SiphonUnvisitedDerelicts;

    public static ConfigEntry<bool> NavLabelEnabled;

    public static ConfigEntry<bool> VerboseLogging;

    public static ConfigEntry<bool> ProfileLogging;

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
        DerelictT1Chance = Config.Bind("Salvage", "Derelict Tier 1 Chance", 0.3f, new ConfigDescription("Chance (0-1) that a generated derelict ship contains a loose Tank Station Mk I.", new AcceptableValueRange<float>(0f, 1f)));
        DerelictT2Chance = Config.Bind("Salvage", "Derelict Tier 2 Chance", 0.07f, new ConfigDescription("Chance (0-1) that a generated derelict ship contains a Tank Station Mk II voucher.", new AcceptableValueRange<float>(0f, 1f)));
        HaulerT3Chance = Config.Bind("Salvage", "Hauler Tier 3 Chance", 1f, new ConfigDescription("Chance (0-1) that a generated hauler ship contains a Tank Station Mk III voucher.", new AcceptableValueRange<float>(0f, 1f)));
        PirateT4Chance = Config.Bind("Salvage", "Pirate Tier 4 Chance", 0.05f, new ConfigDescription("Chance (0-1) that a generated Ceres pirate ship contains a Tank Station Mk IV voucher.", new AcceptableValueRange<float>(0f, 1f)));
        T4FullRangeKm = Config.Bind("Balance", "Full Flow Range Km", 50f, new ConfigDescription("Mk IV remote drain runs at full flow out to this range.", new AcceptableValueRange<float>(1f, 1e6f)));
        T4MaxRangeKm = Config.Bind("Balance", "Max Range Km", 500f, new ConfigDescription("Mk IV remote drain stops entirely beyond this range.", new AcceptableValueRange<float>(1f, 1e6f)));
        EnableFuelScoop = Config.Bind("Balance", "Enable Fuel Scoop", true, "Allow a Mk IV to scoop a selected planetary atmosphere or solar wind when empty space is selected. Remote ship siphoning is controlled separately by power and target selection.");
        PlanetHe3KgPerSec = Config.Bind("Scoop", "Planetary Atmosphere He3 kg/s at 100 kPa", 0.0375f, new ConfigDescription("Bonus He3 collection at a ground-level pressure of 100 kPa, before Mk IV altitude falloff. Scales linearly with pressure; independent of Tier 4 Flow L/s, SLOW, and TURBO.", new AcceptableValueRange<float>(0f, 1e6f)));
        PlanetD2OKgPerSec = Config.Bind("Scoop", "Planetary Atmosphere D2O kg/s at 100 kPa", 0.5f, new ConfigDescription("Bonus D2O collection at a ground-level pressure of 100 kPa, before Mk IV altitude falloff. Scales linearly with pressure; independent of Tier 4 Flow L/s, SLOW, and TURBO.", new AcceptableValueRange<float>(0f, 1e6f)));
        SolarHe3KgPerSec = Config.Bind("Scoop", "Solar Wind He3 kg/s at 1 AU", 0.15f, new ConfigDescription("Bonus He3 collection at 1 AU from Sol, with inverse-square distance falloff and no maximum AU range. Independent of Tier 4 Flow L/s, SLOW, and TURBO.", new AcceptableValueRange<float>(0f, 1e6f)));
        SolarD2OKgPerSec = Config.Bind("Scoop", "Solar Wind D2O kg/s at 1 AU", 0.005f, new ConfigDescription("Bonus D2O collection at 1 AU from Sol, with inverse-square distance falloff and no maximum AU range. Independent of Tier 4 Flow L/s, SLOW, and TURBO.", new AcceptableValueRange<float>(0f, 1e6f)));
        GenericGasPolicy = Config.Bind("Plumbing", "Non-specific Gas Container Policy", "Current Contents", new ConfigDescription("Destination policy for pressure vessels with no specific IsVessel role (IsVessel01 is generic). None: never accept gas. Current Contents: accept only gas species already inside. Pollutants: accept only CO, H2SO4, NH3, and Smoke. These policies never destroy gas; Dump Mode remains the explicit venting override.", new AcceptableValueList<string>("None", "Current Contents", "Pollutants")));
        KeepDrainVictims = Config.Bind("Balance", "Keep Drain Victims", true, "Ships drained by a Mk IV are kept alive (blocked from AI fuel-despawn cleanup) so you can board them. Disable to let them despawn normally.");
        SiphonUnvisitedDerelicts = Config.Bind("Balance", "Siphon Unvisited Derelicts", true, "Allow the Mk IV to siphon derelicts you have never boarded. Contents are estimated from the ship template: the random 0-100% post-break-in fill is NOT applied and combat-destroyed tanks are not subtracted, so you may get more fuel than the realized ship would have had. Disable for stricter salvage.");
        NavLabelEnabled = Config.Bind("UI", "Nav Siphon Label", true, "Show ship-siphon, planetary-scoop, and solar-scoop readouts beside the crosshair target when a powered Mk IV is available. Resource rows show actual delivered transfer rates.");
        VerboseLogging = Config.Bind("Debug", "Verbose Logging", true, "Log per-station status changes to the BepInEx log. Safe to turn off once everything is confirmed working.");
        ProfileLogging = Config.Bind("Debug", "Profile Station Ticks", false, "Log real milliseconds, station count, ship scans, and returned CO counts after each station scheduler run. Off by default; enable only while profiling.");
        RegisterPatches();
        KioskStock.Install();
        Log.LogInfo($"{PluginName} {PluginVersion} loaded. T1 {FlowT1.Value} L/s, T2 {FlowT2.Value} L/s, tick every {TickIntervalSeconds.Value}s.");
    }

    private static void RegisterPatches()
    {
        Harmony harmony = new Harmony(PluginGuid);
        Type[] patchClasses =
        {
            typeof(Patch_Ship_InitShip),
            typeof(Patch_UnregisterShip),
            typeof(Patch_TryInstantCleanup),
            typeof(Patch_DrawSystem_NavLabel),
            typeof(Patch_OnDestroy_NavLabel)
        };
        foreach (Type patchClass in patchClasses)
        {
            try
            {
                harmony.CreateClassProcessor(patchClass).Patch();
            }
            catch (Exception ex)
            {
                Log.LogError($"Optional patch {patchClass.Name} failed; other Tank Stations features remain registered. {ex}");
            }
        }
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
