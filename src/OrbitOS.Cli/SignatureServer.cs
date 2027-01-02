using System.ComponentModel;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;
using OrbitOS.Core;

namespace OrbitOS.Cli;

/// <summary>
/// EXPERIMENTAL. Lets an AI assistant on this PC look up radar signatures, over the Model Context Protocol. It serves a
/// fixed table: nothing from the telemetry or Game.log, and no game actions.
/// </summary>
internal static class SignatureServer
{
    private const int DefaultPort = 2944;
    private const string TokenVariable = "ORBITOS_MCP_TOKEN";

    public static async Task<int> RunAsync(string[] args, int at)
    {
        var port = DefaultPort;
        if (at + 1 < args.Length && !(int.TryParse(args[at + 1], out port) && port is > 0 and <= IPEndPoint.MaxPort))
        {
            Console.Error.WriteLine("Usage error: --mcp takes a port from 1 to 65535.");
            return 2;
        }
        if (Environment.GetEnvironmentVariable(TokenVariable) is not { Length: > 0 } token)
        {
            Console.Error.WriteLine($"Usage error: --mcp needs a token of your choice in {TokenVariable}. Give the assistant the same one.");
            return 2;
        }
        await using var server = Create(token, port);
        try
        {
            await server.RunAsync();
        }
        catch (IOException ex)
        {
            Console.Error.WriteLine($"Could not listen on port {port}: {ex.Message}");
            return 1;
        }
        return 0;
    }

    /// <summary>The server, not started yet.</summary>
    /// <param name="token">What a caller must send as its bearer token.</param>
    /// <param name="port">Port on 127.0.0.1; 0 for any free one.</param>
    internal static WebApplication Create(string token, int port)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.ConfigureKestrel(o => o.Listen(IPAddress.Loopback, port));
        // Stateless, because Wingman AI opens a new connection for every call.
        builder.Services.AddMcpServer().WithHttpTransport(o => o.Stateless = true).WithTools<Tools>();

        var app = builder.Build();
        var expected = Encoding.UTF8.GetBytes($"Bearer {token}");
        app.Use(async (context, next) =>
        {
            if (CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(context.Request.Headers.Authorization.ToString()), expected)) await next(context);
            else context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        });
        app.MapMcp("/mcp");
        return app;
    }

    private sealed class Tools
    {
        [McpServerTool(Name = "identify_signature", ReadOnly = true, OpenWorld = false)]
        [Description("Star Citizen mining and salvage: what a radar or scanner signature (RS number) is. Returns the ore or wreck and how many, such as \"Aluminum × 4\" for 4 rocks of aluminum.")]
        public static string IdentifySignature([Description("The number on the scanner, such as 17140.")] int signature)
        {
            var number = signature.ToString("N0", CultureInfo.InvariantCulture);
            IReadOnlyList<string> found = [.. ScSignatures.Rocks(signature), .. ScSignatures.Wrecks(signature)];
            return found.Count == 0
                ? $"Nothing known has the signature {number}. A cluster of different ores doesn't fit a single one."
                : $"{number} can be {string.Join(" or ", found)}. These are community values from December 2026, and a game patch can change them.";
        }
    }
}
