using System;

namespace TankStations;

internal interface ITransferSource
{
    double FlowFactor { get; }
    bool RemoteShipOnly { get; }
    Ship RemoteTarget { get; }
    string DebugName { get; }
    double Available(ResourceDefinition resource);
    double Desired(ResourceDefinition resource, double sweptLiters);
    double Take(ResourceDefinition resource, double sweptLiters, double cap);
}

internal sealed class CoTransferSource : ITransferSource
{
    private readonly Ship _remoteTarget;

    internal CoTransferSource(CondOwner co, bool remoteShipOnly = false, Ship remoteTarget = null, double flowFactor = 1.0, bool docked = false)
    {
        Co = co;
        RemoteShipOnly = remoteShipOnly;
        _remoteTarget = remoteTarget;
        FlowFactor = flowFactor;
        Docked = docked;
    }

    internal CondOwner Co { get; }
    public double FlowFactor { get; }
    public bool RemoteShipOnly { get; }
    public Ship RemoteTarget => _remoteTarget;
    public bool Docked { get; }
    public string DebugName => Co?.strID ?? "missing CO";
    public double Available(ResourceDefinition resource) => TankIO.Drainable(Co, resource);
    public double Desired(ResourceDefinition resource, double sweptLiters) => TankIO.Desired(Co, resource, sweptLiters);
    public double Take(ResourceDefinition resource, double sweptLiters, double cap) => TankIO.Take(Co, resource, sweptLiters, cap);
}

internal sealed class ShallowTransferSource : ITransferSource
{
    internal ShallowTransferSource(Ship target, ShallowFuel.TemplateInv inventory, double flowFactor)
    {
        Target = target;
        Inventory = inventory;
        FlowFactor = flowFactor;
    }

    internal Ship Target { get; }
    internal ShallowFuel.TemplateInv Inventory { get; }
    public double FlowFactor { get; }
    public bool RemoteShipOnly => true;
    public Ship RemoteTarget => Target;
    public string DebugName => Target?.strRegID ?? "missing shallow target";

    public double Available(ResourceDefinition resource)
    {
        return resource.RemoteShip ? ShallowFuel.AvailableKg(Target, Inventory, resource) : 0.0;
    }

    public double Desired(ResourceDefinition resource, double sweptLiters)
    {
        if (!resource.RemoteShip)
        {
            return 0.0;
        }
        if (resource.IsGas)
        {
            double molarMass = resource.MolarMass;
            double virtualVolume = Inventory.VirtualVolumeM3(resource);
            if (molarMass <= 0.0 || virtualVolume <= 0.0)
            {
                return 0.0;
            }
            double availableMols = ShallowFuel.AvailableKg(Target, Inventory, resource) / molarMass;
            return sweptLiters / 1000.0 * availableMols / virtualVolume;
        }
        return sweptLiters / 1000.0 * resource.Density;
    }

    public double Take(ResourceDefinition resource, double sweptLiters, double cap)
    {
        if (!resource.RemoteShip || cap <= TankIO.Epsilon)
        {
            return 0.0;
        }
        double desired = Desired(resource, sweptLiters);
        if (resource.IsGas)
        {
            double molarMass = resource.MolarMass;
            if (molarMass <= 0.0)
            {
                return 0.0;
            }
            double availableMols = ShallowFuel.AvailableKg(Target, Inventory, resource) / molarMass;
            double mols = Math.Min(Math.Min(desired, availableMols - TankIO.GasFloorMols), cap);
            if (mols <= TankIO.Epsilon)
            {
                return 0.0;
            }
            return ShallowFuel.RemoveKg(Target, Inventory, resource, mols * molarMass) / molarMass;
        }
        double kg = Math.Min(Math.Min(desired, ShallowFuel.AvailableKg(Target, Inventory, resource)), cap);
        return kg > TankIO.Epsilon ? ShallowFuel.RemoveKg(Target, Inventory, resource, kg) : 0.0;
    }
}

internal enum ScoopKind
{
    Planet,
    SolarWind
}

internal sealed class ScoopTransferSource : ITransferSource
{
    private readonly JsonAtmosphere _atmosphere;

    internal ScoopTransferSource(ScoopKind kind, JsonAtmosphere atmosphere, double flowFactor = 1.0)
    {
        Kind = kind;
        _atmosphere = atmosphere;
        FlowFactor = flowFactor;
    }

    internal ScoopKind Kind { get; }
    public double FlowFactor { get; }
    public bool RemoteShipOnly => false;
    public Ship RemoteTarget => null;
    public string DebugName => Kind == ScoopKind.Planet ? "planetary atmosphere" : "solar wind";

    public double Available(ResourceDefinition resource)
    {
        return Kind == ScoopKind.Planet && resource.IsGas && resource.AtmosphereKpa(_atmosphere) > 0.0
            ? double.PositiveInfinity
            : 0.0;
    }

    public double Desired(ResourceDefinition resource, double sweptLiters)
    {
        if (!resource.IsGas || !Available(resource).Equals(double.PositiveInfinity))
        {
            return 0.0;
        }
        double temp = _atmosphere.fTemp > 0f ? _atmosphere.fTemp : TankIO.DefaultTemp;
        return sweptLiters / 1000.0 * resource.AtmosphereKpa(_atmosphere) / (TankIO.R * temp);
    }

    public double Take(ResourceDefinition resource, double sweptLiters, double cap)
    {
        if (cap <= TankIO.Epsilon)
        {
            return 0.0;
        }
        return Math.Min(Desired(resource, sweptLiters), cap);
    }

    // Condensed-fuel yields are independent bonuses in kg/s. FlowFactor is altitude
    // falloff for planets and inverse-square solar-distance falloff for solar wind.
    public double BonusKgPerSec(ResourceDefinition resource)
    {
        if (resource != ResourceCatalog.He3 && resource != ResourceCatalog.D2O)
        {
            return 0.0;
        }
        if (Kind == ScoopKind.SolarWind)
        {
            double configured = resource == ResourceCatalog.He3 ? Plugin.SolarHe3KgPerSec.Value : Plugin.SolarD2OKgPerSec.Value;
            return Math.Max(0.0, configured * FlowFactor);
        }
        double pressure = _atmosphere?.GetTotalKPA() ?? 0.0;
        if (pressure <= BodyOrbit.AtmoKPaThreshold)
        {
            return 0.0;
        }
        double baseRate = resource == ResourceCatalog.He3 ? Plugin.PlanetHe3KgPerSec.Value : Plugin.PlanetD2OKgPerSec.Value;
        return TransferRules.PlanetBonusRate(baseRate, pressure, FlowFactor);
    }
}
