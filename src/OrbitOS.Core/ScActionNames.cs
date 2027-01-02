namespace OrbitOS.Core;

/// <summary>Readable labels for game action ids.</summary>
public static class ScActionNames
{
    private static readonly Dictionary<string, string> Known = new(StringComparer.Ordinal)
    {
        ["v_lights"] = "Lights",
        ["v_toggle_landing_system"] = "Landing gear",
        ["v_toggle_all_doors"] = "Doors",
        ["v_toggle_all_doorlocks"] = "Door locks",
        ["v_vtol_toggle"] = "VTOL",
        ["v_power_toggle"] = "Power",
        ["v_power_toggle_shields"] = "Shields power",
        ["v_power_toggle_weapons"] = "Weapons power",
        ["v_power_toggle_thrusters"] = "Thrusters power",
    };

    /// <summary>
    /// A label for <paramref name="actionName"/>: a known name, else the id without its "v_"-style prefix, with
    /// spaces and a capital ("v_ifcs_toggle_esp" → "Ifcs toggle esp").
    /// </summary>
    public static string Display(string actionName)
    {
        if (string.IsNullOrWhiteSpace(actionName)) return "";
        if (Known.TryGetValue(actionName, out var known)) return known;
        var name = actionName.Length > 2 && actionName[1] == '_' ? actionName[2..] : actionName;
        name = name.Replace('_', ' ').Trim();
        return name.Length == 0 ? actionName : char.ToUpperInvariant(name[0]) + name[1..];
    }
}
