using OrbitOS.App.Services;

namespace OrbitOS.App.Tests;

/// <summary>OrbitOS has its own repository, site and privacy policy, and every place that names one agrees (ADR 0002).</summary>
public class OwnRepositoryTests
{
    private const string Repository = "https://github.com/Signal-Thread/OrbitOS";
    private const string Site = "https://signal-thread.github.io/OrbitOS/";

    private static string Read(string path)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "OrbitOS.slnx"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(dir!.FullName, path)).ReplaceLineEndings("\n");
    }

    [Fact]
    public void The_app_updates_from_its_own_repository()
    {
        Assert.Equal("Signal-Thread/OrbitOS", OrbitOSApp.Identity.Repository);
        Assert.Equal(Repository + "/releases", ScDiscordPresenceMapper.GetOrbitOSButton.Url);
    }

    [Theory]
    [InlineData("docs/index.html", "")]
    [InlineData("docs/privacy.html", "privacy.html")]
    [InlineData("docs/terms.html", "terms.html")]
    public void Each_page_is_published_at_its_own_address(string file, string page)
    {
        var html = Read(file);
        Assert.Contains($"<link rel=\"canonical\" href=\"{Site}{page}\">", html);
        Assert.Contains($"<loc>{Site}{page}</loc>", Read("docs/sitemap.xml"));
        Assert.Contains(OrbitOSApp.Disclaimer, html);
    }

    [Fact]
    public void The_privacy_policy_has_one_address()
    {
        var address = OrbitOSApp.Identity.PrivacyPolicyUrl;
        Assert.Equal(Site + "privacy.html", address);
        Assert.Contains($"\nPrivacyUrl: {address}\n",
            Read("packaging/winget/SignalThread.OrbitOS/SignalThread.OrbitOS.locale.en-US.yaml"));
        Assert.Contains($"<{address}>", Read("docs/ORBITOS.md"));
        Assert.Contains("Click=\"OnOpenPrivacyPolicy\"", Read("src/OrbitOS.App/Views/SettingsWindow.axaml"));
    }

    [Fact]
    public void The_installer_shows_a_privacy_summary_with_the_address()
    {
        Assert.Contains("\nInfoBeforeFile=orbitos-privacy.txt", Read("installer/windows/orbitos.iss"));
        var summary = Read("installer/windows/orbitos-privacy.txt");
        Assert.Contains(OrbitOSApp.Identity.PrivacyPolicyUrl, summary);
        Assert.True(summary.All(char.IsAscii), "Inno reads a .txt without a BOM in the system code page: keep it ASCII.");
    }

    [Theory]
    [InlineData("installer/windows/orbitos.iss")]
    [InlineData("packaging/winget/SignalThread.OrbitOS/SignalThread.OrbitOS.installer.yaml")]
    [InlineData("packaging/flatpak/io.github.Signal_Thread.OrbitOS.metainfo.xml")]
    [InlineData("packaging/flatpak/add-release.sh")]
    public void Packaging_links_to_the_new_repository(string file)
        => Assert.Contains(Repository, Read(file));

    [Theory]
    [InlineData("docs/ORBITOS.md")]
    [InlineData("docs/STAR_CITIZEN.md")]
    [InlineData("docs/privacy.html")]
    [InlineData("installer/windows/orbitos-privacy.txt")]
    public void The_privacy_texts_mention_the_feedback_form(string file)
        => Assert.Contains("feedback form", Read(file), StringComparison.OrdinalIgnoreCase);

    /// <summary>Everything a user can read before installing carries the summary, a way to the policy and the support address.</summary>
    [Theory]
    [InlineData("installer/windows/orbitos-privacy.txt")]
    [InlineData("packaging/winget/SignalThread.OrbitOS/SignalThread.OrbitOS.locale.en-US.yaml")]
    [InlineData("packaging/flatpak/io.github.Signal_Thread.OrbitOS.metainfo.xml")]
    [InlineData(".github/workflows/release.yml")]
    public void What_is_read_before_installing_has_the_summary_and_the_support_address(string file)
    {
        var text = Read(file);
        Assert.Contains("privacy", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Crash reports", text);
        Assert.Contains("usage statistics", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(OrbitOSApp.Identity.PrivacyPolicyUrl, text);
        Assert.Contains("support@signal-and-thread.com", text);
    }

    [Fact]
    public void The_support_address_is_where_the_flatpak_contact_link_leads()
    {
        Assert.Contains($"<url type=\"contact\">{OrbitOSApp.Identity.PrivacyPolicyUrl}#contact</url>",
            Read("packaging/flatpak/io.github.Signal_Thread.OrbitOS.metainfo.xml"));
        var policy = Read("docs/privacy.html");
        Assert.Contains("support@signal-and-thread.com", policy[policy.IndexOf("id=\"contact\"", StringComparison.Ordinal)..]);
    }
}
