using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace NavisworksMcp.Server.Tools;

internal static class ItemArgs
{
    public const string Ids = "Item ids returned by other tools (e.g. search_items).";
    public const string Set = "Name or 'Folder/Name' path of a selection set or search set.";
    public const string UseSelection = "Use the items currently selected in Navisworks.";
    public const string Limit = "Max results to return (paging).";
    public const string Offset = "Number of results to skip (paging).";
    public const string Folder = "Folder path to list, e.g. 'Clashes/Level 1'. Omit for the top level.";
    public const string NameContains = "Only entries whose name contains this text (case-insensitive). Searches all subfolders.";
    public const string Recursive = "Include all subfolders. Default: false, or true when nameContains is set.";
}

[McpServerToolType]
public sealed class SessionTools(NavisworksConnection nw, ServerOptions options)
{
    [McpServerTool(Name = "get_status", ReadOnly = true, Title = "Navisworks status")]
    [Description("Check that Navisworks is running and reachable: version, open document, model count, this client's permission level.")]
    public async Task<string> GetStatus(CancellationToken ct)
    {
        object? navisworks;
        string? error = null;
        try { navisworks = await nw.CallAsync("get_status", null, ct, TimeSpan.FromSeconds(15)); }
        catch (McpException ex) { navisworks = null; error = ex.Message; }

        return JsonSerializer.Serialize(new
        {
            server = new { mode = options.Http ? "http" : "stdio", clientType = options.ClientType, fixedPipe = options.Pipe },
            instances = nw.DiscoverInstances().Count,
            selectedPid = nw.SelectedPid,
            navisworks,
            error,
        }, NavisworksConnection.JsonOptions);
    }

    [McpServerTool(Name = "list_instances", ReadOnly = true, Title = "List Navisworks instances")]
    [Description("List running Navisworks instances that have the MCP plugin loaded (e.g. 2026 and 2027 side by side).")]
    public string ListInstances() =>
        JsonSerializer.Serialize(new { selectedPid = nw.SelectedPid, instances = nw.DiscoverInstances() }, NavisworksConnection.JsonOptions);

    [McpServerTool(Name = "select_instance", Title = "Select Navisworks instance")]
    [Description("Direct all following calls to the Navisworks instance with this process id (from list_instances).")]
    public string SelectInstance([Description("Process id from list_instances")] int pid) =>
        JsonSerializer.Serialize(new { selected = nw.SelectInstance(pid) }, NavisworksConnection.JsonOptions);

    [McpServerTool(Name = "get_job_status", ReadOnly = true, Title = "Job status")]
    [Description("Check a long-running job (clash run, file open) started by another tool.")]
    public Task<string> GetJobStatus(
        [Description("jobId returned by the tool that started the job")] string jobId,
        [Description("Seconds to wait for completion before answering (0-120)")] int? waitSeconds = null,
        CancellationToken ct = default) =>
        nw.CallJsonAsync("get_job_status", new { jobId, waitSeconds = Math.Clamp(waitSeconds ?? 0, 0, 120) }, ct);
}
