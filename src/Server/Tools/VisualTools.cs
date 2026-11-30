using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace NavisworksMcp.Server.Tools;

[McpServerToolType]
public sealed class VisualTools(NavisworksConnection nw, ServerOptions options)
{
    [McpServerTool(Name = "select_items", Idempotent = true, Title = "Select items")]
    [Description("Select items in Navisworks (replaces the selection unless add=true).")]
    public Task<string> SelectItems(
        [Description(ItemArgs.Ids)] string[]? ids = null,
        [Description(ItemArgs.Set)] string? set = null,
        [Description("Add to the current selection instead of replacing it")] bool? add = null,
        CancellationToken ct = default) =>
        nw.CallJsonAsync("select_items", new { ids, set, add }, ct);

    [McpServerTool(Name = "clear_selection", Idempotent = true, Title = "Clear selection")]
    [Description("Deselect everything.")]
    public Task<string> ClearSelection(CancellationToken ct) => nw.CallJsonAsync("clear_selection", null, ct);

    [McpServerTool(Name = "hide_items", Idempotent = true, Title = "Hide items")]
    [Description("Hide (or unhide with hidden=false) the given items.")]
    public Task<string> HideItems(
        [Description(ItemArgs.Ids)] string[]? ids = null,
        [Description(ItemArgs.Set)] string? set = null,
        [Description(ItemArgs.UseSelection)] bool? useCurrentSelection = null,
        [Description("true = hide (default), false = unhide")] bool? hidden = null,
        CancellationToken ct = default) =>
        nw.CallJsonAsync("hide_items", new { ids, set, useCurrentSelection, hidden }, ct);

    [McpServerTool(Name = "unhide_all", Idempotent = true, Title = "Unhide all")]
    [Description("Make every item visible again.")]
    public Task<string> UnhideAll(CancellationToken ct) => nw.CallJsonAsync("unhide_all", null, ct);

    [McpServerTool(Name = "isolate_items", Idempotent = true, Title = "Isolate items")]
    [Description("Hide everything except the given items (like Hide Unselected) and zoom to them.")]
    public Task<string> IsolateItems(
        [Description(ItemArgs.Ids)] string[]? ids = null,
        [Description(ItemArgs.Set)] string? set = null,
        [Description(ItemArgs.UseSelection)] bool? useCurrentSelection = null,
        [Description("Zoom to the isolated items (default true)")] bool? zoom = null,
        CancellationToken ct = default) =>
        nw.CallJsonAsync("isolate_items", new { ids, set, useCurrentSelection, zoom }, ct);

    [McpServerTool(Name = "color_items", Idempotent = true, Title = "Color items")]
    [Description("Override the color (and optionally transparency) of items. Use reset_colors to undo.")]
    public Task<string> ColorItems(
        [Description("'#RRGGBB' or a color name like 'red', 'orange', 'green'")] string color,
        [Description(ItemArgs.Ids)] string[]? ids = null,
        [Description(ItemArgs.Set)] string? set = null,
        [Description(ItemArgs.UseSelection)] bool? useCurrentSelection = null,
        [Description("Transparency 0-100 percent (optional)")] double? transparency = null,
        CancellationToken ct = default) =>
        nw.CallJsonAsync("color_items", new { color, ids, set, useCurrentSelection, transparency }, ct);

    [McpServerTool(Name = "reset_colors", Idempotent = true, Title = "Reset colors")]
    [Description("Remove color/transparency overrides from the given items, or from all items when none are given.")]
    public Task<string> ResetColors(
        [Description(ItemArgs.Ids)] string[]? ids = null,
        [Description(ItemArgs.Set)] string? set = null,
        CancellationToken ct = default) =>
        nw.CallJsonAsync("reset_colors", new { ids, set }, ct);

    [McpServerTool(Name = "zoom_to_items", Idempotent = true, Title = "Zoom to items")]
    [Description("Zoom the view to the given items (and select them unless select=false).")]
    public Task<string> ZoomToItems(
        [Description(ItemArgs.Ids)] string[]? ids = null,
        [Description(ItemArgs.Set)] string? set = null,
        [Description(ItemArgs.UseSelection)] bool? useCurrentSelection = null,
        [Description("Also select the items (default true)")] bool? select = null,
        CancellationToken ct = default) =>
        nw.CallJsonAsync("zoom_to_items", new { ids, set, useCurrentSelection, select }, ct);

    [McpServerTool(Name = "set_viewpoint", Idempotent = true, Title = "Go to viewpoint")]
    [Description("Switch the view to a saved viewpoint.")]
    public Task<string> SetViewpoint(
        [Description("Viewpoint name or 'Folder/Name' path from list_viewpoints")] string name,
        CancellationToken ct = default) =>
        nw.CallJsonAsync("set_viewpoint", new { name }, ct);

    [McpServerTool(Name = "save_viewpoint", Title = "Save viewpoint")]
    [Description("Save the current view as a new viewpoint.")]
    public Task<string> SaveViewpoint([Description("Name for the new viewpoint")] string name, CancellationToken ct = default) =>
        nw.CallJsonAsync("save_viewpoint", new { name }, ct);

    [McpServerTool(Name = "get_view_image", ReadOnly = true, Title = "Screenshot")]
    [Description("Render the current Navisworks view as a PNG image (also saved to a file on the user's PC).")]
    public async Task<CallToolResult> GetViewImage(
        [Description("Width in pixels (default 1280, max 2560)")] int? width = null,
        [Description("Height in pixels (default 720, max 1600)")] int? height = null,
        CancellationToken ct = default)
    {
        var result = await nw.CallAsync("get_view_image", new { width, height }, ct);
        var file = result.GetProperty("file").GetString();
        var w = result.GetProperty("width").GetInt32();
        var h = result.GetProperty("height").GetInt32();
        var summary = JsonSerializer.Serialize(new { file, width = w, height = h });

        var content = new List<ContentBlock> { new TextContentBlock { Text = summary } };
        if (!options.NoImages && result.TryGetProperty("base64", out var b64) && b64.GetString() is { Length: > 0 } data)
            content.Add(ImageContentBlock.FromBytes(Convert.FromBase64String(data), "image/png"));

        return new CallToolResult { Content = content };
    }
}
