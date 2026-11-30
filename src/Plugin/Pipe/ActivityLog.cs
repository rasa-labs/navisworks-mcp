using System;
using System.Collections.Generic;
using System.IO;
using NavisworksMcp.Shared;

namespace NavisworksMcp.Plugin.Pipe
{
    internal sealed class ActivityEntry
    {
        public DateTime Time { get; set; }
        public string Client { get; set; }
        public string Command { get; set; }
        public bool Ok { get; set; }
        public long DurationMs { get; set; }
        public string Detail { get; set; }
    }

    /// <summary>In-memory ring buffer of recent tool calls (shown in the "MCP Activity" pane) plus a daily log file.</summary>
    internal static class ActivityLog
    {
        private const int Capacity = 300;
        private static readonly LinkedList<ActivityEntry> Entries = new LinkedList<ActivityEntry>();
        private static readonly object Gate = new object();

        public static event EventHandler Changed;

        public static void Add(ActivityEntry entry)
        {
            lock (Gate)
            {
                Entries.AddFirst(entry);
                while (Entries.Count > Capacity) Entries.RemoveLast();
            }

            try
            {
                Directory.CreateDirectory(Protocol.LogDirectory);
                var file = Path.Combine(Protocol.LogDirectory, $"activity-{DateTime.Now:yyyyMMdd}.log");
                File.AppendAllText(file,
                    $"{entry.Time:O}\t{entry.Client}\t{entry.Command}\t{(entry.Ok ? "ok" : "error")}\t{entry.DurationMs}ms\t{entry.Detail}{Environment.NewLine}");
            }
            catch { /* logging must never break a command */ }

            try { Changed?.Invoke(null, EventArgs.Empty); } catch { }
        }

        public static List<ActivityEntry> Snapshot()
        {
            lock (Gate) return new List<ActivityEntry>(Entries);
        }

        public static DateTime? LastCall
        {
            get { lock (Gate) return Entries.First?.Value.Time; }
        }
    }
}
