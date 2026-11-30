using System;
using System.Collections.Generic;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using Autodesk.Navisworks.Api;
using NavisworksMcp.Shared;
using NwColor = Autodesk.Navisworks.Api.Color;
using NavisworksMcp.Plugin.NavisworksApi;
using NavisworksMcp.Plugin.Pipe;

namespace NavisworksMcp.Plugin.CommandHandlers
{
    /// <summary>Selection, visibility, color overrides, zoom, viewpoints, screenshots.</summary>
    internal static class VisualCommands
    {
        public static void Register(CommandRouter r)
        {
            r.Register(Commands.SelectItems, PermissionLevel.Interact, SelectItems);
            r.Register(Commands.ClearSelection, PermissionLevel.Interact, ctx => { ctx.Doc.CurrentSelection.Clear(); return new { cleared = true }; });
            r.Register(Commands.HideItems, PermissionLevel.Interact, HideItems);
            r.Register(Commands.UnhideAll, PermissionLevel.Interact, ctx => { ctx.Doc.Models.ResetAllHidden(); return new { unhidden = true }; });
            r.Register(Commands.IsolateItems, PermissionLevel.Interact, IsolateItems, timeoutSeconds: 300);
            r.Register(Commands.ColorItems, PermissionLevel.Interact, ColorItems);
            r.Register(Commands.ResetColors, PermissionLevel.Interact, ResetColors);
            r.Register(Commands.ZoomToItems, PermissionLevel.Interact, ZoomToItems);
            r.Register(Commands.SetViewpoint, PermissionLevel.Interact, SetViewpoint);
            r.Register(Commands.SaveViewpoint, PermissionLevel.Modify, SaveViewpoint);
            r.Register(Commands.GetViewImage, PermissionLevel.Read, GetViewImage);
        }

        private static object SelectItems(CommandContext ctx)
        {
            var items = ItemResolver.Resolve(ctx);
            if (ctx.Args.Bool("add", false)) ctx.Doc.CurrentSelection.AddRange(items);
            else ctx.Doc.CurrentSelection.CopyFrom(items);
            return new { selected = ctx.Doc.CurrentSelection.SelectedItems.Count };
        }

        private static object HideItems(CommandContext ctx)
        {
            var items = ItemResolver.Resolve(ctx);
            var hidden = ctx.Args.Bool("hidden", true);
            ctx.Doc.Models.SetHidden(items, hidden);
            return new { count = items.Count, hidden };
        }

        /// <summary>Hide everything except the given items (and the ancestors needed to keep them visible).</summary>
        private static object IsolateItems(CommandContext ctx)
        {
            var doc = ctx.Doc;
            var keep = new HashSet<ModelItem>(ItemResolver.Resolve(ctx));
            var ancestors = new HashSet<ModelItem>();
            foreach (var item in keep)
                for (var p = item.Parent; p != null && ancestors.Add(p); p = p.Parent) { }

            var toHide = new List<ModelItem>();
            void Walk(IEnumerable<ModelItem> level)
            {
                foreach (var node in level)
                {
                    if (keep.Contains(node)) continue;
                    if (ancestors.Contains(node)) Walk(node.Children);
                    else toHide.Add(node);
                }
            }
            Walk(doc.Models.RootItems);

            doc.Models.ResetAllHidden();
            doc.Models.SetHidden(toHide, true);
            if (ctx.Args.Bool("zoom", true)) Zoom(doc, keep);
            return new { visible = keep.Count, hiddenBranches = toHide.Count };
        }

        private static object ColorItems(CommandContext ctx)
        {
            var items = ItemResolver.Resolve(ctx);
            var colorText = ctx.Args.RequireStr("color");
            System.Drawing.Color c;
            try { c = System.Drawing.ColorTranslator.FromHtml(colorText.StartsWith("#") || !IsHex(colorText) ? colorText : "#" + colorText); }
            catch { throw new CommandException($"Unknown color '{colorText}'. Use '#RRGGBB' or a name like 'red'."); }
            if (c.IsEmpty) throw new CommandException($"Unknown color '{colorText}'.");

            ctx.Doc.Models.OverridePermanentColor(items, new NwColor(c.R / 255.0, c.G / 255.0, c.B / 255.0));
            var transparency = ctx.Args.Double("transparency");
            if (transparency.HasValue)
            {
                var t = transparency.Value > 1 ? transparency.Value / 100.0 : transparency.Value; // accept 0-1 or 0-100
                ctx.Doc.Models.OverridePermanentTransparency(items, Math.Max(0, Math.Min(1, t)));
            }
            return new { colored = items.Count, color = $"#{c.R:X2}{c.G:X2}{c.B:X2}", transparency };
        }

        private static bool IsHex(string s) => s.Length == 6 && s.All(Uri.IsHexDigit);

        private static object ResetColors(CommandContext ctx)
        {
            var items = ItemResolver.Resolve(ctx, required: false);
            if (items.Count == 0)
            {
                ctx.Doc.Models.ResetAllPermanentMaterials();
                return new { reset = "all" };
            }
            ctx.Doc.Models.ResetPermanentMaterials(items);
            return new { reset = items.Count };
        }

        private static object ZoomToItems(CommandContext ctx)
        {
            var items = ItemResolver.Resolve(ctx);
            if (ctx.Args.Bool("select", true)) ctx.Doc.CurrentSelection.CopyFrom(items);
            Zoom(ctx.Doc, items);
            return new { zoomedTo = items.Count };
        }

        internal static void Zoom(Document doc, IEnumerable<ModelItem> items)
        {
            var box = ItemIds.Union(items);
            if (box == null) throw new CommandException("The items have no geometry to zoom to.");
            var vp = doc.CurrentViewpoint.CreateCopy();
            vp.ZoomBox(box);
            doc.CurrentViewpoint.CopyFrom(vp);
        }

        private static object SetViewpoint(CommandContext ctx)
        {
            var doc = ctx.Doc;
            var name = ctx.Args.RequireStr("name");
            var vp = SavedItems.Find(doc.SavedViewpoints.Value, name, i => i is SavedViewpoint) as SavedViewpoint
                     ?? throw new CommandException($"Viewpoint '{name}' not found. Use list_viewpoints.");
            doc.SavedViewpoints.CurrentSavedViewpoint = vp;
            return new { viewpoint = vp.DisplayName };
        }

        private static object SaveViewpoint(CommandContext ctx)
        {
            var doc = ctx.Doc;
            var vp = new SavedViewpoint(doc.CurrentViewpoint.CreateCopy()) { DisplayName = ctx.Args.RequireStr("name") };
            doc.SavedViewpoints.AddCopy(vp);
            return new { saved = vp.DisplayName };
        }

        private static object GetViewImage(CommandContext ctx)
        {
            var doc = ctx.Doc;
            int w = Math.Max(64, Math.Min(ctx.Args.Int("width", 1280), 2560));
            int h = Math.Max(64, Math.Min(ctx.Args.Int("height", 720), 1600));

            using (var bmp = doc.ActiveView.GenerateImage(ImageGenerationStyle.ScenePlusOverlay, w, h, true))
            {
                if (bmp == null) throw new CommandException("Navisworks could not render the view.");
                Directory.CreateDirectory(Protocol.OutputDirectory);
                var file = Path.Combine(Protocol.OutputDirectory, $"view-{DateTime.Now:yyyyMMdd-HHmmss}.png");
                bmp.Save(file, ImageFormat.Png);
                return new Dictionary<string, object>
                {
                    ["file"] = file,
                    ["width"] = bmp.Width,
                    ["height"] = bmp.Height,
                    ["mimeType"] = "image/png",
                    ["base64"] = Convert.ToBase64String(File.ReadAllBytes(file)),
                };
            }
        }
    }
}
