using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace NavisworksMcp.Server.Tools;

/// <summary>Only registered in stdio mode: these start programs on the user's PC.</summary>
[McpServerToolType]
public sealed class LocalTools(NavisworksConnection nw)
{
    private static IEnumerable<(string Year, string Product, string Exe)> Installations()
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Autodesk");
        if (!Directory.Exists(root)) yield break;
        foreach (var dir in Directory.EnumerateDirectories(root, "Navisworks *"))
        {
            var exe = Path.Combine(dir, "Roamer.exe");
            if (!File.Exists(exe)) continue;
            var name = Path.GetFileName(dir);                // "Navisworks Manage 2027"
            var year = name.Split(' ').LastOrDefault() ?? "";
            yield return (year, name, exe);
        }
    }

    [McpServerTool(Name = "list_navisworks_installations", ReadOnly = true, Title = "Navisworks installations")]
    [Description("Navisworks versions installed on this PC.")]
    public string ListInstallations() =>
        JsonSerializer.Serialize(Installations().Select(i => new { year = i.Year, product = i.Product, exe = i.Exe }), NavisworksConnection.JsonOptions);

    [McpServerTool(Name = "launch_navisworks", Title = "Launch Navisworks")]
    [Description("Start Navisworks (optionally opening a file) and wait until the MCP plugin is ready.")]
    public async Task<string> LaunchNavisworks(
        [Description("Version year, e.g. '2027' (default: newest installed)")] string? version = null,
        [Description("File to open (optional)")] string? file = null,
        CancellationToken ct = default)
    {
        var installs = Installations().OrderByDescending(i => i.Year).ToList();
        if (installs.Count == 0) throw new McpException("No Navisworks installation found under Program Files\\Autodesk.");
        var install = version == null ? installs[0] : installs.FirstOrDefault(i => i.Year == version);
        if (install.Exe == null) throw new McpException($"Navisworks {version} is not installed. Installed: {string.Join(", ", installs.Select(i => i.Year))}.");
        if (file != null && !File.Exists(file)) throw new McpException($"File not found: {file}");

        var psi = new ProcessStartInfo(install.Exe) { UseShellExecute = true };
        if (file != null) psi.ArgumentList.Add(file);
        using var process = Process.Start(psi) ?? throw new McpException("Could not start Navisworks.");
        var pid = process.Id;

        // Wait for the plugin's discovery file (Navisworks takes a while to start).
        var deadline = DateTime.UtcNow.AddMinutes(3);
        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(2000, ct);
            var instance = nw.DiscoverInstances().FirstOrDefault(i => i.Pid == pid);
            if (instance != null)
            {
                nw.SelectInstance(pid);
                return JsonSerializer.Serialize(new { started = install.Product, pid, ready = true, instance }, NavisworksConnection.JsonOptions);
            }
            if (process.HasExited) throw new McpException("Navisworks exited during startup.");
        }
        return JsonSerializer.Serialize(new
        {
            started = install.Product,
            pid,
            ready = false,
            hint = "Navisworks is still starting or the NavisworksMcp plugin is not installed for this version. Try get_status in a moment.",
        }, NavisworksConnection.JsonOptions);
    }
}

/// <summary>Registered in stdio mode, or in HTTP mode with --allow-code. The plugin also checks its own setting.</summary>
[McpServerToolType]
public sealed class CodeTools(NavisworksConnection nw)
{
    [McpServerTool(Name = "execute_navisworks_code", Destructive = true, Title = "Run C# in Navisworks")]
    [Description("""
        Run a C# method body inside Navisworks for anything the other tools can't do. Disabled unless the Navisworks
        user enabled it in AI / MCP > Settings. C# 5 syntax. Variables: `doc` (Autodesk.Navisworks.Api.Document).
        Namespaces: System, System.Linq, System.Collections.Generic, Autodesk.Navisworks.Api, Autodesk.Navisworks.Api.Clash.
        Return a value to get it back as JSON, e.g. `return doc.Models.RootItemDescendants.Count(i => i.HasGeometry);`
        """)]
    public Task<string> ExecuteCode([Description("C# method body; use `return` to send back a result")] string code, CancellationToken ct = default) =>
        nw.CallJsonAsync("execute_code", new { code }, ct);
}
