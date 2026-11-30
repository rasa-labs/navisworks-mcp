using System;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Autodesk.Navisworks.Api.Plugins;
using NwApp = Autodesk.Navisworks.Api.Application;
using NavisworksMcp.Plugin.Pipe;
using NavisworksMcp.Plugin.McpServer;
using NavisworksMcp.Plugin.Configuration;
using NavisworksMcp.Plugin.UI;

namespace NavisworksMcp.Plugin
{
    internal static class Ids
    {
        public const string DeveloperId = "NWMC";
        public const string Tab = "ID_NWMCP_TAB";
        public const string StartServer = "ID_NWMCP_START";
        public const string StopServer = "ID_NWMCP_STOP";
        public const string AllowLocal = "ID_NWMCP_ALLOWLOCAL";
        public const string BlockLocal = "ID_NWMCP_BLOCKLOCAL";
        public const string Status = "ID_NWMCP_STATUS";
        public const string CopyUrl = "ID_NWMCP_COPYURL";
        public const string CopyKey = "ID_NWMCP_COPYKEY";
        public const string Settings = "ID_NWMCP_SETTINGS";
        public const string Activity = "ID_NWMCP_ACTIVITY";
        public const string Help = "ID_NWMCP_HELP";
        public const string ActivityPaneName = "NavisworksMcp.Activity";
    }

    /// <summary>Loaded at Navisworks startup: starts the named-pipe listener so local MCP clients can connect.</summary>
    [Plugin("NavisworksMcp.Startup", Ids.DeveloperId, DisplayName = "Navisworks MCP Listener")]
    public sealed class StartupPlugin : EventWatcherPlugin
    {
        public override void OnLoaded() => PluginHost.Start();
        public override void OnUnloading() => PluginHost.Stop();
    }

    /// <summary>The "AI / MCP" ribbon tab.</summary>
    [Plugin("NavisworksMcp.Ribbon", Ids.DeveloperId, DisplayName = "AI / MCP")]
    [RibbonLayout("NavisworksMcp_Ribbon.xaml")]
    [RibbonTab(Ids.Tab, DisplayName = "AI / MCP")]
    [Command(Ids.AllowLocal, DisplayName = "Allow Local", LargeIcon = "Images\\Allow_32.png", Icon = "Images\\Allow_16.png",
        ToolTip = "Accept tool calls from AI clients on this PC (for example VS Code, Visual Studio, Claude Code)")]
    [Command(Ids.BlockLocal, DisplayName = "Block Local", LargeIcon = "Images\\Block_32.png", Icon = "Images\\Block_16.png",
        ToolTip = "Refuse tool calls from AI clients on this PC until you click Allow Local or restart Navisworks")]
    [Command(Ids.StartServer, DisplayName = "Start", LargeIcon = "Images\\Start_32.png", Icon = "Images\\Start_16.png",
        ToolTip = "Start the MCP HTTP server (and the Dev Tunnel, if configured) so remote AI clients can connect. Local clients are not affected.")]
    [Command(Ids.StopServer, DisplayName = "Stop", LargeIcon = "Images\\Stop_32.png", Icon = "Images\\Stop_16.png",
        ToolTip = "Stop the MCP HTTP server and the Dev Tunnel. Local clients keep working; use Block Local for those.")]
    [Command(Ids.Status, DisplayName = "Status", LargeIcon = "Images\\Status_32.png", Icon = "Images\\Status_16.png",
        ToolTip = "Show listener, server and tunnel status")]
    [Command(Ids.CopyUrl, DisplayName = "Copy URL", Icon = "Images\\Copy_16.png", LargeIcon = "Images\\Copy_32.png",
        ToolTip = "Copy the MCP server URL to enter in a remote AI client")]
    [Command(Ids.CopyKey, DisplayName = "Copy API Key", Icon = "Images\\Key_16.png", LargeIcon = "Images\\Key_32.png",
        ToolTip = "Copy the API key a remote AI client sends in the X-API-Key header")]
    [Command(Ids.Settings, DisplayName = "Settings", LargeIcon = "Images\\Settings_32.png", Icon = "Images\\Settings_16.png",
        ToolTip = "Port, API key, Dev Tunnel, permissions")]
    [Command(Ids.Activity, DisplayName = "Activity", LargeIcon = "Images\\Activity_32.png", Icon = "Images\\Activity_16.png",
        ToolTip = "Show what AI clients are doing in this session")]
    [Command(Ids.Help, DisplayName = "Help", LargeIcon = "Images\\Help_32.png", Icon = "Images\\Help_16.png",
        ToolTip = "Open the manual: setup, AI clients and what each button does")]
    public sealed class RibbonPlugin : CommandHandlerPlugin
    {
        public override int ExecuteCommand(string name, params string[] parameters)
        {
            try
            {
                switch (name)
                {
                    case Ids.StartServer:
                        PluginHost.StartHttpServer();
                        System.Threading.Thread.Sleep(1500); // give the tunnel a moment to print its URL
                        ShowStatus("MCP server started");
                        break;
                    case Ids.StopServer:
                        PluginHost.StopHttpServer();
                        break;
                    case Ids.AllowLocal:
                        PluginHost.LocalClientsBlocked = false;
                        break;
                    case Ids.BlockLocal:
                        PluginHost.LocalClientsBlocked = true;
                        MessageBox.Show(Owner,
                            "Local AI clients are blocked for this Navisworks session.\n\n" +
                            "Tool calls from AI clients on this PC (VS Code, Visual Studio, Claude Code, ...) now return an error.\n" +
                            "The client may still show the 'navisworks' server as running: that process belongs to the client. Stop it there to disconnect completely.",
                            "AI / MCP", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        break;
                    case Ids.Status:
                        ShowStatus("Navisworks MCP");
                        break;
                    case Ids.CopyUrl:
                        Clipboard.SetText(ServerProcessManager.McpUrl);
                        MessageBox.Show(Owner, "Copied:\n" + ServerProcessManager.McpUrl, "AI / MCP", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        break;
                    case Ids.CopyKey:
                        Clipboard.SetText(Configuration.Settings.Current.ApiKey);
                        MessageBox.Show(Owner, "API key copied to the clipboard.\nRemote clients send it in the header: X-API-Key", "AI / MCP", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        break;
                    case Ids.Settings:
                        using (var form = new SettingsForm()) form.ShowDialog(Owner);
                        break;
                    case Ids.Activity:
                        ShowActivityPane();
                        break;
                    case Ids.Help:
                        OpenManual();
                        break;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(Owner, ex.Message, "AI / MCP", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            return 0;
        }

        public override CommandState CanExecuteCommand(string name)
        {
            switch (name)
            {
                case Ids.StartServer: return new CommandState(!ServerProcessManager.IsServerRunning);
                case Ids.StopServer: return new CommandState(ServerProcessManager.IsServerRunning);
                case Ids.AllowLocal: return new CommandState(PluginHost.LocalClientsBlocked);
                case Ids.BlockLocal: return new CommandState(!PluginHost.LocalClientsBlocked);
                default: return new CommandState(true);
            }
        }

        private static IWin32Window Owner => NwApp.Gui?.MainWindow;

        private static void ShowStatus(string title)
        {
            var s = Configuration.Settings.Current;
            var sb = new StringBuilder();
            sb.AppendLine($"Navisworks {PluginInfo.NavisworksYear}, plugin {PluginInfo.Version}");
            sb.AppendLine();
            sb.AppendLine($"Local clients: {(PluginHost.LocalClientsBlocked ? "BLOCKED" : "allowed")}");
            sb.AppendLine($"Listener: {(PluginHost.IsStarted ? "running" : "NOT running")}  ({PluginHost.PipeName})");
            sb.AppendLine($"Connected MCP servers (local + remote): {PluginHost.ActiveConnections}");
            sb.AppendLine($"Remote server: {(ServerProcessManager.IsServerRunning ? "running on " + ServerProcessManager.LocalUrl : "stopped")}");
            if (!string.IsNullOrEmpty(s.TunnelId))
                sb.AppendLine($"Dev Tunnel '{s.TunnelId}': {(ServerProcessManager.IsTunnelRunning ? "running" : "stopped")}{(ServerProcessManager.PublicUrl != null ? "  " + ServerProcessManager.PublicUrl : "")}");
            else
                sb.AppendLine("Dev Tunnel: not configured (remote clients outside this PC cannot reach it). See Settings.");
            sb.AppendLine();
            sb.AppendLine($"MCP URL: {ServerProcessManager.McpUrl}");
            sb.AppendLine($"Permissions: local = {s.LocalPermission}{(s.AllowCodeLocal ? " + code" : "")}, remote = {s.RemotePermission}{(s.AllowCodeRemote ? " + code" : "")}");
            var last = ActivityLog.LastCall;
            sb.AppendLine($"Last tool call: {(last.HasValue ? last.Value.ToString("HH:mm:ss") : "none")}");
            if (PluginHost.LastError != null) sb.AppendLine("\nError: " + PluginHost.LastError);
            if (ServerProcessManager.LastError != null) sb.AppendLine("\nError: " + ServerProcessManager.LastError);
            MessageBox.Show(Owner, sb.ToString(), title, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        /// <summary>Opens Contents\Manual.html of the installed bundle in the default browser.</summary>
        private static void OpenManual()
        {
            var pluginDir = System.IO.Path.GetDirectoryName(typeof(RibbonPlugin).Assembly.Location);
            var manual = System.IO.Path.GetFullPath(System.IO.Path.Combine(pluginDir, "..", "Manual.html"));
            if (!System.IO.File.Exists(manual)) throw new InvalidOperationException("Manual not found: " + manual);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(manual) { UseShellExecute = true });
        }

        private static void ShowActivityPane()
        {
            var record = NwApp.Plugins.FindPlugin(Ids.ActivityPaneName + "." + Ids.DeveloperId);
            if (record == null) throw new InvalidOperationException("Activity pane plugin not found.");
            if ((record.LoadedPlugin ?? record.LoadPlugin()) is DockPanePlugin pane)
            {
                pane.Visible = true;
                pane.ActivatePane();
            }
        }
    }

    /// <summary>Dockable pane listing recent tool calls.</summary>
    [Plugin(Ids.ActivityPaneName, Ids.DeveloperId, DisplayName = "MCP Activity")]
    [DockPanePlugin(520, 300)]
    public sealed class ActivityPanePlugin : DockPanePlugin
    {
        public override Control CreateControlPane() => new ActivityControl();

        public override void DestroyControlPane(Control pane) => pane.Dispose();
    }
}
