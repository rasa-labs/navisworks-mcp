using NavisworksMcp.Server;
using NavisworksMcp.Server.Tools;
using ModelContextProtocol.Protocol;

ServerOptions options;
try
{
    options = ServerOptions.Parse(args);
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex.Message);
    Console.Error.WriteLine(ServerOptions.Usage);
    return 2;
}

if (options.ShowHelp)
{
    Console.Error.WriteLine(ServerOptions.Usage);
    return 0;
}

return options.Http ? await RunHttpAsync(options) : await RunStdioAsync(options);

static async Task<int> RunStdioAsync(ServerOptions options)
{
    var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = [] });
    // stdout carries the MCP protocol: all logging goes to stderr.
    builder.Logging.ClearProviders();
    builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
    builder.Logging.SetMinimumLevel(LogLevel.Warning);

    ConfigureMcp(builder.Services, options).WithStdioServerTransport();
    await builder.Build().RunAsync();
    return 0;
}

static async Task<int> RunHttpAsync(ServerOptions options)
{
    if (string.IsNullOrEmpty(options.ApiKey) && !options.AllowAnonymous)
    {
        Console.Error.WriteLine($"HTTP mode needs an API key in environment variable {NavisworksMcp.Shared.Protocol.ApiKeyEnvVar} (or --allow-anonymous for local testing).");
        return 2;
    }

    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = [] });
    builder.Logging.SetMinimumLevel(LogLevel.Information);
    builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
    // Only reachable from this PC; the Dev Tunnel forwards public HTTPS traffic to it.
    builder.WebHost.UseUrls($"http://127.0.0.1:{options.Port}");

    ConfigureMcp(builder.Services, options).WithHttpTransport(o => o.Stateless = true);

    var app = builder.Build();
    app.UseApiKeyAuth(options);
    app.MapGet("/health", () => Results.Ok(new { status = "ok", server = "navisworks-mcp" }));
    app.MapMcp("/mcp");

    app.Logger.LogInformation("Navisworks MCP listening on http://127.0.0.1:{Port}/mcp (pipe: {Pipe})", options.Port, options.Pipe ?? "auto");
    await app.RunAsync();
    return 0;
}

static IMcpServerBuilder ConfigureMcp(IServiceCollection services, ServerOptions options)
{
    services.AddSingleton(options);
    services.AddSingleton<NavisworksConnection>();

    var mcp = services
        .AddMcpServer(o =>
        {
            o.ServerInfo = new Implementation
            {
                Name = "navisworks-mcp",
                Title = "Navisworks",
                Version = typeof(ServerOptions).Assembly.GetName().Version?.ToString(3) ?? "0.1.0",
            };
            o.ServerInstructions = ServerInstructions.Text;
        })
        .WithTools<SessionTools>()
        .WithTools<ModelTools>()
        .WithTools<VisualTools>()
        .WithTools<ClashTools>()
        .WithTools<DocumentTools>();

    if (!options.Http) mcp.WithTools<LocalTools>();          // launching apps only makes sense on the same PC
    if (!options.Http || options.AllowCode) mcp.WithTools<CodeTools>();
    return mcp;
}
