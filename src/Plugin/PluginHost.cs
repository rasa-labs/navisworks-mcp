using System;
using System.Reflection;
using NwApp = Autodesk.Navisworks.Api.Application;
using NavisworksMcp.Plugin.CommandHandlers;
using NavisworksMcp.Plugin.Pipe;
using NavisworksMcp.Plugin.McpServer;
using NavisworksMcp.Plugin.Configuration;

namespace NavisworksMcp.Plugin
{
    internal static class PluginInfo
    {
#if NW2026
        public const string NavisworksYear = "2026";
#elif NW2027
        public const string NavisworksYear = "2027";
#else
        public const string NavisworksYear = "unknown";
#endif
        public static readonly string Version = typeof(PluginInfo).Assembly.GetName().Version.ToString(3);
        public static readonly DateTime StartedAt = DateTime.Now;

        public static string ProductName
        {
            get
            {
                try { return NwApp.Version.RuntimeProductName; }
                catch { return "Navisworks " + NavisworksYear; }
            }
        }
    }

    /// <summary>Owns the long-lived pieces: UI dispatcher, command router, pipe listener, HTTP server process.</summary>
    internal static class PluginHost
    {
        private static PipeServer _pipe;
        public static string LastError { get; private set; }

        public static bool IsStarted => _pipe != null && _pipe.IsRunning;
        public static string PipeName => _pipe?.PipeName;
        public static int ActiveConnections => _pipe?.ActiveConnections ?? 0;

        /// <summary>
        /// AI / MCP > Block Local: refuse requests from local stdio clients.
        /// Their server process belongs to the client (e.g. the editor), so Navisworks cannot stop it; it can only refuse its calls.
        /// Session only: every Navisworks start allows local clients again.
        /// </summary>
        public static volatile bool LocalClientsBlocked;

        /// <summary>Called on the UI thread when Navisworks loads the plugin.</summary>
        public static void Start()
        {
            if (_pipe != null) return;
            try
            {
                UiDispatcher.Initialize();

                var router = new CommandRouter();
                ModelCommands.Register(router);
                VisualCommands.Register(router);
                ClashCommands.Register(router);
                DocumentCommands.Register(router);

                _pipe = new PipeServer(router);
                _pipe.Start();
                DiscoveryFile.Write(_pipe.PipeName, NwApp.ActiveDocument?.Title);

                NwApp.ActiveDocumentChanged += (_, __) => { HookDocument(NwApp.ActiveDocument); DiscoveryFile.RefreshIfChanged(); };
                HookDocument(NwApp.ActiveDocument);

                if (Settings.Current.AutoStart)
                    StartHttpServer();
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
            }
        }

        private static Autodesk.Navisworks.Api.Document _hookedDoc;

        /// <summary>Keeps the discovery file's document title current. FileNameChanged alone is not raised for every open (e.g. ACC cloud models).</summary>
        private static void HookDocument(Autodesk.Navisworks.Api.Document doc)
        {
            if (doc == null || ReferenceEquals(doc, _hookedDoc)) return;
            _hookedDoc = doc;
            doc.FileNameChanged += (_, __) => DiscoveryFile.RefreshIfChanged();
            doc.FileSaved += (_, __) => DiscoveryFile.RefreshIfChanged();
            doc.Models.CollectionChanged += (_, __) => DiscoveryFile.RefreshIfChanged();
            doc.Models.SceneLoaded += (_, __) => DiscoveryFile.RefreshIfChanged();
        }

        public static void StartHttpServer()
        {
            if (_pipe == null) Start();
            ServerProcessManager.Start(_pipe.PipeName);
        }

        public static void StopHttpServer() => ServerProcessManager.Stop();

        public static void Stop()
        {
            try { ServerProcessManager.Stop(); } catch { }
            try { _pipe?.Dispose(); } catch { }
            _pipe = null;
            DiscoveryFile.Delete();
            UiDispatcher.Shutdown();
        }
    }
}
