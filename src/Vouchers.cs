using System;
using System.Collections.Generic;
using HarmonyLib;

namespace TankStations;

// Data interactions provide the right-click entry point; this postfix performs the one action
// the data model cannot express atomically: replace a voucher with a station in the drag slot.
[HarmonyPatch(typeof(Interaction), "ApplyEffects", new Type[] { typeof(List<string>), typeof(bool) })]
internal static class Patch_TankStationVoucherRedeem
{
    private static void Postfix(Interaction __instance)
    {
        string looseItem;
        switch (__instance?.strName)
        {
            case "TankStationRedeemT2": looseItem = "ItmTankStationT2Loose"; break;
            case "TankStationRedeemT3": looseItem = "ItmTankStationT3Loose"; break;
            case "TankStationRedeemT4": looseItem = "ItmTankStationT4Loose"; break;
            default: return;
        }
        try
        {
            CondOwner user = __instance.objUs;
            CondOwner voucher = __instance.objThem;
            if (user?.compSlots == null || voucher == null || voucher.bDestroyed || !voucher.HasCond("IsTankStationVoucher"))
            {
                return;
            }
            CondOwner station = DataHandler.GetCondOwner(looseItem, null, null, bLoot: false);
            if (station == null)
            {
                Plugin.Log.LogError("[TankStations] Voucher redemption could not create " + looseItem);
                return;
            }
            if (!user.compSlots.SlotItem("drag", station))
            {
                CrewSim.objInstance.ScheduleCODestruction(station);
                Plugin.Log.LogWarning("[TankStations] Voucher redemption failed because the station could not enter the drag slot; voucher preserved.");
                return;
            }
            Container parentContainer = voucher.objCOParent?.objContainer;
            voucher.RemoveFromCurrentHome();
            CrewSim.objInstance.ScheduleCODestruction(voucher);
            Container.Redraw(parentContainer);
            user.LogMessage("Redeemed voucher for " + station.strNameFriendly + ".", "Neutral", user.strName);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError("[TankStations] Voucher redemption failed: " + ex);
        }
    }
}
