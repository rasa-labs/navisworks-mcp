using NavisworksMcp.Shared;

namespace NavisworksMcp.Server;

/// <summary>Command-line options. Default is stdio mode (for local clients).</summary>
public sealed class ServerOptions
{
    public bool Http { get; init; }
    public int Port { get; init; } = Protocol.DefaultHttpPort;
    /// <summary>Fixed pipe name (set by the plugin when it starts the HTTP server). Otherwise discovered.</summary>
    public string? Pipe { get; init; }
    public string? ApiKey { get; init; }
    public bool AllowAnonymous { get; init; }
    public bool NoImages { get; init; }
    /// <summary>Expose execute_navisworks_code over HTTP (stdio always exposes it; the plugin still enforces its own setting).</summary>
    public bool AllowCode { get; init; }
    public string InstancesDirectory { get; init; } = Protocol.InstancesDirectory;
    public bool ShowHelp { get; init; }

    public string ClientType => Http ? Protocol.ClientRemote : Protocol.ClientLocal;

    public const string Usage = """
        Navisworks MCP server

          NavisworksMcp.Server.exe [--stdio]          MCP over stdio (Claude Code, Claude Desktop, GitHub Copilot)
          NavisworksMcp.Server.exe --http [options]    MCP over Streamable HTTP at http://127.0.0.1:<port>/mcp
                                                          (Microsoft 365 Copilot / Copilot Studio via Dev Tunnel)
        Options:
          --port <n>            HTTP port (default 5310)
          --pipe <name>         connect to this Navisworks pipe instead of auto-discovery
          --no-images           return screenshots as file paths only
          --allow-code          expose execute_navisworks_code over HTTP
          --allow-anonymous     HTTP without API key (testing only; still bound to 127.0.0.1)
          --instances-dir <d>   discovery directory (testing)

        HTTP mode requires an API key in the environment variable NAVISWORKS_MCP_API_KEY.
        Clients send it as header 'X-API-Key: <key>' or 'Authorization: Bearer <key>'.
        """;

    public static ServerOptions Parse(string[] args)
    {
        bool http = false, anonymous = false, noImages = false, allowCode = false, help = false;
        int port = Protocol.DefaultHttpPort;
        string? pipe = null;
        string instancesDir = Protocol.InstancesDirectory;

        for (int i = 0; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"Missing value after {args[i]}");
            switch (args[i].ToLowerInvariant())
            {
                case "--stdio": http = false; break;
                case "--http": http = true; break;
                case "--port": port = int.Parse(Next()); break;
                case "--pipe": pipe = Next(); break;
                case "--no-images": noImages = true; break;
                case "--allow-code": allowCode = true; break;
                case "--allow-anonymous": anonymous = true; break;
                case "--instances-dir": instancesDir = Next(); break;
                case "-h": case "--help": case "/?": help = true; break;
                default: throw new ArgumentException($"Unknown argument '{args[i]}'. Use --help.");
            }
        }

        return new ServerOptions
        {
            Http = http,
            Port = port,
            Pipe = pipe,
            ApiKey = Environment.GetEnvironmentVariable(Protocol.ApiKeyEnvVar),
            AllowAnonymous = anonymous,
            NoImages = noImages,
            AllowCode = allowCode,
            InstancesDirectory = instancesDir,
            ShowHelp = help,
        };
    }
}
