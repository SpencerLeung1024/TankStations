using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using HarmonyLib;
using Ostranauts.ShipGUIs.Utilities;
using TMPro;
using UnityEngine;

namespace TankStations;

// Based on EddieSM's Orbit Markers mod
// Permission granted by EddieSM, 2026-11-18

[HarmonyPatch(typeof(GUIOrbitDraw), "DrawSystem")]
internal static class Patch_DrawSystem_NavLabel
{
    private static void Postfix(GUIOrbitDraw __instance, RectTransform ___rectDrawPanel, GameObject ___goOrbitPanel)
    {
        NavLabel.Draw(__instance, ___rectDrawPanel, ___goOrbitPanel);
    }
}

[HarmonyPatch(typeof(GUIOrbitDraw), "OnDestroy")]
internal static class Patch_OnDestroy_NavLabel
{
    private static void Prefix()
    {
        NavLabel.Destroy();
    }
}

internal static class NavLabel
{
    private static readonly Color LabelColor = new Color(1f, 0.62f, 0.25f, 0.95f);
    private static RectTransform _labelTransform;
    private static TMP_Text _label;
    private static CanvasGroup _canvasGroup;
    private static Transform _labelPrefab;
    private static bool _loggedFailure;

    internal static void Draw(GUIOrbitDraw orbitDraw, RectTransform drawPanel, GameObject orbitPanel)
    {
        try
        {
            Ship ship = orbitDraw?.COSelf?.ship;
            NavPOI target = GUIOrbitDraw.CrossHairTarget;
            if (!Plugin.NavLabelEnabled.Value || ship?.objSS == null || target == null || drawPanel == null || orbitPanel == null || !HasPoweredT4(ship))
            {
                SetActive(false);
                return;
            }
            string text = BuildText(ship, target);
            if (text == null)
            {
                SetActive(false);
                return;
            }
            EnsureCreated(orbitPanel);
            if (_label == null)
            {
                return;
            }
            target.GetSXY(out double sx, out double sy);
            orbitDraw.SolarToCanvas(sx, sy, out double cx, out double cy);
            if (cx < 0.0 || cx > drawPanel.rect.width || cy < 0.0 || cy > drawPanel.rect.height)
            {
                SetActive(false);
                return;
            }
            _label.text = text;
            // Try to place to the right of the crosshair. Personal preference
            cx += 120.0;
            _label.alignment = TextAlignmentOptions.Left;
            // Clamp to within the panel
            float cxclamped = Mathf.Clamp((float)cx, 80f, drawPanel.rect.width - 80f);
            float cyclamped = Mathf.Clamp((float)cy, 60f, drawPanel.rect.height - 60f);
            _labelTransform.anchoredPosition = new Vector2(cxclamped - orbitDraw.vCanvasOffset.x, cyclamped - orbitDraw.vCanvasOffset.y);
            SetActive(true);
        }
        catch (Exception ex)
        {
            SetActive(false);
            if (!_loggedFailure)
            {
                _loggedFailure = true;
                Plugin.Log.LogError("[TankStations] Nav label draw failed. Further errors will be suppressed.\n" + ex);
            }
        }
    }

    internal static void Destroy()
    {
        if (_labelTransform != null)
        {
            UnityEngine.Object.Destroy(_labelTransform.gameObject);
        }
        _labelTransform = null;
        _label = null;
        _canvasGroup = null;
    }

    private static string BuildText(Ship ours, NavPOI poi)
    {
        if (poi.Ship != null)
        {
            return ShipText(ours, poi.Ship);
        }
        if (poi.bodyOrbit != null)
        {
            if (!Plugin.EnableFuelScoop.Value)
            {
                return "SCOOP DISABLED IN CONFIG";
            }
            double distanceAU = ours.objSS.GetDistance(poi.bodyOrbit.dXReal, poi.bodyOrbit.dYReal);
            double distanceKm = distanceAU * CrewSim.KM_PER_AU;
            double altitude = Math.Max(0.0, distanceKm - poi.bodyOrbit.fRadiusKM);
            JsonAtmosphere atmosphere = poi.bodyOrbit.GetAtmosphereAtDistance(distanceAU);
            StringBuilder text = new StringBuilder("PLANET SCOOP - ").Append(poi.bodyOrbit.strName);
            text.Append('\n').Append(Fmt(altitude)).Append(" km altitude  ").Append(Fmt(atmosphere.GetTotalKPA())).Append(" kPa");
            if (altitude > Plugin.T4MaxRangeKm.Value)
            {
                text.Append("\nOUT OF RANGE");
            }
            else if (atmosphere.GetTotalKPA() <= BodyOrbit.AtmoKPaThreshold)
            {
                text.Append("\nNO SCOOPABLE ATMOSPHERE");
            }
            else
            {
                text.Append("\nD2O-rich condensate + atmospheric gases");
            }
            return text.ToString();
        }
        if (poi.stellarObj == null)
        {
            return Plugin.EnableFuelScoop.Value ? "SOLAR WIND SCOOP\nHe3-rich collector active when powered" : "SCOOP DISABLED IN CONFIG";
        }
        return null;
    }

    private static string ShipText(Ship ours, Ship target)
    {
        if (target.bDestroyed || target.objSS == null)
        {
            return null;
        }
        if (target == ours)
        {
            return "SIPHON OFF - OWN SHIP";
        }
        if (target.IsStation())
        {
            return "SIPHON OFF - STATION";
        }
        if (ours.GetAllDockedShips().Contains(target))
        {
            return "SIPHON OFF - DOCKED SHIP";
        }
        if (TankStation.RemoteSiphonBlocked(target))
        {
            return "SIPHON OFF - UNVISITED DERELICT\n(DISABLED IN CONFIG)";
        }
        double distance = ours.objSS.GetRangeTo(target.objSS) * CrewSim.KM_PER_AU;
        StringBuilder text = new StringBuilder();
        if (distance > Plugin.T4MaxRangeKm.Value)
        {
            text.Append("OUT OF RANGE - ").Append(Fmt(distance)).Append(" km");
        }
        else
        {
            text.Append("SIPHON ").Append(Fmt(TankStation.EffectiveLPerSec)).Append(" L/s - ").Append(Fmt(distance)).Append(" km");
        }

        bool current = TankStation.RemoteTargetRegID == target.strRegID;
        bool any = false;
        if (target.LoadState < Ship.Loaded.Edit)
        {
            ShallowFuel.TemplateInv inventory = ShallowFuel.GetInventory(target);
            foreach (ResourceDefinition resource in ResourceCatalog.ShallowResources)
            {
                if (!resource.Available)
                {
                    continue;
                }
                double kg = ShallowFuel.AvailableKg(target, inventory, resource);
                double rate = current ? TankStation.RemoteKgPerSec(resource) : 0.0;
                if (kg > 0.1 || rate > 0.001)
                {
                    any = true;
                    AppendResource(text, resource, kg, rate);
                }
            }
        }
        else
        {
            foreach (ResourceDefinition resource in ResourceCatalog.ShallowResources)
            {
                if (!resource.Available)
                {
                    continue;
                }
                double kg = LoadedKg(target, resource);
                if (kg > 0.1)
                {
                    any = true;
                    AppendResource(text, resource, kg, current ? TankStation.RemoteKgPerSec(resource) : 0.0);
                }
            }
        }
        if (!any)
        {
            text.Append("\nTARGET DRY");
        }
        return text.ToString();
    }

    private static double LoadedKg(Ship target, ResourceDefinition resource)
    {
        HashSet<CondOwner> tanks = new HashSet<CondOwner>();
        if (resource == ResourceCatalog.N2)
        {
            tanks.UnionWith(target.GetRCSCans());
        }
        List<CondOwner> all = target.GetICOs1(null, bSubObjects: true, bAllowDocked: false, bAllowLocked: true);
        if (all != null)
        {
            foreach (CondOwner co in all)
            {
                if (co != null && co.HasCond("IsInstalled"))
                {
                    tanks.Add(co);
                }
            }
        }
        double kg = 0.0;
        foreach (CondOwner tank in tanks)
        {
            if (!TankIO.IsRoomCO(tank) && TankIO.CanSource(tank, resource, resource.MinTier))
            {
                kg += resource.ToKg(TankIO.Available(tank, resource));
            }
        }
        return kg;
    }

    private static void AppendResource(StringBuilder text, ResourceDefinition resource, double kg, double rate)
    {
        text.Append('\n').Append(resource.DisplayName).Append(' ').Append(Fmt(kg)).Append(" kg");
        if (rate > 0.001)
        {
            text.Append("  -").Append(Fmt(rate)).Append(" kg/s");
        }
    }

    private static bool HasPoweredT4(Ship ship)
    {
        CondTrigger trigger = DataHandler.GetCondTrigger("TIsTankStationT4Installed");
        if (trigger == null)
        {
            return false;
        }
        List<CondOwner> stations = ship.GetICOs1(trigger, bSubObjects: false, bAllowDocked: false, bAllowLocked: true);
        if (stations == null)
        {
            return false;
        }
        foreach (CondOwner station in stations)
        {
            if (station != null && !station.bDestroyed && station.GetCondAmount("IsPowered") > 0.0)
            {
                return true;
            }
        }
        return false;
    }

    private static string Fmt(double value)
    {
        if (value >= 1000.0) return value.ToString("#,##0", CultureInfo.InvariantCulture);
        if (value >= 10.0) return value.ToString("0.#", CultureInfo.InvariantCulture);
        return value.ToString("0.##", CultureInfo.InvariantCulture);
    }

    private static void EnsureCreated(GameObject orbitPanel)
    {
        if (_labelTransform != null)
        {
            return;
        }
        if (_labelPrefab == null)
        {
            _labelPrefab = Resources.Load<Transform>("GUIShip/lblOrbit");
        }
        if (_labelPrefab == null)
        {
            return;
        }
        _labelTransform = UnityEngine.Object.Instantiate(_labelPrefab, orbitPanel.transform) as RectTransform;
        if (_labelTransform == null)
        {
            return;
        }
        _labelTransform.gameObject.name = "TankStationsSiphonOverlay";
        _label = _labelTransform.GetComponent<TMP_Text>();
        _canvasGroup = _labelTransform.GetComponent<CanvasGroup>();
        if (_label != null)
        {
            _label.color = LabelColor;
            _label.textWrappingMode = TextWrappingModes.NoWrap;
            _label.overflowMode = TextOverflowModes.Overflow;
            _label.rectTransform.sizeDelta = new Vector2(230f, _label.rectTransform.sizeDelta.y);
        }
        SetActive(false);
    }

    private static void SetActive(bool active)
    {
        if (_canvasGroup != null)
        {
            _canvasGroup.alpha = active ? 1f : 0f;
        }
        else if (_labelTransform != null)
        {
            _labelTransform.gameObject.SetActive(active);
        }
    }
}
