using System.Net;
using Microsoft.AspNetCore.Builder;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace OrbitOS.Cli.Tests;

/// <summary>The MCP server as an assistant sees it: over HTTP on this PC, with the SDK's own client.</summary>
public sealed class SignatureServerTests
{
    private const string Token = "right words";

    [Theory]
    [InlineData(17_140, "17,140 can be Aluminum × 4.")]
    [InlineData(12_000, "12,000 can be Ground-vehicle deposit × 3 or Hand-mining deposit × 4 or Salvageable panels × 6.")]
    [InlineData(1, "Nothing known has the signature 1.")]
    public async Task Says_what_a_signature_can_be(int signature, string says)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(ct);
        await using var client = await McpClient.CreateAsync(new HttpClientTransport(new()
        {
            Endpoint = new Uri(Address(server)),
            AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = $"Bearer {Token}" },
        }), cancellationToken: ct);

        Assert.Equal("identify_signature", Assert.Single(await client.ListToolsAsync(cancellationToken: ct)).Name);
        var answer = await client.CallToolAsync("identify_signature", new Dictionary<string, object?> { ["signature"] = signature }, cancellationToken: ct);
        Assert.StartsWith(says, Assert.IsType<TextContentBlock>(Assert.Single(answer.Content)).Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Bearer wrong words")]
    public async Task Refuses_a_caller_without_the_token(string? authorization)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(ct);
        using var http = new HttpClient();
        if (authorization is not null) http.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", authorization);
        using var body = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""");
        using var answer = await http.PostAsync(new Uri(Address(server)), body, ct);
        Assert.Equal(HttpStatusCode.Unauthorized, answer.StatusCode);
    }

    [Fact]
    public async Task Listens_on_this_pc_only()
    {
        await using var server = await StartAsync(TestContext.Current.CancellationToken);
        Assert.StartsWith("http://127.0.0.1:", Assert.Single(server.Urls), StringComparison.Ordinal);
    }

    private static async Task<WebApplication> StartAsync(CancellationToken ct)
    {
        var server = SignatureServer.Create(Token, port: 0);
        await server.StartAsync(ct);
        return server;
    }

    private static string Address(WebApplication server) => server.Urls.Single() + "/mcp";
}
