using HarmonyLib;
using Ostranauts.Ships.AIPilots;
using Ostranauts.Ships.Commands;

namespace TankStations;

// Keep T4 drain victims from despawning. In v1.1, AI fuel-failure paths call the private
// AIShipManager.UnregisterShip(AIShip), while several commands call the protected
// BaseCommand.TryInstantCleanup to backdate IsStale directly. Block both entry points while
// the ShipCO carries IsTankDrainVictim. Clear the cond (or disable the config) to release the
// ship to normal cleanup. Scene teardown is never blocked.
[HarmonyPatch(typeof(AIShipManager), "UnregisterShip", new System.Type[] { typeof(AIShip) })]
internal static class Patch_UnregisterShip
{
    private static bool Prefix(AIShip aiShip)
    {
        try
        {
            Ship ship = aiShip?.Ship;
            if (Plugin.KeepDrainVictims.Value && ship != null && !ship.bDestroyed && ship.ShipCO != null && ship.ShipCO.HasCond(ShallowFuel.VictimCond) && !ShipIsBeingTornDown(ship))
            {
                if (Plugin.VerboseLogging.Value)
                {
                    Plugin.Log.LogInfo($"[TankStations] KeepDrainVictims: blocked UnregisterShip for {ship.strRegID} ({ship.json?.strName}) - ship stays registered and inert.");
                }
                return false; // skip: keep the drained ship registered and inert
            }
        }
        catch (System.Exception ex)
        {
            Plugin.Log.LogError("[TankStations] UnregisterShip prefix failed: " + ex);
        }
        return true;
    }

    // Ship.Destroy() removes the ship from StarSystem.dictShips and only THEN calls
    // UnregisterShip, with bDestroyed still false. If we blocked that unregister, the dead ship
    // stayed in dictAIs; its AIShip.Ship getter later turns the reference into a REAL null
    // (GetShipByRegID miss) and the next GetAIShipByRegID caller NREs - which is what broke
    // quit-to-menu / save loading. So: never block a ship the system no longer tracks.
    private static bool ShipIsBeingTornDown(Ship ship)
    {
        if (CrewSim.system == null)
        {
            return true; // scene teardown
        }
        return CrewSim.system.GetShipByRegID(ship.strRegID) == null;
    }
}

[HarmonyPatch(typeof(BaseCommand), "TryInstantCleanup")]
internal static class Patch_TryInstantCleanup
{
    private static bool Prefix(BaseCommand __instance)
    {
        try
        {
            Ship shipUs = __instance?.ShipUs;
            if (Plugin.KeepDrainVictims.Value && shipUs != null && !shipUs.bDestroyed && shipUs.ShipCO != null && shipUs.ShipCO.HasCond(ShallowFuel.VictimCond))
            {
                if (Plugin.VerboseLogging.Value)
                {
                    Plugin.Log.LogInfo($"[TankStations] KeepDrainVictims: blocked TryInstantCleanup (IsStale backdate) for {shipUs.strRegID} ({shipUs.json?.strName}).");
                }
                return false; // skip: don't backdate IsStale on a drain victim
            }
        }
        catch (System.Exception ex)
        {
            Plugin.Log.LogError("[TankStations] TryInstantCleanup prefix failed: " + ex);
        }
        return true;
    }
}
