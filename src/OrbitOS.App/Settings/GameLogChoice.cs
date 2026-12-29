using SignalThread.Orbit.GameLog;

namespace OrbitOS.App.Settings;

/// <summary>Says what the player's choice of Game.log comes to, before it is saved.</summary>
internal static class GameLogChoice
{
    /// <summary>The line under the box.</summary>
    /// <param name="choice">What is in the box; blank: detect it.</param>
    public static string Describe(string? choice)
    {
        var log = GameLogPaths.Resolve(choice);
        if (string.IsNullOrWhiteSpace(choice))
            return log is null ? "Not found. If the game is installed, start it once, or choose its folder." : $"Found: {log}";
        if (log is null)
            return Directory.Exists(choice.Trim()) ? "No Game.log in this folder. Choose the folder named LIVE, or StarCitizen." : "There is no such folder.";
        return File.Exists(log) ? $"Will follow: {log}" : $"Not there yet: {log}. The game writes it when it starts.";
    }
}
