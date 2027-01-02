using OrbitOS.App.Settings;

namespace OrbitOS.App.Services;

/// <summary>Developer mode: what the screen readers would have read.</summary>
internal static class ScSampleScreen
{
    private static List<SavedRefineryJob>? _jobs;

    public static List<SavedStanding> Reputation(DateTimeOffset now) =>
    [
        new() { Faction = "Bounty Hunters Guild", Section = "Bounty Hunting", Rank = "Junior Guild Member", Progress = 0.51, Next = "Guild Member", RankAt = 1050, NextAt = 2100, ReadAt = now.AddHours(-3) },
        new() { Faction = "Covalex", Section = "Hauling", Rank = "Senior", Progress = 0.17, Next = "Master", RankAt = 7400, NextAt = 16600, ReadAt = now.AddDays(-2) },
        new() { Faction = "Headhunters", Section = "Standing", Rank = "Sr. Contractor", Progress = 0.45, Next = "Veteran Contractor", RankAt = 1650, NextAt = 4800, ReadAt = now.AddDays(-2) },
        new() { Faction = "Headhunters", Section = "Ship Combat", Rank = "Rank I", Progress = 0.5, Next = "Rank II", ReadAt = now.AddDays(-2) },
    ];

    /// <summary>The same ones each time, so that their clocks run.</summary>
    public static IReadOnlyList<SavedRefineryJob> RefineryJobs(DateTimeOffset now) => _jobs ??=
    [
        new() { Station = "ARC-L1", Materials = "Quantainium 412, Gold 96", DoneAt = now.AddMinutes(-4), Announced = true },
        new() { Station = "CRU-L1", Materials = "Bexalite 1,240", DoneAt = now.AddHours(6).AddMinutes(12) },
    ];
}
