using System.Net;
using StarCitizen.Community.Wiki;

namespace StarCitizen.Community.Tests;

// Hand-written in the shape of live 5.0.0 answers (December 2026), cut down to the fields that are read.
public class ScWikiBlueprintTests
{
    private static (ScWikiClient Client, FakeHandler Handler) Make(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var handler = new FakeHandler(respond);
        return (new ScWikiClient(new HttpClient(handler), new ScWikiClientOptions { TimeProvider = new ManualClock() }), handler);
    }

    private static string Mission(string title, string giver = "\"Bit Zeros\"", string blueprint = "Aves Arms", string extra = "") =>
        $$"""
        {"uuid":"m","title":"{{title}}","mission_giver":{{giver}},"faction":{"name":"The Faction"},"star_systems":["Nyx"],
         "min_standing":{"name":"Jr. Contractor","min_reputation":350},"time_to_complete_minutes":12.4,"illegal":false,"reward_min":null,
         "blueprints":[{"name":"{{blueprint}}","uuid":"i"},{"name":"Other"}]{{extra}} }
        """;

    private static string Page(int last, params string[] items) => $$"""{"data":[{{string.Join(",", items)}}],"meta":{"last_page":{{last}} } }""";

    [Fact]
    public async Task Search_sends_the_text_and_reads_the_blueprints()
    {
        var (client, handler) = Make(_ => FakeHandler.Json("""
            {"data":[
              {"uuid":"2","output_name":"Parallax Rifle Battery (80 Cap)","unlocking_missions_count":46,"is_available_by_default":false,"output":{"type_label":"Magazine"}},
              {"uuid":"1","output_name":"Parallax Energy Assault Rifle","unlocking_missions_count":10,"is_available_by_default":false,"output":null},
              {"uuid":"4","output_name":"A Parallax without missions","unlocking_missions_count":0},
              {"uuid":"3","output_name":null}, 7]}
            """));

        var found = await client.SearchBlueprintsAsync(" Para & llax ", TestContext.Current.CancellationToken);

        Assert.Equal([new("1", "Parallax Energy Assault Rifle", null, 10, false), new("2", "Parallax Rifle Battery (80 Cap)", "Magazine", 46, false),
            new("4", "A Parallax without missions", null, 0, false)], found);
        Assert.Equal("https://api.star-citizen.wiki/api/blueprints?filter%5Bquery%5D=Para%20%26%20llax&page%5Bsize%5D=50&sort=-unlocking_missions_count", handler.Requests.Single().RequestUri!.AbsoluteUri);
        await client.SearchBlueprintsAsync("Para & llax", TestContext.Current.CancellationToken);
        Assert.Single(handler.Requests);   // cached
    }

    [Fact]
    public async Task Missions_of_every_page_are_read()
    {
        var (client, handler) = Make(r => FakeHandler.Json(r.RequestUri!.AbsoluteUri.EndsWith("=1") ? Page(2, Mission("One")) : Page(2, Mission("Two"))));

        var missions = await client.GetBlueprintMissionsAsync("Aves Arms", TestContext.Current.CancellationToken);

        Assert.Equal(["One", "Two"], missions!.Select(m => m.Title));
        Assert.Equal(2, handler.Requests.Count);
        var one = missions![0];
        Assert.Equal(("Bit Zeros", "Jr. Contractor", 350, 12.4, false), (one.Giver, one.MinStanding, one.MinReputation, one.Minutes, one.Illegal));
        Assert.Equal("m", one.Id);
        Assert.Equal(["Nyx"], one.StarSystems);
        Assert.Equal(["Aves Arms", "Other"], one.Blueprints);
    }

    [Fact]
    public async Task Placeholders_unreleased_missions_and_other_blueprints_are_handled()
    {
        var (client, _) = Make(_ => FakeHandler.Json(Page(1,
            Mission("Salvage for ~mission(Contractor|From)", "\"~mission(Contractor|SalvageContractorFrom)\""),
            Mission("No giver", "null"),
            Mission("Hidden", extra: ",\"not_for_release\":true"),
            Mission("Unfinished", extra: ",\"work_in_progress\":true"),
            Mission("Another blueprint", blueprint: "Aves Arms Red"),
            "null", "{}")));

        var missions = await client.GetBlueprintMissionsAsync("Aves Arms", TestContext.Current.CancellationToken);

        Assert.Equal([("Salvage for …", "The Faction"), ("No giver", "The Faction")], missions!.Select(m => (m.Title, m.Giver!)));
    }

    [Fact]
    public async Task A_service_that_fails_gives_null_and_is_asked_again()
    {
        var status = HttpStatusCode.InternalServerError;
        var (client, _) = Make(_ => status == HttpStatusCode.OK ? FakeHandler.Json(Page(1, Mission("One"))) : FakeHandler.Status(status));

        Assert.Null(await client.SearchBlueprintsAsync("Aves", TestContext.Current.CancellationToken));
        Assert.Null(await client.GetBlueprintMissionsAsync("Aves Arms", TestContext.Current.CancellationToken));
        status = HttpStatusCode.OK;
        Assert.Single((await client.GetBlueprintMissionsAsync("Aves Arms", TestContext.Current.CancellationToken))!);
    }
}
