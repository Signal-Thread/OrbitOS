using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using OrbitOS.App.Services;
using OrbitOS.App.ViewModels;

namespace OrbitOS.App.Tests;

/// <summary>
/// ADR 0001: OrbitOS is built on Nexus.Core, Nexus.UI, SignalThread.Orbit and StarCitizen.* only. It must never reference
/// EDNexus.* or SignalThread.Elite, neither as a project nor through the built assembly.
/// </summary>
public class ArchitectureTests
{
    private static readonly string[] Forbidden = ["EDNexus", "SignalThread.Elite"];

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "OrbitOS.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("OrbitOS.slnx not found above the test output.");
    }

    [Fact]
    public void Project_references_no_Elite_projects()
    {
        var csproj = XDocument.Load(Path.Combine(RepoRoot(), "src", "OrbitOS.App", "OrbitOS.App.csproj"));
        var references = csproj.Descendants("ProjectReference")
            .Select(r => Path.GetFileNameWithoutExtension(((string?)r.Attribute("Include") ?? "").Replace('\\', '/')))
            .ToList();
        Assert.NotEmpty(references);
        Assert.DoesNotContain(references, r => Forbidden.Any(f => r.StartsWith(f, StringComparison.OrdinalIgnoreCase)));
        Assert.All(references, r => Assert.True(
            r.StartsWith("Nexus.", StringComparison.Ordinal) || r.StartsWith("StarCitizen.", StringComparison.Ordinal) || r is "SignalThread.Orbit" or "OrbitOS.Core",
            $"Unexpected reference {r}: OrbitOS.App builds on Nexus.*, OrbitOS.Core, SignalThread.Orbit and StarCitizen.* only."));
    }

    /// <summary>The library is published: it can't depend on OrbitOS's own rules.</summary>
    [Fact]
    public void The_library_references_none_of_our_projects()
        => Assert.Empty(XDocument.Load(Path.Combine(RepoRoot(), "src", "SignalThread.Orbit", "SignalThread.Orbit.csproj")).Descendants("ProjectReference"));

    [Fact]
    public void Assembly_loads_no_Elite_assemblies()
    {
        var referenced = typeof(OrbitOSApp).Assembly.GetReferencedAssemblies().Select(a => a.Name ?? "").ToList();
        Assert.Contains("Nexus.Core", referenced);
        Assert.DoesNotContain(referenced, n => Forbidden.Any(f => n.StartsWith(f, StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void Assembly_is_named_OrbitOS_and_its_public_types_live_in_its_namespace()
    {
        var assembly = typeof(OrbitOSApp).Assembly;
        Assert.Equal("OrbitOS", assembly.GetName().Name);
        // Public types only: generators (XAML, MVVM toolkit) add internal helpers in namespaces of their own.
        var stray = assembly.GetExportedTypes()
            .Where(t => t.Namespace is not { } ns || !(ns.StartsWith("OrbitOS.App", StringComparison.Ordinal) || ns == "CompiledAvaloniaXaml"))
            .Select(t => t.FullName)
            .ToList();
        Assert.Empty(stray);
    }

    [Fact]
    public void Sources_never_use_an_Elite_namespace()
    {
        var root = Path.Combine(RepoRoot(), "src", "OrbitOS.App");
        var offenders = Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".axaml", StringComparison.Ordinal))
            .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(p => p is "obj" or "bin"))
            .Where(f =>
            {
                var text = File.ReadAllText(f);
                return text.Contains("using EDNexus", StringComparison.Ordinal)
                       || text.Contains("EDNexus.Core.", StringComparison.Ordinal)
                       || text.Contains("EDNexus.App.", StringComparison.Ordinal)
                       || text.Contains("SignalThread.Elite", StringComparison.Ordinal);
            })
            .Select(f => Path.GetRelativePath(root, f))
            .ToList();
        Assert.Empty(offenders);
    }

    /// <summary>The app's own .cs files (path from its folder, with '/') whose code matches, comments left out.</summary>
    private static List<string> SourcesWith(string pattern)
    {
        var root = Path.Combine(RepoRoot(), "src", "OrbitOS.App");
        return [.. Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
            .Where(f => !f.Split('/').Any(p => p is "obj" or "bin"))
            .Where(f => File.ReadLines(Path.Combine(root, f)).Any(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal) && Regex.IsMatch(l, pattern)))
            .Order(StringComparer.Ordinal)];
    }

    [Fact]
    public void Services_and_settings_know_nothing_of_the_views_and_their_models()
        => Assert.DoesNotContain(SourcesWith(@"\bOrbitOS\.App\.View(Model)?s\b|\b\w+ViewModel\b"),
            f => f.StartsWith("Services/", StringComparison.Ordinal) || f.StartsWith("Settings/", StringComparison.Ordinal));

    [Fact]
    public void Only_the_session_s_feeds_read_the_game()
        => Assert.Equal(["Services/GameFeeds.cs", "Services/GameLogFeed.cs"], SourcesWith(@"\b(ScTelemetryClient|GameLogTailer)\b"));

    /// <summary>A client made elsewhere could ask without the player's permission.</summary>
    [Fact]
    public void Community_clients_are_made_in_one_place_and_cards_get_them_with_the_permission()
    {
        Assert.Equal(["Services/CommunityClients.cs"], SourcesWith(@"\bnew (ScWikiClient|UexClient)\b"));
        // What a card is given to ask with (a client, or a function that ends in an answer) comes with the gate to ask through.
        var cards = typeof(OrbitOSApp).Assembly.GetTypes()
            .Where(t => t.Name.EndsWith("ViewModel", StringComparison.Ordinal) && t != typeof(ScTradeLogViewModel))   // it has a permission of its own
            .SelectMany(t => t.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            .Where(c => c.GetParameters().Any(p => typeof(Delegate).IsAssignableFrom(p.ParameterType)
                && p.ParameterType.GetMethod("Invoke")!.ReturnType is { IsGenericType: true } r && r.GetGenericTypeDefinition() == typeof(Task<>)))
            .ToList();
        Assert.NotEmpty(cards);
        Assert.All(cards, c => Assert.Contains(c.GetParameters(), p => p.ParameterType == typeof(OnlineLookups)));
    }

    /// <summary>Each place that can cancel something is a lifetime to think about; the cards use the session's and the lookups'.</summary>
    [Fact]
    public void Cards_have_no_lifetimes_of_their_own()
        => Assert.DoesNotContain(SourcesWith(@"\bCancellationTokenSource\b"), f => f.StartsWith("ViewModels/", StringComparison.Ordinal));

    [Fact]
    public void Only_one_place_reads_and_writes_the_secret_store()
        => Assert.Equal(["Bootstrap.cs", "Settings/AppSecrets.cs"], SourcesWith(@"\bISecretStore\b"));
}
