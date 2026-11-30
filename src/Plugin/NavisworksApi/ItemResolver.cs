using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Navisworks.Api;
using Autodesk.Navisworks.Api.DocumentParts;
using NavisworksMcp.Plugin.Pipe;

namespace NavisworksMcp.Plugin.NavisworksApi
{
    /// <summary>Turns the common "which items?" arguments into a collection.</summary>
    internal static class ItemResolver
    {
        public const string Help = "Specify items with one of: 'ids' (from other tools), 'set' (selection/search set name or 'Folder/Set' path), or 'useCurrentSelection': true.";

        public static ModelItemCollection Resolve(CommandContext ctx, bool required = true)
        {
            var doc = ctx.Doc;
            var a = ctx.Args;
            var result = new ModelItemCollection();

            if (a.Has("ids"))
            {
                var missing = new List<string>();
                foreach (var id in a.StrList("ids"))
                {
                    var item = ItemIds.Resolve(doc, id);
                    if (item != null) result.Add(item); else missing.Add(id);
                }
                if (result.Count == 0)
                    throw new CommandException("None of the given ids were found in the model (ids change when the model is reloaded). Missing: " + string.Join(", ", missing.Take(5)));
            }
            else if (a.Has("set"))
            {
                var set = SavedItems.Find(doc.SelectionSets.Value, a.Str("set")) as SelectionSet
                          ?? throw new CommandException($"Selection/search set '{a.Str("set")}' not found. Use list_selection_sets.");
                result.CopyFrom(set.GetSelectedItems(doc));
            }
            else if (a.Bool("useCurrentSelection", false))
            {
                result.CopyFrom(doc.CurrentSelection.SelectedItems);
            }
            else if (required)
            {
                throw new CommandException(Help);
            }

            return result;
        }
    }
}