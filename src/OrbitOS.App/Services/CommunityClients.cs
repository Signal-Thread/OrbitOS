using StarCitizen.Community.Uex;
using StarCitizen.Community.Wiki;

namespace OrbitOS.App.Services;

/// <summary>The community services OrbitOS can ask, each made when it is first needed. Asking is up to <see cref="OnlineLookups"/>.</summary>
internal sealed class CommunityClients(Func<ScWikiClient> wiki, Func<UexClient> uex)
{
    private readonly Lazy<ScWikiClient> _wiki = new(wiki);
    private readonly Lazy<UexClient> _uex = new(uex);

    /// <summary>One set for the app, as the clients remember answers and keep to the services' limits.</summary>
    public static CommunityClients Shared { get; } = new(
        () => new ScWikiClient(options: new ScWikiClientOptions { UserAgent = OrbitOSApp.Identity.UserAgent("Wiki") }),
        () => new UexClient(Environment.GetEnvironmentVariable("UEX_API_TOKEN"),
            options: new UexClientOptions { UserAgent = OrbitOSApp.Identity.UserAgent("Uex") }));

    /// <summary>The Star Citizen Wiki.</summary>
    public ScWikiClient Wiki => _wiki.Value;

    /// <summary>UEX Corp.</summary>
    public UexClient Uex => _uex.Value;
}
