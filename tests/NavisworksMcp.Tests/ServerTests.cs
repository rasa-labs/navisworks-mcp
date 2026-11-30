using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using NavisworksMcp.Server;
using Microsoft.AspNetCore.Http;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace NavisworksMcp.Tests;

public class ApiKeyAuthTests
{
    [Fact]
    public void Accepts_XApiKey_And_Bearer_Rejects_Others()
    {
        var headers = new HeaderDictionary { ["X-API-Key"] = "secret" };
        Assert.True(ApiKeyAuth.IsAuthorized(headers, "secret"));

        Assert.True(ApiKeyAuth.IsAuthorized(new HeaderDictionary { ["Authorization"] = "Bearer secret" }, "secret"));
        Assert.False(ApiKeyAuth.IsAuthorized(new HeaderDictionary { ["X-API-Key"] = "wrong" }, "secret"));
        Assert.False(ApiKeyAuth.IsAuthorized(new HeaderDictionary(), "secret"));
        Assert.False(ApiKeyAuth.IsAuthorized(headers, null)); // no key configured = never authorized
    }
}

public class ServerOptionsTests
{
    [Fact]
    public void Defaults_To_Stdio()
    {
        var o = ServerOptions.Parse([]);
        Assert.False(o.Http);
        Assert.Equal("local", o.ClientType);
    }

    [Fact]
    public void Parses_Http_Options()
    {
        var o = ServerOptions.Parse(["--http", "--port", "6000", "--pipe", "p1", "--no-images", "--allow-code"]);
        Assert.True(o.Http);
        Assert.Equal(6000, o.Port);
        Assert.Equal("p1", o.Pipe);
        Assert.True(o.NoImages);
        Assert.True(o.AllowCode);
        Assert.Equal("remote", o.ClientType);
    }

    [Fact]
    public void Rejects_Unknown_Argument() => Assert.Throws<ArgumentException>(() => ServerOptions.Parse(["--bogus"]));
}

public class NavisworksConnectionTests
{
    [Fact]
    public async Task Forwards_Command_Args_And_Client_Type()
    {
        await using var plugin = new FakePlugin();
        using var nw = new NavisworksConnection(new ServerOptions { Pipe = plugin.PipeName, Http = true });

        var result = await nw.CallAsync("get_model_info", new { limit = 5, ids = new[] { "0:a" } });

        Assert.Equal("get_model_info", result.GetProperty("echo").GetString());
        Assert.Equal("remote", result.GetProperty("client").GetString());
        Assert.Equal(5, result.GetProperty("args").GetProperty("limit").GetInt32());
    }

    [Fact]
    public async Task Plugin_Error_Becomes_McpException()
    {
        await using var plugin = new FakePlugin();
        using var nw = new NavisworksConnection(new ServerOptions { Pipe = plugin.PipeName });
        var ex = await Assert.ThrowsAsync<McpException>(() => nw.CallAsync("fail"));
        Assert.Equal("Simulated failure", ex.Message);

        // Connection still usable afterwards
        var ok = await nw.CallAsync("get_status");
        Assert.Equal("get_status", ok.GetProperty("echo").GetString());
    }

    [Fact]
    public async Task No_Instance_Gives_Helpful_Error()
    {
        var emptyDir = Directory.CreateTempSubdirectory("nwmcp-empty").FullName;
        using var nw = new NavisworksConnection(new ServerOptions { InstancesDirectory = emptyDir });
        var ex = await Assert.ThrowsAsync<McpException>(() => nw.CallAsync("get_status"));
        Assert.Contains("Navisworks is not running", ex.Message);
    }

    [Fact]
    public async Task Discovers_Live_Instances_And_Removes_Stale_Ones()
    {
        await using var plugin = new FakePlugin();
        var dir = Directory.CreateTempSubdirectory("nwmcp-inst").FullName;
        var me = Environment.ProcessId;
        File.WriteAllText(Path.Combine(dir, me + ".json"),
            JsonSerializer.Serialize(new { pid = me, pipe = plugin.PipeName, navisworksVersion = "2027", startedAt = "2026-11-30T10:00:00" }));
        var stale = Path.Combine(dir, "999999.json");
        File.WriteAllText(stale, JsonSerializer.Serialize(new { pid = 999999, pipe = "gone" }));

        using var nw = new NavisworksConnection(new ServerOptions { InstancesDirectory = dir });
        var instances = nw.DiscoverInstances();

        Assert.Single(instances);
        Assert.Equal("2027", instances[0].NavisworksVersion);
        Assert.False(File.Exists(stale));
        var result = await nw.CallAsync("list_viewpoints");
        Assert.Equal("list_viewpoints", result.GetProperty("echo").GetString());
    }
}

/// <summary>Runs the real server executable against the fake plugin, over stdio and over HTTP.</summary>
public class EndToEndTests
{
    private static string ServerDll =>
        Path.Combine(AppContext.BaseDirectory, "NavisworksMcp.Server.dll");

    [Fact]
    public async Task Stdio_Lists_Tools_And_Calls_Them()
    {
        await using var plugin = new FakePlugin();
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Command = "dotnet",
            Arguments = [ServerDll, "--stdio", "--pipe", plugin.PipeName],
            Name = "navisworks-mcp",
        });
        await using var client = await McpClient.CreateAsync(transport);

        var tools = await client.ListToolsAsync();
        var names = tools.Select(t => t.Name).ToHashSet();
        Assert.Contains("get_clash_summary", names);
        Assert.Contains("launch_navisworks", names);        // local-only tool present in stdio
        Assert.Contains("execute_navisworks_code", names);

        var result = await client.CallToolAsync("search_items", new Dictionary<string, object?>
        {
            ["conditions"] = new[] { new { category = "Element", property = "Category", @operator = "equals", value = "Walls" } },
            ["limit"] = 10,
        });
        var text = Assert.IsType<TextContentBlock>(result.Content[0]).Text;
        using var json = JsonDocument.Parse(text);
        Assert.Equal("search_items", json.RootElement.GetProperty("echo").GetString());
        Assert.Equal("local", json.RootElement.GetProperty("client").GetString());
        Assert.Equal("Walls", json.RootElement.GetProperty("args").GetProperty("conditions")[0].GetProperty("value").GetString());

        var image = await client.CallToolAsync("get_view_image", new Dictionary<string, object?>());
        Assert.Contains(image.Content, c => c is ImageContentBlock);

        var error = await client.CallToolAsync("set_viewpoint", new Dictionary<string, object?> { ["name"] = "missing" });
        Assert.True(error.IsError);
        Assert.Contains("not found", Assert.IsType<TextContentBlock>(error.Content[0]).Text);
    }

    [Fact]
    public async Task Http_Requires_ApiKey_And_Hides_Local_Tools()
    {
        await using var plugin = new FakePlugin();
        var port = FreePort();
        const string key = "test-key-123";

        var psi = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var a in new[] { ServerDll, "--http", "--port", port.ToString(), "--pipe", plugin.PipeName }) psi.ArgumentList.Add(a);
        psi.Environment["NAVISWORKS_MCP_API_KEY"] = key;
        using var server = Process.Start(psi)!;
        try
        {
            var baseUrl = $"http://127.0.0.1:{port}";
            using var http = new HttpClient();
            await WaitForHealth(http, baseUrl + "/health");

            // No key -> 401
            var unauthorized = await http.PostAsync(baseUrl + "/mcp", new StringContent("{}", System.Text.Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);

            // With key -> MCP works (this is what Copilot Studio does)
            var transport = new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri(baseUrl + "/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = new Dictionary<string, string> { ["X-API-Key"] = key },
            });
            await using var client = await McpClient.CreateAsync(transport);

            var names = (await client.ListToolsAsync()).Select(t => t.Name).ToHashSet();
            Assert.Contains("get_clash_summary", names);
            Assert.DoesNotContain("launch_navisworks", names);
            Assert.DoesNotContain("execute_navisworks_code", names);

            var result = await client.CallToolAsync("get_clash_summary", new Dictionary<string, object?>());
            using var json = JsonDocument.Parse(Assert.IsType<TextContentBlock>(result.Content[0]).Text);
            Assert.Equal("remote", json.RootElement.GetProperty("client").GetString());

            // Plugin errors surface as tool errors with the plugin's message
            var failing = await client.CallToolAsync("set_viewpoint", new Dictionary<string, object?> { ["name"] = "missing" });
            Assert.True(failing.IsError);
            Assert.Contains("not found", Assert.IsType<TextContentBlock>(failing.Content[0]).Text);
        }
        finally
        {
            try { server.Kill(true); } catch { }
        }
    }

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    private static async Task WaitForHealth(HttpClient http, string url)
    {
        for (int i = 0; i < 60; i++)
        {
            try
            {
                if ((await http.GetAsync(url)).IsSuccessStatusCode) return;
            }
            catch (HttpRequestException) { }
            await Task.Delay(250);
        }
        throw new TimeoutException("Server did not start.");
    }
}
