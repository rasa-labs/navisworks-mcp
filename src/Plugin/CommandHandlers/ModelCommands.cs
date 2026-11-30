using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Autodesk.Navisworks.Api;
using Autodesk.Navisworks.Api.Clash;
using Autodesk.Navisworks.Api.Timeliner;
using NavisworksMcp.Shared;
using NwApp = Autodesk.Navisworks.Api.Application;
using NavisworksMcp.Plugin.NavisworksApi;
using NavisworksMcp.Plugin.Pipe;
using NavisworksMcp.Plugin.Configuration;

namespace NavisworksMcp.Plugin.CommandHandlers
{
    /// <summary>Status, model structure, properties, search, sets, viewpoints, TimeLiner.</summary>
    internal static class ModelCommands
    {
        public static void Register(CommandRouter r)
        {
            r.Register(Commands.GetStatus, PermissionLevel.Read, GetStatus, timeoutSeconds: 10);
            r.Register(Commands.GetJobStatus, PermissionLevel.Read, GetJobStatus, onUiThread: false);
            r.Register(Commands.GetModelInfo, PermissionLevel.Read, GetModelInfo);
            r.Register(Commands.GetSelectionTree, PermissionLevel.Read, GetSelectionTree);
            r.Register(Commands.GetItemProperties, PermissionLevel.Read, GetItemProperties);
            r.Register(Commands.SearchItems, PermissionLevel.Read, SearchItems, timeoutSeconds: 300);
            r.Register(Commands.GetCurrentSelection, PermissionLevel.Read, ctx => ItemIds.Page(ctx.Doc, ctx.Doc.CurrentSelection.SelectedItems, ctx.Args, includePath: true));
            r.Register(Commands.GetBoundingBox, PermissionLevel.Read, GetBoundingBox);
            r.Register(Commands.ListSelectionSets, PermissionLevel.Read, ListSelectionSets, timeoutSeconds: 300);
            r.Register(Commands.GetSetItems, PermissionLevel.Read, GetSetItems, timeoutSeconds: 300);
            r.Register(Commands.ListViewpoints, PermissionLevel.Read, ListViewpoints);
            r.Register(Commands.ListTimelinerTasks, PermissionLevel.Read, ListTimelinerTasks);
        }

        private static object GetStatus(CommandContext ctx)
        {
            var doc = NwApp.ActiveDocument;
            var s = Settings.Current;
            return new Dictionary<string, object>
            {
                ["navisworksVersion"] = PluginInfo.NavisworksYear,
                ["product"] = PluginInfo.ProductName,
                ["pluginVersion"] = PluginInfo.Version,
                ["pid"] = Process.GetCurrentProcess().Id,
                ["documentOpen"] = doc != null && !doc.IsClear,
                ["documentTitle"] = doc?.Title,
                ["documentFile"] = doc?.FileName,
                ["modelCount"] = doc?.Models.Count ?? 0,
                ["yourPermission"] = ctx.IsRemote ? s.RemotePermission.ToString() : s.LocalPermission.ToString(),
                ["codeExecutionEnabled"] = ctx.IsRemote ? s.AllowCodeRemote : s.AllowCodeLocal,
                ["runningJobs"] = Jobs.Recent().Where(j => j.Status == "running").Select(j => new { j.Id, j.Kind }).ToList(),
            };
        }

        private static object GetJobStatus(CommandContext ctx)
        {
            var job = Jobs.Get(ctx.Args.RequireStr("jobId"));
            var wait = Math.Max(0, Math.Min(ctx.Args.Int("waitSeconds", 0), 600));
            if (wait > 0) job.Done.Wait(TimeSpan.FromSeconds(wait));
            return job.ToResult();
        }

        private static object GetModelInfo(CommandContext ctx)
        {
            var doc = ctx.Doc;
            int clashTests = 0;
            try { clashTests = ClashCommands.AllTests(doc).Count(); } catch { /* Clash not available (e.g. Simulate) */ }

            return new Dictionary<string, object>
            {
                ["title"] = doc.Title,
                ["file"] = doc.FileName,
                ["units"] = doc.Units.ToString(),
                ["unitsNote"] = "Coordinates, distances and clash tolerances are in these document units.",
                ["models"] = doc.Models.Select((m, i) => new Dictionary<string, object>
                {
                    ["index"] = i,
                    ["file"] = m.FileName,
                    ["sourceFile"] = m.SourceFileName,
                    ["creator"] = m.Creator,
                    ["units"] = m.Units.ToString(),
                    ["rootId"] = ItemIds.ToId(doc, m.RootItem),
                    ["rootName"] = m.RootItem.DisplayName,
                }).ToList(),
                ["selectedItems"] = doc.CurrentSelection.SelectedItems.Count,
                ["selectionSets"] = SavedItems.Flatten(doc.SelectionSets.Value).Count(kv => kv.Value is SelectionSet),
                ["viewpoints"] = SavedItems.Flatten(doc.SavedViewpoints.Value).Count(kv => kv.Value is SavedViewpoint),
                ["clashTests"] = clashTests,
                ["boundingBox"] = ItemIds.Box(ItemIds.Union(doc.Models.RootItems)),
            };
        }

        private static object GetSelectionTree(CommandContext ctx)
        {
            var doc = ctx.Doc;
            var depth = Math.Max(1, Math.Min(ctx.Args.Int("depth", 1), 4));
            IEnumerable<ModelItem> start;
            if (ctx.Args.Has("id"))
            {
                var parent = ItemIds.Resolve(doc, ctx.Args.Str("id")) ?? throw new CommandException($"Item '{ctx.Args.Str("id")}' not found.");
                start = parent.Children;
            }
            else
            {
                start = doc.Models.RootItems;
            }

            int limit = ctx.Args.Limit(200), offset = ctx.Args.Offset();
            var level = start.ToList();
            return new Dictionary<string, object>
            {
                ["total"] = level.Count,
                ["offset"] = offset,
                ["hasMore"] = offset + limit < level.Count,
                ["items"] = level.Skip(offset).Take(limit).Select(i => Node(doc, i, depth - 1)).ToList(),
            };
        }

        private static Dictionary<string, object> Node(Document doc, ModelItem item, int depth)
        {
            var d = ItemIds.Summary(doc, item);
            var children = item.Children.ToList();
            d["childCount"] = children.Count;
            if (depth > 0 && children.Count > 0)
                d["children"] = children.Take(200).Select(c => Node(doc, c, depth - 1)).ToList();
            return d;
        }

        private static object GetItemProperties(CommandContext ctx)
        {
            var doc = ctx.Doc;
            var items = ItemResolver.Resolve(ctx);
            var categories = new HashSet<string>(ctx.Args.StrList("categories"), StringComparer.OrdinalIgnoreCase);
            var max = Math.Max(1, Math.Min(ctx.Args.Int("limit", 20), 200));

            return new Dictionary<string, object>
            {
                ["total"] = items.Count,
                ["returned"] = Math.Min(max, items.Count),
                ["items"] = items.Take(max).Select(item =>
                {
                    var d = ItemIds.Summary(doc, item, includePath: true);
                    d["properties"] = Properties(item, categories);
                    return d;
                }).ToList(),
            };
        }

        internal static Dictionary<string, object> Properties(ModelItem item, HashSet<string> categoryFilter)
        {
            var result = new Dictionary<string, object>();
            foreach (var cat in item.PropertyCategories)
            {
                if (categoryFilter != null && categoryFilter.Count > 0 && !categoryFilter.Contains(cat.DisplayName) && !categoryFilter.Contains(cat.Name))
                    continue;
                var props = new Dictionary<string, object>();
                foreach (var p in cat.Properties)
                {
                    string value;
                    try { value = p.Value?.ToDisplayString(); } catch { value = null; }
                    var key = string.IsNullOrEmpty(p.DisplayName) ? p.Name : p.DisplayName;
                    var unique = key;
                    for (int n = 2; props.ContainsKey(unique); n++) unique = key + " (" + n + ")";
                    props[unique] = value;
                }
                var catKey = string.IsNullOrEmpty(cat.DisplayName) ? cat.Name : cat.DisplayName;
                var uniqueCat = catKey;
                for (int n = 2; result.ContainsKey(uniqueCat); n++) uniqueCat = catKey + " (" + n + ")";
                result[uniqueCat] = props;
            }
            return result;
        }

        private static object SearchItems(CommandContext ctx)
        {
            var doc = ctx.Doc;
            var search = SearchBuilder.Build(doc, ctx.Args);
            var found = search.FindAll(doc, false);

            var page = (Dictionary<string, object>)ItemIds.Page(doc, found, ctx.Args, includePath: ctx.Args.Bool("includePath", false));
            if (ctx.Args.Bool("select", false))
            {
                ctx.Require(PermissionLevel.Interact, "selecting search results");
                doc.CurrentSelection.CopyFrom(found);
                page["selected"] = true;
            }
            return page;
        }

        private static object GetBoundingBox(CommandContext ctx)
        {
            var items = ItemResolver.Resolve(ctx);
            return new { itemCount = items.Count, units = ctx.Doc.Units.ToString(), boundingBox = ItemIds.Box(ItemIds.Union(items)) };
        }

        private static object ListSelectionSets(CommandContext ctx)
        {
            var doc = ctx.Doc;
            bool counts = ctx.Args.Bool("includeCounts", false);
            return SavedItems.ListPage(doc.SelectionSets.Value, ctx.Args, "sets",
                i => i is SelectionSet s ? (s.HasSearch ? "search set" : "selection set") : i is FolderItem ? "folder" : i.GetType().Name,
                (i, d) =>
                {
                    if (counts && i is SelectionSet set)
                    {
                        try { d["itemCount"] = set.GetSelectedItems(doc).Count; } catch { d["itemCount"] = null; }
                    }
                });
        }

        private static object GetSetItems(CommandContext ctx)
        {
            var doc = ctx.Doc;
            var set = SavedItems.Find(doc.SelectionSets.Value, ctx.Args.RequireStr("set")) as SelectionSet
                      ?? throw new CommandException($"Set '{ctx.Args.Str("set")}' not found. Use list_selection_sets.");
            return ItemIds.Page(doc, set.GetSelectedItems(doc), ctx.Args, includePath: ctx.Args.Bool("includePath", false));
        }

        private static object ListViewpoints(CommandContext ctx)
        {
            var doc = ctx.Doc;
            var current = doc.SavedViewpoints.CurrentSavedViewpoint;
            var page = SavedItems.ListPage(doc.SavedViewpoints.Value, ctx.Args, "viewpoints",
                i => i is SavedViewpoint ? "viewpoint"
                   : i is SavedViewpointAnimation ? "animation"
                   : i is SavedViewpointAnimationCut ? "animation cut"
                   : i is FolderItem ? "folder" : i.GetType().Name,
                (i, d) =>
                {
                    if (current != null && (ReferenceEquals(current, i) || current.Equals(i))) d["current"] = true;
                });
            if (current != null) page["currentViewpoint"] = current.DisplayName;
            return page;
        }

        private static object ListTimelinerTasks(CommandContext ctx)
        {
            var doc = ctx.Doc;
            var tl = doc.GetTimeliner() ?? throw new CommandException("TimeLiner is not available.");
            var all = SavedItems.Flatten(tl.Tasks).Where(kv => kv.Value is TimelinerTask).ToList();
            int limit = ctx.Args.Limit(200), offset = ctx.Args.Offset();
            return new Dictionary<string, object>
            {
                ["total"] = all.Count,
                ["offset"] = offset,
                ["hasMore"] = offset + limit < all.Count,
                ["tasks"] = all.Skip(offset).Take(limit).Select(kv =>
                {
                    var t = (TimelinerTask)kv.Value;
                    return new Dictionary<string, object>
                    {
                        ["path"] = kv.Key,
                        ["name"] = t.DisplayName,
                        ["taskType"] = t.SimulationTaskTypeName,
                        ["plannedStart"] = t.PlannedStartDate,
                        ["plannedEnd"] = t.PlannedEndDate,
                        ["actualStart"] = t.ActualStartDate,
                        ["actualEnd"] = t.ActualEndDate,
                        ["progressPercent"] = t.ProgressPercent,
                        ["dataSource"] = t.DataSourceName,
                    };
                }).ToList(),
            };
        }
    }
}
