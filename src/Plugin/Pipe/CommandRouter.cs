using System;
using System.Collections.Generic;
using System.Diagnostics;
using Autodesk.Navisworks.Api;
using NavisworksMcp.Shared;
using NwApp = Autodesk.Navisworks.Api.Application;
using NavisworksMcp.Plugin.McpServer;
using NavisworksMcp.Plugin.Configuration;

namespace NavisworksMcp.Plugin.Pipe
{
    internal sealed class CommandContext
    {
        public CommandContext(Args args, string client)
        {
            Args = args;
            Client = client;
        }

        public Args Args { get; }
        public string Client { get; }
        public bool IsRemote => string.Equals(Client, Protocol.ClientRemote, StringComparison.OrdinalIgnoreCase);

        /// <summary>The active document, or an error when nothing is open.</summary>
        public Document Doc
        {
            get
            {
                var doc = NwApp.ActiveDocument;
                if (doc == null || doc.IsClear)
                    throw new CommandException("No model is open in Navisworks. Open an NWD/NWF/NWC file first.");
                return doc;
            }
        }

        /// <summary>For handlers that do extra work (e.g. select results) only when the client may.</summary>
        public void Require(PermissionLevel level, string what)
        {
            if (!Settings.Current.IsAllowed(level, Client))
                throw new CommandException(
                    $"Not allowed: {what} needs permission '{level}'. The Navisworks user can change this in AI / MCP > Settings.");
        }
    }

    /// <summary>Maps command names to handlers, enforces permissions and runs them on the UI thread.</summary>
    internal sealed class CommandRouter
    {
        private sealed class Entry
        {
            public PermissionLevel Level;
            public Func<CommandContext, object> Handler;
            public TimeSpan Timeout;
            public bool OnUiThread;
        }

        private readonly Dictionary<string, Entry> _handlers = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);

        public void Register(string command, PermissionLevel level, Func<CommandContext, object> handler,
            int timeoutSeconds = 120, bool onUiThread = true)
        {
            _handlers[command] = new Entry
            {
                Level = level,
                Handler = handler,
                Timeout = TimeSpan.FromSeconds(timeoutSeconds),
                OnUiThread = onUiThread,
            };
        }

        public IEnumerable<string> CommandNames => _handlers.Keys;

        /// <summary>Executes a request and returns the response object (never throws).</summary>
        public Dictionary<string, object> Handle(object id, string command, Dictionary<string, object> rawArgs, string client)
        {
            var args = new Args(rawArgs);
            var sw = Stopwatch.StartNew();
            var response = new Dictionary<string, object> { ["id"] = id };
            try
            {
                if (PluginHost.LocalClientsBlocked && !string.Equals(client, Protocol.ClientRemote, StringComparison.OrdinalIgnoreCase))
                    throw new CommandException(
                        "Local AI clients are blocked in this Navisworks session. The Navisworks user can allow them again with AI / MCP > Allow Local.");

                if (string.IsNullOrEmpty(command) || !_handlers.TryGetValue(command, out var entry))
                    throw new CommandException($"Unknown command '{command}'.");

                if (!Settings.Current.IsAllowed(entry.Level, client))
                    throw new CommandException(entry.Level == PermissionLevel.Code
                        ? $"Code execution is disabled for {client} clients. The Navisworks user can enable it in AI / MCP > Settings."
                        : $"Not allowed: '{command}' needs permission '{entry.Level}', but {client} clients are limited. The Navisworks user can change this in AI / MCP > Settings.");

                var ctx = new CommandContext(args, client);
                var result = entry.OnUiThread
                    ? UiDispatcher.Invoke(() => { try { return entry.Handler(ctx); } finally { DiscoveryFile.RefreshIfChanged(); } }, entry.Timeout)
                    : entry.Handler(ctx);

                if (result is JobTicket ticket)
                {
                    var wait = Math.Max(0, Math.Min(args.Int("waitSeconds", ticket.DefaultWaitSeconds), 600));
                    ticket.Job.Done.Wait(TimeSpan.FromSeconds(wait));
                    result = ticket.Job.ToResult();
                }

                response["ok"] = true;
                response["result"] = result;
                ActivityLog.Add(new ActivityEntry { Time = DateTime.Now, Client = client, Command = command, Ok = true, DurationMs = sw.ElapsedMilliseconds, Detail = Summarize(rawArgs) });
            }
            catch (Exception ex)
            {
                var message = ex is CommandException ? ex.Message : ex.GetType().Name + ": " + ex.Message;
                response["ok"] = false;
                response["error"] = message;
                ActivityLog.Add(new ActivityEntry { Time = DateTime.Now, Client = client, Command = command, Ok = false, DurationMs = sw.ElapsedMilliseconds, Detail = message });
            }
            return response;
        }

        private static string Summarize(Dictionary<string, object> rawArgs)
        {
            try
            {
                if (rawArgs == null || rawArgs.Count == 0) return "";
                var s = Json.Serialize(rawArgs);
                return s.Length > 200 ? s.Substring(0, 200) + "..." : s;
            }
            catch { return ""; }
        }
    }
}
