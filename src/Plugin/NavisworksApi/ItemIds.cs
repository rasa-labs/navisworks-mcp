using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Navisworks.Api;
using Autodesk.Navisworks.Api.DocumentParts;
using NavisworksMcp.Plugin.Pipe;

namespace NavisworksMcp.Plugin.NavisworksApi
{
    /// <summary>Stable item ids ("{modelIndex}:{pathId}") and item summaries.</summary>
    internal static class ItemIds
    {
        public static string ToId(Document doc, ModelItem item)
        {
            var p = doc.Models.CreatePathId(item);
            return p.ModelIndex.ToString(CultureInfo.InvariantCulture) + ":" + p.PathId;
        }

        public static ModelItem Resolve(Document doc, string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            var sep = id.IndexOf(':');
            if (sep <= 0 || !int.TryParse(id.Substring(0, sep), NumberStyles.Integer, CultureInfo.InvariantCulture, out var modelIndex))
                return null;
            try
            {
                return doc.Models.ResolvePathId(new ModelItemPathId { ModelIndex = modelIndex, PathId = id.Substring(sep + 1) });
            }
            catch
            {
                return null;
            }
        }

        public static string PathOf(ModelItem item, int maxDepth = 12)
        {
            var names = new List<string>();
            for (var cur = item; cur != null && names.Count < maxDepth; cur = cur.Parent)
                names.Add(string.IsNullOrEmpty(cur.DisplayName) ? "(" + cur.ClassDisplayName + ")" : cur.DisplayName);
            names.Reverse();
            return string.Join(" > ", names);
        }

        public static Dictionary<string, object> Summary(Document doc, ModelItem item, bool includePath = false)
        {
            var d = new Dictionary<string, object>
            {
                ["id"] = ToId(doc, item),
                ["name"] = item.DisplayName,
                ["type"] = item.ClassDisplayName,
                ["hasGeometry"] = item.HasGeometry,
            };
            if (item.IsHidden) d["hidden"] = true;
            if (item.InstanceGuid != Guid.Empty) d["guid"] = item.InstanceGuid.ToString();
            if (includePath) d["path"] = PathOf(item);
            return d;
        }

        public static object Page(Document doc, IEnumerable<ModelItem> items, Args args, bool includePath = false, int defaultLimit = 100)
        {
            var list = items as IList<ModelItem> ?? items.ToList();
            int limit = args.Limit(defaultLimit), offset = args.Offset();
            return new Dictionary<string, object>
            {
                ["total"] = list.Count,
                ["offset"] = offset,
                ["returned"] = Math.Max(0, Math.Min(limit, list.Count - offset)),
                ["items"] = list.Skip(offset).Take(limit).Select(i => Summary(doc, i, includePath)).ToList(),
                ["hasMore"] = offset + limit < list.Count,
            };
        }

        public static object Point(Point3D p) => p == null ? null : new { x = p.X, y = p.Y, z = p.Z };

        public static object Box(BoundingBox3D b) =>
            b == null || b.IsEmpty ? null : new { min = Point(b.Min), max = Point(b.Max), center = Point(b.Center), size = new { x = b.Size.X, y = b.Size.Y, z = b.Size.Z } };

        public static BoundingBox3D Union(IEnumerable<ModelItem> items)
        {
            BoundingBox3D result = null;
            foreach (var item in items)
            {
                var b = item.BoundingBox();
                if (b == null || b.IsEmpty) continue;
                result = result == null ? b : result.Extend(b);
            }
            return result;
        }
    }
}