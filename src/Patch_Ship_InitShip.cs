using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TankStations;

// Acquisition spawns (derelict T1, T2-T4 vouchers on derelicts/haulers/pirates) and
// reconciliation of the T4 drain ledger when a drained ship loads for real.
//
// Spawn approach adapted from Testudo Safe Pump's Patch_Ship_InitShip: Postfix on Ship.InitShip,
// Permission granted by Valtora, 2026-08-08
// gated on aRooms.Count > 0 (only Edit+ loads have real items), deterministic FNV-1a rolls keyed
// on regID so results are savescum-proof and stable across visits, native item-fit scan for placement.
//
// Ship identity at full-load time:
// - derelicts: ship.IsDerelict() (DMGStatus == Damage.Derelict), as Testudo.
// - haulers:   registered owner ends in "Hauler" (covers "<station>Hauler" tug pilots and
//              "<station>CargoHauler" cargo pilots). The owner check keeps bought/claimed player
//              ships from qualifying.
// - pirates:   owner == "BeltPirates" (Ceres only).
// GetShipOwner is StarSystem.dictShipOwners, which is serialized - it survives save/load.
[HarmonyPatch(typeof(Ship), "InitShip")]
[HarmonyAfter("com.ostranauts.shipswater")]
internal static class Patch_Ship_InitShip
{
    private const float MaxWearFraction = 0.8f;

    private const string SeededCond = "IsTankStationSeeded"; // ShipCO marker: anti-farm on re-dock

    private static readonly HashSet<string> _logged = new HashSet<string>();

    private static void Postfix(Ship __instance)
    {
        try
        {
            if (__instance == null)
            {
                return;
            }
            ShallowFuel.Invalidate(__instance.strRegID);
            if (__instance.aRooms == null || __instance.aRooms.Count == 0)
            {
                return; // shallow loads have no items; nothing to spawn into or reconcile
            }
            ShallowFuel.ReconcileOnLoad(__instance);
            ApplyStationMigrations(__instance);
            if (IsPlayerInvolved(__instance))
            {
                return;
            }
            string strRegID = __instance.strRegID;
            if (string.IsNullOrEmpty(strRegID) || __instance.ShipCO == null || __instance.ShipCO.HasCond(SeededCond))
            {
                return;
            }
            if (__instance.IsDerelict())
            {
                // Rarer tier rolls first; a ship gets at most one station.
                if (!TrySpawn(__instance, strRegID, "|tankstationT2", Plugin.DerelictT2Chance.Value, "ItmTankStationT2Voucher", 1))
                {
                    TrySpawn(__instance, strRegID, "|tankstationT1", Plugin.DerelictT1Chance.Value, "ItmTankStationT1Loose", 1);
                }
            }
            else
            {
                string owner = CrewSim.system?.GetShipOwner(strRegID);
                string template = __instance.json?.strName;
                if (Plugin.VerboseLogging.Value)
                {
                    Plugin.Log.LogDebug($"[TankStations] InitShip: {strRegID} owner={owner} template={template}");
                }
                if (!string.IsNullOrEmpty(owner))
                {
                    if (owner.EndsWith("Hauler"))
                    {
                        TrySpawn(__instance, strRegID, "|tankstationT3", Plugin.HaulerT3Chance.Value, "ItmTankStationT3Voucher", 1);
                    }
                    else if (owner == "BeltPirates")
                    {
                        TrySpawn(__instance, strRegID, "|tankstationT4", Plugin.PirateT4Chance.Value, "ItmTankStationT4Voucher", 1);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError("[TankStations] InitShip spawn/reconcile failed: " + ex);
        }
    }

    private static void ApplyStationMigrations(Ship ship)
    {
        CondTrigger installed = DataHandler.GetCondTrigger("TIsTankStationInstalled");
        if (installed == null)
        {
            return;
        }
        List<CondOwner> stations = ship.GetICOs1(installed, bSubObjects: false, bAllowDocked: false, bAllowLocked: true);
        if (stations == null)
        {
            return;
        }
        foreach (CondOwner station in stations)
        {
            // -> v0.2: Fixes bug with installed tank stations where they could be picked up with the inventory UI open
            station?.SetCondAmount("IsHiddenInv", 1.0);
        }
    }

    private static bool TrySpawn(Ship ship, string regID, string salt, float chance, string itemName, int size)
    {
        uint num = Fnv1a(regID + salt);
        double num2 = num / 4294967295.0;
        if (num2 >= (double)chance)
        {
            Verbose(regID + salt, $"Spawn check: {regID} rolled {num2:F3} vs chance {chance:F2} - no {itemName}.");
            return false;
        }
        if (ShipHasCond(ship, "IsTankStation") || ShipHasCond(ship, "IsTankStationVoucher"))
        {
            Verbose(regID + salt, "Spawn check: " + regID + " already has a tank station.");
            return false;
        }
        // Native loot placement fits the actual item; TIsLootSpawnOK only filters nearby COs.
        CondOwner condOwner = DataHandler.GetCondOwner(itemName, null, null, bLoot: false);
        if (condOwner == null)
        {
            Plugin.Log.LogError("[TankStations] Spawn: could not create " + itemName + ".");
            return false;
        }
        bool placed = false;
        try
        {
            if (condOwner.tf == null || condOwner.Item == null)
            {
                Plugin.Log.LogError("[TankStations] Spawn: created " + itemName + " without a native item to fit.");
                return false;
            }
            System.Random random = new System.Random((int)num);
            PlacementStats stats = new PlacementStats();
            Tile tile = FindSpot(ship, random, condOwner, size, stats);
            if (tile == null || tile.tf == null)
            {
                Verbose(regID + salt, "Spawn check: " + regID + " won the " + itemName + " roll but found no native fit (" + stats + ").");
                return false;
            }
            if (Spawn(ship, condOwner, tile, size, random) == null)
            {
                return false;
            }
            placed = true;
            ship.ShipCO?.SetCondAmount(SeededCond, 1.0);
            Plugin.Log.LogInfo("[TankStations] Spawn: placed " + itemName + " on " + regID + ".");
            return true;
        }
        finally
        {
            if (!placed && !condOwner.bDestroyed)
            {
                condOwner.RemoveFromCurrentHome(bForce: true);
                condOwner.Destroy();
            }
        }
    }

    private static CondOwner Spawn(Ship ship, CondOwner condOwner, Tile anchor, int size, System.Random rng)
    {
        if (condOwner == null)
        {
            return null;
        }
        if (condOwner.tf != null && anchor != null && anchor.tf != null)
        {
            condOwner.tf.position = GetSpawnPosition(condOwner, anchor, size);
        }
        ship.AddCO(condOwner, bTiles: true);
        ApplyWear(condOwner, rng);
        return condOwner;
    }

    private static void ApplyWear(CondOwner co, System.Random rng)
    {
        if (co == null)
        {
            return;
        }
        float num = (float)co.GetCondAmount("StatDamageMax");
        if (!(num <= 0f))
        {
            float num2 = (float)(rng.NextDouble() * (double)MaxWearFraction * (double)num);
            if (num2 > 0f)
            {
                co.AddCondAmount("StatDamage", num2);
            }
        }
    }

    private static void Verbose(string key, string message)
    {
        if (Plugin.VerboseLogging.Value && _logged.Add(key))
        {
            Plugin.Log.LogInfo("[TankStations] " + message);
        }
    }

    private static uint Fnv1a(string s)
    {
        uint num = 2166136261u;
        for (int i = 0; i < s.Length; i++)
        {
            num ^= s[i];
            num *= 16777619;
        }
        return num;
    }

    private static bool IsPlayerInvolved(Ship ship)
    {
        CondOwner selectedCrew = CrewSim.GetSelectedCrew();
        if (selectedCrew != null && selectedCrew.ship == ship)
        {
            return true; // the ship the player is currently on
        }
        string text = CrewSim.system?.GetShipOwner(ship.strRegID);
        return text != null && CrewSim.coPlayer != null && text == CrewSim.coPlayer.strID; // player-owned
    }

    private static bool ShipHasCond(Ship ship, string cond)
    {
        foreach (Room aRoom in ship.aRooms)
        {
            if (aRoom == null || aRoom.aCos == null)
            {
                continue;
            }
            foreach (CondOwner aCo in aRoom.aCos)
            {
                if (aCo != null && aCo.HasCond(cond))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private static Tile FindSpot(Ship ship, System.Random rng, CondOwner condOwner, int size, PlacementStats stats)
    {
        condOwner.Item.ResetTransforms(condOwner.tf.position.x, condOwner.tf.position.y);
        List<Room> list = new List<Room>();
        foreach (Room aRoom in ship.aRooms)
        {
            if (aRoom != null && !aRoom.Void && aRoom.aTiles != null && aRoom.aTiles.Count > 0)
            {
                list.Add(aRoom);
            }
        }
        Shuffle(list, rng);
        foreach (Room item in list)
        {
            List<Tile> list2 = new List<Tile>();
            List<Tile> list3 = new List<Tile>();
            foreach (Tile aTile in item.aTiles)
            {
                stats.Candidates++;
                bool nearPortal = aTile != null && aTile.tf != null && NearPortal(ship, aTile, size);
                if (nearPortal)
                {
                    stats.NearPortalPreference++;
                }
                if (!NativeFits(ship, condOwner, aTile, size, stats))
                {
                    stats.RecordRejection(aTile);
                    continue;
                }
                list3.Add(aTile);
                if (!nearPortal)
                {
                    list2.Add(aTile);
                }
            }
            List<Tile> list4 = ((list2.Count > 0) ? list2 : list3);
            if (list4.Count > 0)
            {
                return list4[rng.Next(list4.Count)];
            }
        }
        return null;
    }

    private static bool NativeFits(Ship ship, CondOwner condOwner, Tile tile, int size, PlacementStats stats)
    {
        if (tile == null || tile.tf == null)
        {
            return false;
        }
        if (condOwner.Item.CheckFit(GetSpawnPosition(condOwner, tile, size), ship))
        {
            return true;
        }
        stats.NativeFitRejected++;
        return false;
    }

    private static Vector3 GetSpawnPosition(CondOwner condOwner, Tile anchor, int size)
    {
        FootprintBounds(size, out var lo, out var hi);
        float num = (float)(lo + hi) / 2f;
        return new Vector3(anchor.tf.position.x + num, anchor.tf.position.y + num, condOwner.tf.position.z);
    }

    private static void FootprintBounds(int size, out int lo, out int hi)
    {
        if (size % 2 == 1)
        {
            lo = -(size / 2);
            hi = size / 2;
        }
        else
        {
            lo = -(size / 2);
            hi = size / 2 - 1;
        }
    }

    private sealed class PlacementStats
    {
        public int Candidates;
        public int NoFloor;
        public int UnsealedFloor;
        public int Obstruction;
        public int Fixture;
        public int ItemTile;
        public int WallOrPortal;
        public int NearPortalPreference;
        public int NativeFitRejected;

        public void RecordRejection(Tile tile)
        {
            CondOwner coProps = tile?.coProps;
            if (coProps == null || !coProps.HasCond("IsFloor"))
            {
                NoFloor++;
            }
            else if (!coProps.HasCond("IsFloorSealed"))
            {
                UnsealedFloor++;
            }
            if (coProps != null)
            {
                if (coProps.HasCond("IsObstruction"))
                {
                    Obstruction++;
                }
                if (coProps.HasCond("IsFixture"))
                {
                    Fixture++;
                }
                if (coProps.HasCond("IsItemTile"))
                {
                    ItemTile++;
                }
            }
            if (tile != null && (tile.IsWall || tile.IsPortal))
            {
                WallOrPortal++;
            }
        }

        public override string ToString()
        {
            return $"candidates={Candidates}, noFloor={NoFloor}, unsealedFloor={UnsealedFloor}, obstruction={Obstruction}, fixture={Fixture}, IsItemTile={ItemTile}, wall/portal={WallOrPortal}, nearPortalPreference={NearPortalPreference}, nativeFitRejected={NativeFitRejected}";
        }
    }

    private static bool NearPortal(Ship ship, Tile tile, int size)
    {
        int reach = size / 2 + 1;
        foreach (Tile item in OrthoNeighbors(ship, tile, reach))
        {
            if (item != null && item.IsPortal)
            {
                return true;
            }
        }
        return false;
    }

    private static IEnumerable<Tile> OrthoNeighbors(Ship ship, Tile tile, int reach)
    {
        float x = tile.tf.position.x;
        float y = tile.tf.position.y;
        yield return ship.GetTileAtWorldCoords1(x + (float)reach, y, bAllowDocked: false);
        yield return ship.GetTileAtWorldCoords1(x - (float)reach, y, bAllowDocked: false);
        yield return ship.GetTileAtWorldCoords1(x, y + (float)reach, bAllowDocked: false);
        yield return ship.GetTileAtWorldCoords1(x, y - (float)reach, bAllowDocked: false);
    }

    private static void Shuffle<T>(List<T> list, System.Random rng)
    {
        for (int num = list.Count - 1; num > 0; num--)
        {
            int index = rng.Next(num + 1);
            T value = list[num];
            list[num] = list[index];
            list[index] = value;
        }
    }
}
