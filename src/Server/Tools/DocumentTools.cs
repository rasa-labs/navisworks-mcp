using System.ComponentModel;
using ModelContextProtocol.Server;

namespace NavisworksMcp.Server.Tools;

[McpServerToolType]
public sealed class DocumentTools(NavisworksConnection nw)
{
    [McpServerTool(Name = "create_selection_set", Title = "Create selection set")]
    [Description("Save the given items as a new selection set.")]
    public Task<string> CreateSelectionSet(
        [Description("Name of the new set")] string name,
        [Description(ItemArgs.Ids)] string[]? ids = null,
        [Description(ItemArgs.UseSelection)] bool? useCurrentSelection = null,
        CancellationToken ct = default) =>
        nw.CallJsonAsync("create_selection_set", new { name, ids, useCurrentSelection }, ct);

    [McpServerTool(Name = "create_search_set", Title = "Create search set")]
    [Description("Save property conditions as a new search set (updates automatically when the model changes).")]
    public Task<string> CreateSearchSet(
        [Description("Name of the new set")] string name,
        [Description("Conditions, same format as search_items")] SearchConditionInput[] conditions,
        CancellationToken ct = default) =>
        nw.CallJsonAsync("create_search_set", new { name, conditions }, ct);

    [McpServerTool(Name = "open_file", Destructive = true, Title = "Open file")]
    [Description("Open an NWD/NWF/NWC/IFC/RVT... file in Navisworks, replacing the current document (unsaved changes are lost).")]
    public Task<string> OpenFile(
        [Description("Full path of the file on the user's PC")] string path,
        [Description("Seconds to wait before returning a jobId (default 25)")] int? waitSeconds = null,
        CancellationToken ct = default) =>
        nw.CallJsonAsync("open_file", new { path, waitSeconds = Math.Clamp(waitSeconds ?? 25, 0, 120) }, ct);

    [McpServerTool(Name = "append_file", Title = "Append file")]
    [Description("Append a model file to the current document.")]
    public Task<string> AppendFile(
        [Description("Full path of the file on the user's PC")] string path,
        [Description("Seconds to wait before returning a jobId (default 25)")] int? waitSeconds = null,
        CancellationToken ct = default) =>
        nw.CallJsonAsync("append_file", new { path, waitSeconds = Math.Clamp(waitSeconds ?? 25, 0, 120) }, ct);

    [McpServerTool(Name = "save_file", Destructive = true, Title = "Save file")]
    [Description("Save the document as .nwf or .nwd (default: its current file name).")]
    public Task<string> SaveFile(
        [Description("Target path ending in .nwf or .nwd (optional)")] string? path = null,
        CancellationToken ct = default) =>
        nw.CallJsonAsync("save_file", new { path }, ct);

    [McpServerTool(Name = "publish_nwd", Title = "Publish NWD")]
    [Description("Publish the document as a .nwd file.")]
    public Task<string> PublishNwd([Description("Target .nwd path")] string path, CancellationToken ct = default) =>
        nw.CallJsonAsync("publish_nwd", new { path }, ct);
}
