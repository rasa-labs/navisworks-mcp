using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using NavisworksMcp.Shared;
using NwApp = Autodesk.Navisworks.Api.Application;
using NavisworksMcp.Plugin.Pipe;

namespace NavisworksMcp.Plugin.McpServer
{
    /// <summary>
    /// Writes %LOCALAPPDATA%\NavisworksMcp\instances\{pid}.json so MCP server processes can find
    /// running Navisworks instances (2026 and 2027 can run side by side).
    /// </summary>
    internal static class DiscoveryFile
    {
        private static string PathForThisProcess =>
            Path.Combine(Protocol.InstancesDirectory, Process.GetCurrentProcess().Id + ".json");

        private static string _pipeName;
        private static string _lastTitle;

        public static void Write(string pipeName, string documentTitle)
        {
            _pipeName = pipeName;
            _lastTitle = documentTitle ?? "";
            try
            {
                Directory.CreateDirectory(Protocol.InstancesDirectory);
                var info = new Dictionary<string, object>
                {
                    ["pid"] = Process.GetCurrentProcess().Id,
                    ["pipe"] = pipeName,
                    ["navisworksVersion"] = PluginInfo.NavisworksYear,
                    ["product"] = PluginInfo.ProductName,
                    ["pluginVersion"] = PluginInfo.Version,
                    ["document"] = documentTitle ?? "",
                    ["startedAt"] = PluginInfo.StartedAt,
                    ["updatedAt"] = DateTime.Now,
                };
                File.WriteAllText(PathForThisProcess, Json.Serialize(info));
            }
            catch { /* discovery is best effort */ }
        }

        /// <summary>Rewrites the file when the open document's title changed. Call on the UI thread.</summary>
        public static void RefreshIfChanged()
        {
            if (_pipeName == null) return;
            string title;
            try { title = NwApp.ActiveDocument?.Title ?? ""; }
            catch { return; }
            if (title != _lastTitle) Write(_pipeName, title);
        }

        public static void Delete()
        {
            _pipeName = null;
            try { File.Delete(PathForThisProcess); } catch { }
        }
    }
}
