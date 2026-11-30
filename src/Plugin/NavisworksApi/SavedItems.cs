using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Navisworks.Api;
using Autodesk.Navisworks.Api.DocumentParts;
using NavisworksMcp.Plugin.Pipe;

namespace NavisworksMcp.Plugin.NavisworksApi
{
    /// <summary>Flatten and find saved items (sets, viewpoints, clash tests, TimeLiner tasks) by name or folder path.</summary>
    internal static class SavedItems
    {
        public static IEnumerable<KeyValuePair<string, SavedItem>> Flatten(IEnumerable<SavedItem> items, string prefix = "", Func<SavedItem, bool> descendInto = null)
        {
            foreach (var item in items)
            {
                var path = string.IsNullOrEmpty(prefix) ? item.DisplayName : prefix + "/" + item.DisplayName;
                yield return new KeyValuePair<string, SavedItem>(path, item);
                if (item is GroupItem g && (descendInto == null || descendInto(item)))
                    foreach (var child in Flatten(g.Children, path, descendInto))
                        yield return child;
            }
        }

        /// <summary>Match by full path first, then by unique display name.</summary>
        public static SavedItem Find(IEnumerable<SavedItem> items, string nameOrPath, Func<SavedItem, bool> filter = null, Func<SavedItem, bool> descendInto = null) =>
            FindEntry(items, nameOrPath, filter, descendInto).Value;

        /// <summary>Like <see cref="Find"/>, but also returns the item's full path.</summary>
        public static KeyValuePair<string, SavedItem> FindEntry(IEnumerable<SavedItem> items, string nameOrPath, Func<SavedItem, bool> filter = null, Func<SavedItem, bool> descendInto = null)
        {
            if (string.IsNullOrWhiteSpace(nameOrPath)) return default(KeyValuePair<string, SavedItem>);
            var all = Flatten(items, "", descendInto).Where(kv => filter == null || filter(kv.Value)).ToList();
            var byPath = all.FirstOrDefault(kv => string.Equals(kv.Key, nameOrPath.Trim('/'), StringComparison.OrdinalIgnoreCase));
            if (byPath.Value != null) return byPath;

            var byName = all.Where(kv => string.Equals(kv.Value.DisplayName, nameOrPath, StringComparison.OrdinalIgnoreCase)).ToList();
            if (byName.Count > 1)
                throw new CommandException($"'{nameOrPath}' is ambiguous. Use the full path, one of: " + string.Join(", ", byName.Select(kv => kv.Key).Take(10)));
            return byName.FirstOrDefault();
        }

        /// <summary>
        /// Filtered, paged listing of a saved-item tree (sets, viewpoints). Without a search it lists one folder
        /// level, so models with thousands of sets are browsed folder by folder instead of in one huge response.
        /// Args: folder, nameContains, recursive, limit, offset.
        /// </summary>
        public static Dictionary<string, object> ListPage(IEnumerable<SavedItem> root, Args args, string listName,
            Func<SavedItem, string> typeOf, Action<SavedItem, Dictionary<string, object>> addDetails = null)
        {
            var folderArg = (args.Str("folder") ?? "").Trim().Trim('/');
            var contains = (args.Str("nameContains") ?? "").Trim();
            bool recursive = args.Bool("recursive", contains.Length > 0);

            IEnumerable<SavedItem> start = root;
            string prefix = "";
            if (folderArg.Length > 0)
            {
                var folder = FindEntry(root, folderArg, i => i is FolderItem);
                if (folder.Value == null)
                    throw new CommandException($"Folder '{folderArg}' not found. Call without 'folder' to see the top-level folders.");
                start = ((GroupItem)folder.Value).Children;
                prefix = folder.Key;
            }

            var entries = recursive
                ? Flatten(start, prefix)
                : start.Select(i => new KeyValuePair<string, SavedItem>(prefix.Length == 0 ? i.DisplayName : prefix + "/" + i.DisplayName, i));
            if (contains.Length > 0)
                entries = entries.Where(kv => (kv.Value.DisplayName ?? "").IndexOf(contains, StringComparison.OrdinalIgnoreCase) >= 0);

            var list = entries.ToList();
            int limit = args.Limit(200, 1000), offset = args.Offset();
            var page = list.Skip(offset).Take(limit).Select(kv =>
            {
                var d = new Dictionary<string, object> { ["path"] = kv.Key, ["type"] = typeOf(kv.Value) };
                if (kv.Value is GroupItem g) d["children"] = g.Children.Count;
                addDetails?.Invoke(kv.Value, d);
                return d;
            }).ToList();

            var result = new Dictionary<string, object>
            {
                ["folder"] = prefix.Length > 0 ? prefix : "(top level)",
                ["recursive"] = recursive,
                ["total"] = list.Count,
                ["offset"] = offset,
                ["returned"] = page.Count,
                ["hasMore"] = offset + page.Count < list.Count,
                [listName] = page,
            };
            if (!recursive)
                result["hint"] = "Pass folder=<path> to open a folder, or nameContains=<text> to search all folders.";
            return result;
        }
    }
}