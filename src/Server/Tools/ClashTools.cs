using System.ComponentModel;
using ModelContextProtocol.Server;

namespace NavisworksMcp.Server.Tools;

[McpServerToolType]
public sealed class ClashTools(NavisworksConnection nw)
{
    private const string TestName = "Clash test name or 'Folder/Name' path from list_clash_tests";
    private const string Statuses = "Filter by status: New, Active, Reviewed, Approved, Resolved";

    [McpServerTool(Name = "list_clash_tests", ReadOnly = true, Title = "List clash tests")]
    [Description("Clash Detective tests with type, tolerance, last run and result counts per status.")]
    public Task<string> ListClashTests(CancellationToken ct) => nw.CallJsonAsync("list_clash_tests", null, ct);

    [McpServerTool(Name = "get_clash_summary", ReadOnly = true, Title = "Clash summary")]
    [Description("Totals over all clash tests: clashes per status, open (New+Active) clashes, per-test counts. Best first call for clash questions.")]
    public Task<string> GetClashSummary(CancellationToken ct) => nw.CallJsonAsync("get_clash_summary", null, ct);

    [McpServerTool(Name = "get_clash_results", ReadOnly = true, Title = "Clash results")]
    [Description("Clash results of one test (sorted by distance): name, status, distance, center point, assignee and both clashing items with ids and paths.")]
    public Task<string> GetClashResults(
        [Description(TestName)] string test,
        [Description(Statuses)] string[]? status = null,
        [Description("Max results (default 50)")] int? limit = null,
        [Description(ItemArgs.Offset)] int? offset = null,
        CancellationToken ct = default) =>
        nw.CallJsonAsync("get_clash_results", new { test, status, limit, offset }, ct);

    [McpServerTool(Name = "run_clash_test", Title = "Run clash test")]
    [Description("Run one clash test, or all tests when test is omitted. Returns the results summary, or a jobId to poll with get_job_status if it takes longer than waitSeconds.")]
    public Task<string> RunClashTest(
        [Description(TestName + "; omit to run all tests")] string? test = null,
        [Description("Seconds to wait before returning a jobId (default 20)")] int? waitSeconds = null,
        CancellationToken ct = default) =>
        nw.CallJsonAsync("run_clash_test", new { test, waitSeconds = Math.Clamp(waitSeconds ?? 20, 0, 120) }, ct);

    [McpServerTool(Name = "zoom_to_clash", Idempotent = true, Title = "Zoom to clash")]
    [Description("Show a clash in the view: apply its viewpoint and select both clashing items.")]
    public Task<string> ZoomToClash(
        [Description(TestName)] string test,
        [Description("Clash name (e.g. 'Clash12') or guid")] string clash,
        CancellationToken ct = default) =>
        nw.CallJsonAsync("zoom_to_clash", new { test, clash }, ct);

    [McpServerTool(Name = "set_clash_status", Title = "Set clash status")]
    [Description("Change the status of clash results.")]
    public Task<string> SetClashStatus(
        [Description(TestName)] string test,
        [Description("Clash names or guids")] string[] clashes,
        [Description("New, Active, Reviewed, Approved or Resolved")] string status,
        CancellationToken ct = default) =>
        nw.CallJsonAsync("set_clash_status", new { test, clashes, status }, ct);

    [McpServerTool(Name = "assign_clash", Title = "Assign clash")]
    [Description("Assign clash results to a person or discipline.")]
    public Task<string> AssignClash(
        [Description(TestName)] string test,
        [Description("Clash names or guids")] string[] clashes,
        [Description("Name to assign to")] string assignee,
        CancellationToken ct = default) =>
        nw.CallJsonAsync("assign_clash", new { test, clashes, assignee }, ct);

    [McpServerTool(Name = "create_clash_test", Title = "Create clash test")]
    [Description("Create a clash test between two selection/search sets.")]
    public Task<string> CreateClashTest(
        [Description("Name of the new test")] string name,
        [Description("Selection A: set name or path")] string setA,
        [Description("Selection B: set name or path")] string setB,
        [Description("Hard (default), HardConservative, Clearance or Duplicate")] string? type = null,
        [Description("Tolerance in document units (default 0)")] double? tolerance = null,
        [Description("Also test selection A against itself")] bool? selfIntersect = null,
        [Description("Run the test right away")] bool? run = null,
        CancellationToken ct = default) =>
        nw.CallJsonAsync("create_clash_test", new { name, setA, setB, type, tolerance, selfIntersect, run }, ct);

    [McpServerTool(Name = "export_clash_report", Title = "Export clash report")]
    [Description("Write clash results to a CSV file (Excel-friendly) on the user's PC and return its path.")]
    public Task<string> ExportClashReport(
        [Description(TestName + "; omit for all tests")] string? test = null,
        [Description(Statuses)] string[]? status = null,
        [Description("Output .csv path (optional; default is the Navisworks MCP output folder)")] string? path = null,
        CancellationToken ct = default) =>
        nw.CallJsonAsync("export_clash_report", new { test, status, path }, ct);
}
