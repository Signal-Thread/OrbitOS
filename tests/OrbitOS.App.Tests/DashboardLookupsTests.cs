using System.Collections.Concurrent;
using System.Net;
using OrbitOS.App.Services;
using OrbitOS.App.Settings;
using OrbitOS.App.ViewModels;
using SignalThread.Orbit.Telemetry;
using StarCitizen.Community.Uex;
using StarCitizen.Community.Wiki;

namespace OrbitOS.App.Tests;

/// <summary>What the whole dashboard asks the community services, from the game's telemetry to the request.</summary>
public sealed class DashboardLookupsTests
{
    private sealed class Stream(ScTelemetrySnapshot snapshot) : ITelemetryStream
    {
        public ScTelemetryStatus Status => ScTelemetryStatus.Connected;
        public ScTelemetrySnapshot Snapshot => snapshot;
        public string? LastError => null;
        public Task RunAsync(CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class Requests : HttpMessageHandler
    {
        public ConcurrentQueue<string> Urls { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Urls.Enqueue(request.RequestUri!.ToString());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    [Fact]
    public void Nothing_is_asked_until_the_player_allows_it_and_then_only_the_ship_s_class()
    {
        var settings = new OrbitOSSettings { GameLogPath = Path.Combine(Path.GetTempPath(), "no-such-Game.log"), UseCommunityData = false };
        using var requests = new Requests();
        using var http = new HttpClient(requests);
        var snapshot = ScTelemetrySnapshot.Empty with
        {
            Frames = 1,
            ReceivedAt = DateTimeOffset.UtcNow,
            Vehicle = new ScVehicle("My Secret Name", "AEGS_Gladius", "", "", 1, 1, 0, 1, 1, null, false, null, null, null, true, false),
        };
        using var vm = new StarCitizenViewModel(() => settings)
        {
            Community = new CommunityClients(() => new ScWikiClient(http), () => new UexClient(null, http)),
        };
        vm.Feeds.OpenTelemetry = _ => new Stream(snapshot);
        vm.Start();
        vm.Refresh();
        Assert.True(vm.HasShip);
        Assert.Empty(requests.Urls);

        settings.UseCommunityData = true;
        vm.Refresh();
        var asked = requests.Urls.ToArray();   // it tries more than one way to find a ship
        Assert.NotEmpty(asked);
        Assert.All(asked, url => Assert.Contains("Gladius", url));
        Assert.DoesNotContain(asked, url => url.Contains("Secret", StringComparison.Ordinal));

        settings.UseCommunityData = false;
        vm.Refresh();
        vm.Refresh();
        Assert.Equal(asked, requests.Urls);
    }
}
