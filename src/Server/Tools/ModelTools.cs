using System.ComponentModel;
using ModelContextProtocol.Server;

namespace NavisworksMcp.Server.Tools;

public sealed class SearchConditionInput
{
    [Description("Property category as shown in Navisworks Properties, e.g. 'Element', 'Item', 'IFC', 'Revit Type'.")]
    public string Category { get; set; } = "";

    [Description("Property name within the category, e.g. 'Category', 'Name', 'Type'. Omit to test only that the category exists.")]
    public string? Property { get; set; }

    [Description("One of: has_category, has_property, not_has_property, equals, not_equals, contains, wildcard (* and ?), less_than, less_or_equal, greater_than, greater_or_equal. Default: has_property (or has_category without property).")]
    public string? Operator { get; set; }

    [Description("Value to compare with. Numbers for numeric operators.")]
    public string? Value { get; set; }

    [Description("Ignore upper/lower case (default true).")]
    public bool? IgnoreCase { get; set; }

    [Description("Start a new OR group with this condition (conditions are otherwise combined with AND).")]
    public bool? Or { get; set; }
}

[McpServerToolType]
public sealed class ModelTools(NavisworksConnection nw)
{
    [McpServerTool(Name = "get_model_info", ReadOnly = true, Title = "Model info")]
    [Description("Open document: title, file, units, loaded models (NWC/NWD/IFC/RVT...), counts of sets, viewpoints and clash tests, overall bounding box.")]
    public Task<string> GetModelInfo(CancellationToken ct) => nw.CallJsonAsync("get_model_info", null, ct);

    [McpServerTool(Name = "get_selection_tree", ReadOnly = true, Title = "Selection tree")]
    [Description("Browse the Navisworks selection tree. Without id: the loaded models. With id: the children of that item.")]
    public Task<string> GetSelectionTree(
        [Description("Parent item id; omit for the model roots")] string? id = null,
        [Description("Levels to expand (1-4, default 1)")] int? depth = null,
        [Description(ItemArgs.Limit)] int? limit = null,
        [Description(ItemArgs.Offset)] int? offset = null,
        CancellationToken ct = default) =>
        nw.CallJsonAsync("get_selection_tree", new { id, depth, limit, offset }, ct);

    [McpServerTool(Name = "get_item_properties", ReadOnly = true, Title = "Item properties")]
    [Description("All properties (by category) of the given items. Use 'categories' to keep the answer small.")]
    public Task<string> GetItemProperties(
        [Description(ItemArgs.Ids)] string[]? ids = null,
        [Description(ItemArgs.Set)] string? set = null,
        [Description(ItemArgs.UseSelection)] bool? useCurrentSelection = null,
        [Description("Only these property categories, e.g. ['Element','Item']")] string[]? categories = null,
        [Description("Max items (default 20)")] int? limit = null,
        CancellationToken ct = default) =>
        nw.CallJsonAsync("get_item_properties", new { ids, set, useCurrentSelection, categories, limit }, ct);

    [McpServerTool(Name = "search_items", ReadOnly = true, Title = "Search items")]
    [Description("Find model items by property conditions (like Navisworks Find Items). Returns ids for other tools. Example: [{category:'Element', property:'Category', operator:'equals', value:'Walls'}].")]
    public Task<string> SearchItems(
        [Description("Conditions, combined with AND (use or=true to start an OR group)")] SearchConditionInput[] conditions,
        [Description("Only search inside this selection/search set")] string? withinSet = null,
        [Description("Also select the results in Navisworks")] bool? select = null,
        [Description("Include the selection-tree path of each item")] bool? includePath = null,
        [Description(ItemArgs.Limit)] int? limit = null,
        [Description(ItemArgs.Offset)] int? offset = null,
        CancellationToken ct = default) =>
        nw.CallJsonAsync("search_items", new { conditions, set = withinSet, select, includePath, limit, offset }, ct);

    [McpServerTool(Name = "get_current_selection", ReadOnly = true, Title = "Current selection")]
    [Description("Items the user has currently selected in Navisworks.")]
    public Task<string> GetCurrentSelection(
        [Description(ItemArgs.Limit)] int? limit = null,
        [Description(ItemArgs.Offset)] int? offset = null,
        CancellationToken ct = default) =>
        nw.CallJsonAsync("get_current_selection", new { limit, offset }, ct);

    [McpServerTool(Name = "get_bounding_box", ReadOnly = true, Title = "Bounding box")]
    [Description("Combined bounding box (min/max/center/size, document units) of the given items.")]
    public Task<string> GetBoundingBox(
        [Description(ItemArgs.Ids)] string[]? ids = null,
        [Description(ItemArgs.Set)] string? set = null,
        [Description(ItemArgs.UseSelection)] bool? useCurrentSelection = null,
        CancellationToken ct = default) =>
        nw.CallJsonAsync("get_bounding_box", new { ids, set, useCurrentSelection }, ct);

    [McpServerTool(Name = "list_selection_sets", ReadOnly = true, Title = "List sets")]
    [Description("Browse selection sets and search sets one folder level at a time (folders show a 'children' count). Use 'folder' to open a folder or 'nameContains' to search all folders. Paged, 200 per page.")]
    public Task<string> ListSelectionSets(
        [Description(ItemArgs.Folder)] string? folder = null,
        [Description(ItemArgs.NameContains)] string? nameContains = null,
        [Description(ItemArgs.Recursive)] bool? recursive = null,
        [Description("Also count the items in each returned set (slower on big models)")] bool? includeCounts = null,
        [Description(ItemArgs.Limit)] int? limit = null,
        [Description(ItemArgs.Offset)] int? offset = null,
        CancellationToken ct = default) =>
        nw.CallJsonAsync("list_selection_sets", new { folder, nameContains, recursive, includeCounts, limit, offset }, ct);

    [McpServerTool(Name = "get_set_items", ReadOnly = true, Title = "Items in set")]
    [Description("Items contained in a selection set or search set.")]
    public Task<string> GetSetItems(
        [Description(ItemArgs.Set)] string set,
        [Description("Include the selection-tree path of each item")] bool? includePath = null,
        [Description(ItemArgs.Limit)] int? limit = null,
        [Description(ItemArgs.Offset)] int? offset = null,
        CancellationToken ct = default) =>
        nw.CallJsonAsync("get_set_items", new { set, includePath, limit, offset }, ct);

    [McpServerTool(Name = "list_viewpoints", ReadOnly = true, Title = "List viewpoints")]
    [Description("Browse saved viewpoints one folder level at a time (folders show a 'children' count). Use 'folder' to open a folder or 'nameContains' to search all folders. Paged, 200 per page.")]
    public Task<string> ListViewpoints(
        [Description(ItemArgs.Folder)] string? folder = null,
        [Description(ItemArgs.NameContains)] string? nameContains = null,
        [Description(ItemArgs.Recursive)] bool? recursive = null,
        [Description(ItemArgs.Limit)] int? limit = null,
        [Description(ItemArgs.Offset)] int? offset = null,
        CancellationToken ct = default) =>
        nw.CallJsonAsync("list_viewpoints", new { folder, nameContains, recursive, limit, offset }, ct);

    [McpServerTool(Name = "list_timeliner_tasks", ReadOnly = true, Title = "TimeLiner tasks")]
    [Description("TimeLiner tasks with planned/actual dates, task type and progress.")]
    public Task<string> ListTimelinerTasks(
        [Description(ItemArgs.Limit)] int? limit = null,
        [Description(ItemArgs.Offset)] int? offset = null,
        CancellationToken ct = default) =>
        nw.CallJsonAsync("list_timeliner_tasks", new { limit, offset }, ct);
}
