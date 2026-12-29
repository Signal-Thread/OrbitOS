using SignalThread.Orbit.GameLog;

namespace SignalThread.Orbit.Tests.GameLog;

/// <summary>Finding Game.log in made-up installs: what the player chooses, several channels, and Wine prefixes.</summary>
public sealed class GameLogPathsTests : IDisposable
{
    private const string InPrefix = "drive_c/Program Files/Roberts Space Industries/StarCitizen";
    private readonly string _home = Directory.CreateTempSubdirectory("orbit-game-").FullName;

    public void Dispose() => Directory.Delete(_home, recursive: true);

    private string At(string relative) => Path.Combine([_home, .. relative.Split('/')]);

    private string Log(string folder, int minutesAgo = 0)
    {
        var path = Path.Combine(Directory.CreateDirectory(At(folder)).FullName, "Game.log");
        File.WriteAllText(path, "");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-minutesAgo));
        return path;
    }

    private string? Found(string? winePrefix = null)
        => WinePrefixes.Find(_home, winePrefix).SelectMany(GameLogPaths.RootsIn)
            .SelectMany(root => GameLogPaths.Channels.Select(c => Path.Combine(root, c, "Game.log"))).FirstOrDefault(File.Exists);

    [Fact]
    public void The_log_its_channel_the_game_the_launcher_and_the_prefix_can_all_be_chosen()
    {
        var log = Log($"prefix/{InPrefix}/LIVE");
        foreach (var choice in new[] { $"{InPrefix}/LIVE/Game.log", $"{InPrefix}/LIVE", InPrefix, "drive_c/Program Files/Roberts Space Industries", "" })
            Assert.Equal(log, GameLogPaths.Resolve(" " + At($"prefix/{choice}".TrimEnd('/')) + " "));
    }

    [Fact]
    public void A_chosen_game_folder_follows_the_channel_played_last_and_a_chosen_channel_stays()
    {
        var live = Log("StarCitizen/LIVE", minutesAgo: 5);
        var ptu = Log("StarCitizen/PTU");
        Assert.Equal(ptu, GameLogPaths.Resolve(At("StarCitizen")));
        Assert.Equal(live, GameLogPaths.Resolve(At("StarCitizen/LIVE")));

        File.SetLastWriteTimeUtc(live, DateTime.UtcNow.AddMinutes(1));
        Assert.Equal(live, GameLogPaths.Resolve(At("StarCitizen")));
    }

    [Fact]
    public void A_new_install_gives_the_place_the_log_will_be_and_other_folders_give_nothing()
    {
        Directory.CreateDirectory(At("StarCitizen/LIVE"));
        Assert.Equal(At("StarCitizen/LIVE/Game.log"), GameLogPaths.Resolve(At("StarCitizen/LIVE")));
        Assert.Null(GameLogPaths.Resolve(At("StarCitizen")));
        Assert.Null(GameLogPaths.Resolve(_home));
        Assert.Null(GameLogPaths.Resolve(At("no-such-folder")));
        Assert.Equal(At("gone/Game.log"), GameLogPaths.Resolve(At("gone/Game.log")));   // a drive that is not there yet
    }

    [Theory]
    [InlineData("Games/star-citizen")]
    [InlineData(".var/app/io.github.mactan_sc.RSILauncher/data/prefix")]
    [InlineData("Games/umu/umu-starcitizen")]
    [InlineData("Games/my-lutris-game")]
    [InlineData("Games/Heroic/Prefixes/default/Star Citizen/pfx")]
    [InlineData(".local/share/bottles/bottles/Citizen")]
    [InlineData(".local/share/Steam/steamapps/compatdata/123/pfx")]
    [InlineData(".wine")]
    public void The_usual_prefixes_are_found_on_Linux(string prefix)
    {
        Directory.CreateDirectory(At("Games/other-game/drive_c/Program Files"));
        Assert.Null(Found());
        var log = Log($"{prefix}/{InPrefix}/LIVE");
        Assert.Equal(log, Path.GetFullPath(Found() ?? "nothing"));   // the tests run on Windows too, which has another separator
    }

    [Fact]
    public void The_active_prefix_is_found_wherever_it_is()
    {
        var log = Log($"elsewhere/{InPrefix}/LIVE");
        Assert.Null(Found());
        Assert.Equal(log, Found(At("elsewhere")));
    }

    [Fact]
    public void The_launcher_log_in_a_prefix_leads_to_another_folder_and_another_drive()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Wine's drive folders have a colon in their names.");
        var launcher = Directory.CreateDirectory(At("Games/star-citizen/drive_c/users/deck/AppData/Roaming/rsilauncher/logs")).FullName;
        File.WriteAllText(Path.Combine(launcher, "log.log"), """
            { "libraryFolder": "C:\\Other\\StarCitizen" }
            [info] Launching Star Citizen LIVE from (E:\SD\StarCitizen\LIVE)
            [info] (Q:\Gone\StarCitizen\LIVE)
            """);
        Directory.CreateDirectory(At("Games/star-citizen/dosdevices"));
        Directory.CreateSymbolicLink(At("Games/star-citizen/dosdevices/e:"), Directory.CreateDirectory(At("card")).FullName);

        Log("Games/star-citizen/drive_c/Other/StarCitizen/PTU");
        Assert.Equal(At("Games/star-citizen/drive_c/Other/StarCitizen/PTU/Game.log"), Found());
        Log("card/SD/StarCitizen/LIVE");
        Assert.Equal(At("Games/star-citizen/dosdevices/e:/SD/StarCitizen/LIVE/Game.log"), Found());
    }

    [Fact]
    public void Game_folders_are_found_whatever_the_case_of_their_names()
    {
        Directory.CreateDirectory(At("LIVE/USER/Client/0"));
        Assert.True(Directory.Exists(ScGameFolder.Find(At("LIVE"), "user", "client", "0")));
        Assert.Null(ScGameFolder.Find(At("LIVE"), "user", "client", "1"));
        Assert.Null(ScGameFolder.Find(null, "user"));
    }
}
