using OrbitOS.App.Services.Blueprints;
using OrbitOS.App.ViewModels;
using StarCitizen.Community.Wiki;

namespace OrbitOS.App.Tests;

/// <summary>Where a mission is offered, and whether the player is there.</summary>
public sealed class MissionAreasTests
{
    internal const string Json = """
        {"systems": {"Pyro": ["Pyro I", "Monox", "Bloom"], "Stanton": ["Hurston", "Crusader"]},
         "areas": [
          {"Pyro": {"near": ["Bloom", "Rat's Nest"], "also": ["PYR3 L1"]}},
          {"Pyro": {"near": ["Pyro I", "Monox"], "also": ["PYR3 L3"]}},
          {"Stanton": {"near": ["Hurston", "Crusader"]}},
          {"Stanton": {"near": ["Hurston"], "also": ["HUR L1", "Ita"]}},
          {"Pyro": {"near": ["Monox", "A", "B", "C", "D", "E", "F"], "also": []}}],
         "missions": {"bloom": 0, "monox": 1, "stanton": 2, "hurston": 3, "many": 4}}
        """;

    private static readonly MissionAreas Areas = MissionAreas.Parse(Json);

    private static ScBlueprintMission Mission(string id, params string[] systems) => new("T", null, systems, null, null, null, false, []) { Id = id };

    [Theory]
    [InlineData("Offered near: Bloom, Rat's Nest (Pyro)", "bloom")]
    [InlineData("Offered in: all of Stanton", "stanton")]
    [InlineData("Offered in: all of Pyro", "bloom", "monox")]   // together they cover every planet
    [InlineData("Offered near: Bloom, Rat's Nest (Pyro); Hurston (Stanton)", "hurston", "bloom")]
    [InlineData("Offered near: Monox, A, B, C, D and 2 more (Pyro)", "many")]
    public void The_places_are_named(string text, params string[] ids)
        => Assert.Equal(text, Areas.Describe(ids.Select(i => Mission(i)).ToList(), here: false));

    [Fact]
    public void A_mission_that_came_with_a_newer_patch_falls_back_to_its_star_system()
    {
        Assert.Equal("Offered in: Nyx, Pyro", Areas.Describe([Mission("new", "Pyro", "Nyx")], here: false));
        Assert.Equal("Offered near: Bloom, Rat's Nest (Pyro)", Areas.Describe([Mission("new", "Pyro"), Mission("bloom", "Pyro")], here: false));
        Assert.Equal("Where it is offered is not known", Areas.Describe([Mission("new")], here: false));
    }

    [Theory]
    // Telemetry: display names, outermost first.
    [InlineData("bloom", true, "Pyro", "Rat’s Nest")]
    [InlineData("bloom", true, "Pyro System", "Bloom", "Some outpost")]
    [InlineData("bloom", false, "Pyro", "Monox")]
    [InlineData("bloom", false, "Pyro")]
    [InlineData("hurston", true, "Stanton", "HUR-L1 Green Glade Station")]
    [InlineData("bloom", true, "Pyro", "RR_P3_L1")]   // no display name, so the record name
    [InlineData("bloom", false, "Pyro", "Bloom", "PYR3 L3")]   // the point is in another area than its planet
    [InlineData("monox", true, "Pyro", "Bloom", "PYR3 L3")]
    [InlineData("stanton", true, "Stanton", "Anywhere")]
    [InlineData("stanton", false, "Pyro", "Bloom")]
    [InlineData("new", false, "Pyro", "Bloom")]
    [InlineData("bloom", false)]
    public void The_player_is_there_or_not(string id, bool here, params string[] location)
        => Assert.Equal(here, Areas.IsOfferedAt(Mission(id, "Pyro"), location));

    [Theory]
    // Codes as Game.log has them.
    [InlineData("RR_P3_LEO", "bloom")]
    [InlineData("RR_P3_L1", "bloom")]
    [InlineData("RR_P3_L3", "monox")]
    [InlineData("rs_ext_pyro3_l1", "bloom")]
    [InlineData("Pyro3_L3", "monox")]
    [InlineData("Pyro3_L5", null)]   // a point no mission names is not its planet
    [InlineData("Stanton1_L1", "hurston")]
    [InlineData("Stanton_Hurston", "hurston")]
    [InlineData("Pyro2_Outpost_col_m_trdp_indy_001", "monox")]
    [InlineData("Stanton1b_Shubin_1", "hurston")]
    [InlineData("RR_HUR_LEO", "hurston")]
    [InlineData("RR_HUR_L1", "hurston")]
    [InlineData("RR_CRU_LEO", null)]
    [InlineData("RR_P9_LEO", null)]
    [InlineData("RR_JP_PyroStanton", null)]
    [InlineData("989351814144", null)]
    public void A_log_code_is_understood(string code, string? offered)
    {
        var location = StarCitizenViewModel.TradeLocation(code);
        Assert.Equal(offered, new[] { "bloom", "monox", "hurston" }.SingleOrDefault(id => Areas.IsOfferedAt(Mission(id), location)));
    }

    [Fact]
    public void The_shipped_list_has_the_areas_of_pyro()
    {
        // Headhunters "Hit a CFP Ship", offered in one part of Pyro.
        Assert.Equal("Offered near: Bloom, Orbituary, Rat's Nest, Starlight Service Station (Pyro)",
            MissionAreas.Default.Describe([Mission("f3b897c1-9103-43e5-9dec-3771b6edc148")], here: false));
    }
}
