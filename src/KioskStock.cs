using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace TankStations;

// C# code for inserting tank station tiers 1 and 2 into supply kiosk inventories
// Compatible with multiple other mods also modifying the same inventories
// Basically copied from Valtorra's Ship's Water and Testudo Safe Pump mods
// Permission granted by Valtora, 2026-08-08

internal static class KioskStock
{
    private static readonly Regex PoolPattern = new Regex("^Itm\\w*SupplyKiosk\\w*Inv$", RegexOptions.CultureInvariant);

    private static string[] OurEntries()
    {
        return new string[2]
        {
            "ItmTankStationT1Loose=1.0x1-2",
            "ItmTankStationT2Voucher=" + Plugin.KioskT2Chance.Value.ToString("0.###", CultureInfo.InvariantCulture) + "x1"
        };
    }

    internal static void Install()
    {
        DataHandler.LoadComplete = (Action)Delegate.Combine(DataHandler.LoadComplete, new Action(Inject));
        if (DataHandler.bLoaded)
        {
            Inject();
        }
    }

    private static void Inject()
    {
        try
        {
            if (DataHandler.dictLoot == null)
            {
                Plugin.Log.LogWarning("Kiosk stock: loot table missing after data load; Tank Stations will not be sold.");
                return;
            }
            int num = 0;
            int num2 = 0;
            string[] ourEntries = OurEntries();
            string[] poolNames = DataHandler.dictLoot.Keys
                .Where(name => name != null && PoolPattern.IsMatch(name))
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            if (poolNames.Length == 0)
            {
                Plugin.Log.LogWarning("Kiosk stock: no supply-kiosk loot pools matched; Tank Stations will not be sold.");
                return;
            }
            foreach (string text in poolNames)
            {
                Loot value = DataHandler.dictLoot[text];
                if (value == null)
                {
                    Plugin.Log.LogWarning("Kiosk stock: loot pool '" + text + "' is null; skipping it.");
                    continue;
                }
                string[] array = value.aLoots ?? new string[0];
                HashSet<string> have = new HashSet<string>(array.Select(ItemOf));
                string[] array2 = ourEntries.Where((string e) => !have.Contains(ItemOf(e))).ToArray();
                if (array2.Length != 0)
                {
                    value.aLoots = array.Concat(array2).ToArray();
                    num2 += array2.Length;
                }
                num++;
                if (Plugin.VerboseLogging.Value)
                {
                    Plugin.Log.LogInfo($"Kiosk stock: {text} +{array2.Length}/{ourEntries.Length} (pool now {value.aLoots.Length}).");
                }
            }
            Plugin.Log.LogInfo($"Kiosk stock: stocked {num}/{poolNames.Length} pool(s), {num2} entries added.");
            if (Plugin.VerboseLogging.Value)
            {
                Plugin.Log.LogInfo("Kiosk stock: pools matched: " + string.Join(", ", poolNames));
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError("Kiosk stock injection failed: " + ex);
        }
    }

    private static string ItemOf(string entry)
    {
        if (string.IsNullOrEmpty(entry))
        {
            return entry;
        }
        int num = entry.IndexOf('=');
        return ((num >= 0) ? entry.Substring(0, num) : entry).TrimStart('-');
    }
}
