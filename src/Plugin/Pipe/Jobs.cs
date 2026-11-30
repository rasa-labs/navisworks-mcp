using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace NavisworksMcp.Plugin.Pipe
{
    /// <summary>
    /// Long-running work (clash runs, opening files). The command returns quickly with a job id so
    /// clients with short tool timeouts can poll get_job_status.
    /// </summary>
    internal sealed class Job
    {
        public string Id { get; } = Guid.NewGuid().ToString("N").Substring(0, 12);
        public string Kind { get; set; }
        public string Status { get; set; } = "running";
        public DateTime StartedAt { get; } = DateTime.Now;
        public DateTime? FinishedAt { get; set; }
        public object Result { get; set; }
        public string Error { get; set; }
        internal ManualResetEventSlim Done { get; } = new ManualResetEventSlim(false);

        public object ToResult() => new Dictionary<string, object>
        {
            ["jobId"] = Id,
            ["kind"] = Kind,
            ["status"] = Status,
            ["startedAt"] = StartedAt,
            ["finishedAt"] = FinishedAt,
            ["elapsedSeconds"] = Math.Round(((FinishedAt ?? DateTime.Now) - StartedAt).TotalSeconds, 1),
            ["result"] = Result,
            ["error"] = Error,
            ["hint"] = Status == "running" ? "Still running. Call get_job_status with this jobId to check again." : null,
        };
    }

    /// <summary>Returned by a handler to tell the router to wait (briefly) for a job.</summary>
    internal sealed class JobTicket
    {
        public JobTicket(Job job, int defaultWaitSeconds) { Job = job; DefaultWaitSeconds = defaultWaitSeconds; }
        public Job Job { get; }
        public int DefaultWaitSeconds { get; }
    }

    internal static class Jobs
    {
        private static readonly ConcurrentDictionary<string, Job> All = new ConcurrentDictionary<string, Job>();

        /// <summary>Queue work on the UI thread; it starts after the current handler returns.</summary>
        public static JobTicket Start(string kind, Func<object> work, int defaultWaitSeconds = 20)
        {
            Prune();
            var job = new Job { Kind = kind };
            All[job.Id] = job;
            UiDispatcher.Post(() =>
            {
                try
                {
                    job.Result = work();
                    job.Status = "completed";
                }
                catch (Exception ex)
                {
                    job.Status = "failed";
                    job.Error = ex is CommandException ? ex.Message : ex.GetType().Name + ": " + ex.Message;
                }
                finally
                {
                    job.FinishedAt = DateTime.Now;
                    job.Done.Set();
                }
            });
            return new JobTicket(job, defaultWaitSeconds);
        }

        public static Job Get(string id) =>
            All.TryGetValue(id ?? "", out var job) ? job : throw new CommandException($"Unknown job id '{id}'.");

        public static IEnumerable<Job> Recent() => All.Values.OrderByDescending(j => j.StartedAt).Take(20);

        private static void Prune()
        {
            foreach (var old in All.Values.Where(j => j.FinishedAt.HasValue && j.FinishedAt < DateTime.Now.AddHours(-6)).ToList())
                All.TryRemove(old.Id, out _);
        }
    }
}
