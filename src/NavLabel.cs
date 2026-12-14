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
    private static bool _disabled;

    internal static void Draw(GUIOrbitDraw orbitDraw, RectTransform drawPanel, GameObject orbitPanel)
    {
        if (_disabled)
        {
            SetActive(false);
            return;
        }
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
            _disabled = true;
            SetActive(false);
            if (!_loggedFailure)
            {
                _loggedFailure = true;
                Plugin.Log.LogError("[TankStations] Nav label draw failed and is disabled until restart; core transfer continues.\n" + ex);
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
            BodyOrbit body = CrewSim.system?.GetBO(poi.bodyOrbit.strName) ?? poi.bodyOrbit;
            body.UpdateTime(StarSystem.fEpoch);
            ours.objSS.UpdateTime(StarSystem.fEpoch);
            double distanceAU = ours.objSS.GetDistance(body.dXReal, body.dYReal);
            double distanceKm = distanceAU * CrewSim.KM_PER_AU;
            double altitude = Math.Max(0.0, distanceKm - body.fRadiusKM);
            JsonAtmosphere ground = body.GetAtmosphereAtDistance(body.fRadius);
            double groundKpa = ground.GetTotalKPA();
            StringBuilder text = new StringBuilder("PLANET SCOOP - ").Append(body.strName);
            text.Append('\n').Append(Fmt(altitude)).Append(" km altitude  ").Append(Fmt(groundKpa)).Append(" kPa at ground");
            if (altitude > Plugin.T4MaxRangeKm.Value)
            {
                text.Append("\nOUT OF RANGE");
            }
            else if (groundKpa <= BodyOrbit.AtmoKPaThreshold)
            {
                text.Append("\nNO SCOOPABLE ATMOSPHERE");
            }
            AppendScoopRates(text, TankStation.PlanetTelemetryKey(ours, body));
            return text.ToString();
        }
        if (poi.stellarObj == null)
        {
            if (!Plugin.EnableFuelScoop.Value)
            {
                return "SCOOP DISABLED IN CONFIG";
            }
            StringBuilder text = new StringBuilder("SOLAR WIND SCOOP");
            if (TankStation.TrySolarFalloff(ours, out double distanceAU, out _))
            {
                text.Append('\n').Append(Fmt(distanceAU)).Append(" AU from Sol; inverse-square yield");
                AppendScoopRates(text, TankStation.SolarTelemetryKey(ours));
            }
            else
            {
                text.Append("\nSOL POSITION UNAVAILABLE");
            }
            return text.ToString();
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
        string telemetryKey = TankStation.ShipTelemetryKey(ours, target);
        StringBuilder text = new StringBuilder();
        if (distance > Plugin.T4MaxRangeKm.Value)
        {
            text.Append("OUT OF RANGE - ").Append(Fmt(distance)).Append(" km");
        }
        else
        {
            text.Append("SIPHON ").Append(Fmt(TankStation.EffectiveLPerSec(telemetryKey))).Append(" L/s - ").Append(Fmt(distance)).Append(" km");
        }

        bool any = false;
        ShallowFuel.TemplateInv inventory = target.LoadState < Ship.Loaded.Edit ? ShallowFuel.GetInventory(target) : null;
        foreach (ResourceDefinition resource in ResourceCatalog.ShallowResources)
        {
            double rate = TankStation.TransferKgPerSec(telemetryKey, resource);
            if (!resource.Available || rate <= 0.0)
            {
                continue;
            }
            double kg = target.LoadState < Ship.Loaded.Edit
                ? ShallowFuel.AvailableKg(target, inventory, resource)
                : LoadedKg(target, resource);
            any = true;
            AppendResource(text, resource, kg, rate);
        }
        if (!any)
        {
            text.Append("\nNO ACTIVE TRANSFER");
        }
        return text.ToString();
    }

    private static double LoadedKg(Ship target, ResourceDefinition resource)
    {
        HashSet<CondOwner> tanks = new HashSet<CondOwner>();
        if (resource == ResourceCatalog.N2)
        {
            foreach (CondOwner can in target.GetRCSCans())
            {
                if (can != null && !can.bDestroyed && can.ship == target)
                {
                    tanks.Add(can);
                }
            }
        }
        List<CondOwner> all = target.GetICOs1(null, bSubObjects: true, bAllowDocked: false, bAllowLocked: true);
        if (all != null)
        {
            foreach (CondOwner co in all)
            {
                if (co != null && co.ship == target && co.HasCond("IsInstalled"))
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

    private static void AppendScoopRates(StringBuilder text, string telemetryKey)
    {
        foreach (ResourceDefinition resource in ResourceCatalog.All)
        {
            double rate = TankStation.TransferKgPerSec(telemetryKey, resource);
            if (resource.Available && rate > 0.0)
            {
                AppendResource(text, resource, double.PositiveInfinity, rate);
            }
        }
    }

    private static void AppendResource(StringBuilder text, ResourceDefinition resource, double kg, double rate)
    {
        text.Append('\n').Append(resource.DisplayName).Append(' ').Append(Fmt(kg)).Append(" kg");
        if (rate > 0.0)
        {
            text.Append(" -").Append(Fmt(rate)).Append(" kg/s");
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
        if (double.IsPositiveInfinity(value)) return "inf";
        if (double.IsNegativeInfinity(value)) return "-inf";
        double magnitude = Math.Abs(value);
        if (magnitude > 0.0 && magnitude < 0.01) return value.ToString("0.##e+0", CultureInfo.InvariantCulture);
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
