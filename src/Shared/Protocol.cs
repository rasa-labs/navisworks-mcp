// Shared between the Navisworks plugin (net48) and the MCP server (net8.0).
// Linked as source into both projects so the plugin has no extra assembly to load.
using System;
using System.IO;

namespace NavisworksMcp.Shared
{
    /// <summary>What a client is allowed to do. Higher levels include the lower ones (except Code).</summary>
    public enum PermissionLevel
    {
        /// <summary>Query the model, properties, sets, viewpoints, clash results, screenshots.</summary>
        Read = 0,
        /// <summary>Change what the user sees: select, hide, color, zoom, viewpoints, run clash tests.</summary>
        Interact = 1,
        /// <summary>Change the document: create sets/tests/viewpoints, edit clash status, open/save files.</summary>
        Modify = 2,
        /// <summary>Run arbitrary C# inside Navisworks. Must be enabled explicitly per client type.</summary>
        Code = 3,
    }

    public static class Protocol
    {
        public const string PipePrefix = "navisworks-mcp-";
        public const string ApiKeyEnvVar = "NAVISWORKS_MCP_API_KEY";

        /// <summary>Client type reported by the MCP server: stdio (same PC) or HTTP (remote, usually via a tunnel).</summary>
        public const string ClientLocal = "local";
        public const string ClientRemote = "remote";

        public const int DefaultHttpPort = 5310;

        public static string LocalRoot =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NavisworksMcp");

        /// <summary>One JSON file per running Navisworks instance: {pid}.json</summary>
        public static string InstancesDirectory => Path.Combine(LocalRoot, "instances");

        /// <summary>Screenshots, clash reports, logs.</summary>
        public static string OutputDirectory => Path.Combine(LocalRoot, "output");

        public static string LogDirectory => Path.Combine(LocalRoot, "logs");

        public static string SettingsPath =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NavisworksMcp", "settings.json");
    }

    /// <summary>Wire protocol command names (newline-delimited JSON over the named pipe).</summary>
    public static class Commands
    {
        // Session
        public const string GetStatus = "get_status";
        public const string GetJobStatus = "get_job_status";

        // Read / query
        public const string GetModelInfo = "get_model_info";
        public const string GetSelectionTree = "get_selection_tree";
        public const string GetItemProperties = "get_item_properties";
        public const string SearchItems = "search_items";
        public const string GetCurrentSelection = "get_current_selection";
        public const string GetBoundingBox = "get_bounding_box";
        public const string ListSelectionSets = "list_selection_sets";
        public const string GetSetItems = "get_set_items";
        public const string ListViewpoints = "list_viewpoints";
        public const string GetViewImage = "get_view_image";
        public const string ListTimelinerTasks = "list_timeliner_tasks";

        // Visual
        public const string SelectItems = "select_items";
        public const string ClearSelection = "clear_selection";
        public const string HideItems = "hide_items";
        public const string UnhideAll = "unhide_all";
        public const string IsolateItems = "isolate_items";
        public const string ColorItems = "color_items";
        public const string ResetColors = "reset_colors";
        public const string ZoomToItems = "zoom_to_items";
        public const string SetViewpoint = "set_viewpoint";

        // Clash Detective
        public const string ListClashTests = "list_clash_tests";
        public const string GetClashSummary = "get_clash_summary";
        public const string GetClashResults = "get_clash_results";
        public const string RunClashTest = "run_clash_test";
        public const string ZoomToClash = "zoom_to_clash";
        public const string SetClashStatus = "set_clash_status";
        public const string AssignClash = "assign_clash";
        public const string CreateClashTest = "create_clash_test";
        public const string ExportClashReport = "export_clash_report";

        // Modify
        public const string SaveViewpoint = "save_viewpoint";
        public const string CreateSelectionSet = "create_selection_set";
        public const string CreateSearchSet = "create_search_set";
        public const string OpenFile = "open_file";
        public const string AppendFile = "append_file";
        public const string SaveFile = "save_file";
        public const string PublishNwd = "publish_nwd";

        // Code
        public const string ExecuteCode = "execute_code";
    }
}
