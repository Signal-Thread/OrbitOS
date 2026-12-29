using SignalThread.Orbit.Telemetry;

namespace OrbitOS.App.Services;

/// <summary>What shields at zero mean, for the dashboard and the overlay alike.</summary>
internal static class ScShields
{
    /// <summary>
    /// Whether the ship may have switched its shields off itself: landed, powered down, or in NAV mode, which
    /// deactivates them (CIG's Master Modes guide).
    /// </summary>
    public static bool MayBeOff(ScVehicle? v)
        => v is { IsLanded: true } or { Powered: false } or { MasterModeKind: ScMasterMode.Navigation };
}
