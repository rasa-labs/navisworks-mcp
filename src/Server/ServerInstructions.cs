namespace NavisworksMcp.Server;

internal static class ServerInstructions
{
    public const string Text = """
        Tools for a live Autodesk Navisworks Manage 2026/2027 session on the user's PC.

        Workflow:
        1. get_status, then get_model_info (models, units, counts).
        2. Find items with search_items (property conditions), list_selection_sets / get_set_items, or get_selection_tree.
        3. Act on items by passing 'ids' (from step 2), a 'set' name, or useCurrentSelection=true.

        Notes:
        - Item ids look like "0:abc123" (model index : path). They are only valid until the model is reloaded.
        - Lengths, coordinates and clash distances/tolerances are in the document units from get_model_info.
        - Property names are the display names shown in the Navisworks Properties window (category + property).
        - Lists are paged: use limit/offset and check hasMore.
        - run_clash_test, open_file and append_file may return a jobId while still running; poll get_job_status.
        - Prefer get_clash_summary before get_clash_results to keep answers short.
        - Visual changes (color/hide) persist in the session; use reset_colors / unhide_all to undo.
        - Permission errors mean the Navisworks user restricted this client in AI / MCP > Settings; tell the user.
        """;
}
