using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Navisworks.Api;
using Autodesk.Navisworks.Api.Clash;
using NavisworksMcp.Shared;
using NavisworksMcp.Plugin.NavisworksApi;
using NavisworksMcp.Plugin.Pipe;

namespace NavisworksMcp.Plugin.CommandHandlers
{
    /// <summary>Clash Detective: list/run tests, read and update results, create tests, export reports.</summary>
    internal static class ClashCommands
    {
        public static void Register(CommandRouter r)
        {
            r.Register(Commands.ListClashTests, PermissionLevel.Read, ListClashTests);
            r.Register(Commands.GetClashSummary, PermissionLevel.Read, GetClashSummary);
            r.Register(Commands.GetClashResults, PermissionLevel.Read, GetClashResults);
            r.Register(Commands.RunClashTest, PermissionLevel.Interact, RunClashTest);
            r.Register(Commands.ZoomToClash, PermissionLevel.Interact, ZoomToClash);
            r.Register(Commands.SetClashStatus, PermissionLevel.Modify, SetClashStatus);
            r.Register(Commands.AssignClash, PermissionLevel.Modify, AssignClash);
            r.Register(Commands.CreateClashTest, PermissionLevel.Modify, CreateClashTest);
            r.Register(Commands.ExportClashReport, PermissionLevel.Read, ExportClashReport, timeoutSeconds: 300);
        }

        // ---------- helpers ----------

        private static DocumentClashTests Tests(Document doc)
        {
            var clash = doc.GetClash() ?? throw new CommandException("Clash Detective is not available (Navisworks Manage is required).");
            return clash.TestsData;
        }

        internal static IEnumerable<ClashTest> AllTests(Document doc) =>
            SavedItems.Flatten(Tests(doc).Value.TestsRoot.Children, "", i => !(i is ClashTest)).Select(kv => kv.Value).OfType<ClashTest>();

        private static ClashTest FindTest(Document doc, string name) =>
            SavedItems.Find(Tests(doc).Value.TestsRoot.Children, name, i => i is ClashTest, i => !(i is ClashTest)) as ClashTest
            ?? throw new CommandException($"Clash test '{name}' not found. Use list_clash_tests.");

        private sealed class Row
        {
            public ClashResult Result;
            public string Group;
        }

        private static IEnumerable<Row> Results(ClashTest test)
        {
            foreach (var child in test.Children)
            {
                if (child is ClashResultGroup group)
                {
                    foreach (var r in group.Children.OfType<ClashResult>())
                        yield return new Row { Result = r, Group = group.DisplayName };
                }
                else if (child is ClashResult result)
                {
                    yield return new Row { Result = result };
                }
            }
        }

        private static Row FindResult(ClashTest test, string clash)
        {
            var rows = Results(test).ToList();
            return rows.FirstOrDefault(r => string.Equals(r.Result.Guid.ToString(), clash, StringComparison.OrdinalIgnoreCase))
                   ?? rows.FirstOrDefault(r => string.Equals(r.Result.DisplayName, clash, StringComparison.OrdinalIgnoreCase))
                   ?? throw new CommandException($"Clash '{clash}' not found in test '{test.DisplayName}'.");
        }

        private static Dictionary<string, int> StatusCounts(IEnumerable<Row> rows)
        {
            var counts = Enum.GetNames(typeof(ClashResultStatus)).ToDictionary(n => n, _ => 0);
            foreach (var r in rows) counts[r.Result.Status.ToString()]++;
            return counts;
        }

        private static Dictionary<string, object> TestInfo(ClashTest t, bool includeCounts)
        {
            var d = new Dictionary<string, object>
            {
                ["name"] = t.DisplayName,
                ["type"] = t.TestType.ToString(),
                ["status"] = t.Status.ToString(),
                ["tolerance"] = t.Tolerance,
                ["lastRun"] = t.LastRun,
            };
            if (includeCounts)
            {
                var rows = Results(t).ToList();
                d["resultCount"] = rows.Count;
                d["byStatus"] = StatusCounts(rows);
            }
            return d;
        }

        private static ClashResultStatus ParseStatus(string s) =>
            Enum.TryParse(s, true, out ClashResultStatus st)
                ? st
                : throw new CommandException($"Unknown status '{s}'. Use one of: {string.Join(", ", Enum.GetNames(typeof(ClashResultStatus)))}.");

        // ---------- commands ----------

        private static object ListClashTests(CommandContext ctx)
        {
            var tests = AllTests(ctx.Doc).Select(t => TestInfo(t, true)).ToList();
            return new { units = ctx.Doc.Units.ToString(), total = tests.Count, tests };
        }

        private static object GetClashSummary(CommandContext ctx)
        {
            var tests = AllTests(ctx.Doc).ToList();
            var perTest = tests.Select(t => TestInfo(t, true)).ToList();
            var allRows = tests.SelectMany(Results).ToList();
            return new
            {
                testCount = tests.Count,
                totalClashes = allRows.Count,
                byStatus = StatusCounts(allRows),
                openClashes = allRows.Count(r => r.Result.Status == ClashResultStatus.New || r.Result.Status == ClashResultStatus.Active),
                tests = perTest,
            };
        }

        private static object GetClashResults(CommandContext ctx)
        {
            var doc = ctx.Doc;
            var test = FindTest(doc, ctx.Args.RequireStr("test"));
            IEnumerable<Row> rows = Results(test);

            var statuses = ctx.Args.StrList("status").Select(ParseStatus).ToList();
            if (statuses.Count > 0) rows = rows.Where(r => statuses.Contains(r.Result.Status));

            var list = rows.OrderBy(r => r.Result.Distance).ToList();
            int limit = ctx.Args.Limit(50, 1000), offset = ctx.Args.Offset();
            return new Dictionary<string, object>
            {
                ["test"] = test.DisplayName,
                ["units"] = doc.Units.ToString(),
                ["total"] = list.Count,
                ["offset"] = offset,
                ["hasMore"] = offset + limit < list.Count,
                ["results"] = list.Skip(offset).Take(limit).Select(r => ResultInfo(doc, r)).ToList(),
            };
        }

        private static Dictionary<string, object> ResultInfo(Document doc, Row row)
        {
            var r = row.Result;
            object Item(ModelItem i) => i == null ? null : ItemIds.Summary(doc, i, includePath: true);
            return new Dictionary<string, object>
            {
                ["name"] = r.DisplayName,
                ["guid"] = r.Guid.ToString(),
                ["group"] = row.Group,
                ["status"] = r.Status.ToString(),
                ["distance"] = r.Distance,
                ["center"] = ItemIds.Point(r.Center),
                ["assignedTo"] = r.AssignedTo?.DisplayName,
                ["description"] = r.Description,
                ["createdTime"] = r.CreatedTime,
                ["item1"] = Item(r.Item1),
                ["item2"] = Item(r.Item2),
            };
        }

        private static object RunClashTest(CommandContext ctx)
        {
            var doc = ctx.Doc;
            var tests = Tests(doc);
            var name = ctx.Args.Str("test");
            bool all = string.IsNullOrEmpty(name) || name == "*" || name.Equals("all", StringComparison.OrdinalIgnoreCase);
            var test = all ? null : FindTest(doc, name);

            return Jobs.Start(all ? "run all clash tests" : "run clash test '" + test.DisplayName + "'", () =>
            {
                if (all) tests.TestsRunAllTests();
                else tests.TestsRunTest(test);

                // Re-read: running a test replaces the ClashTest objects.
                var ran = all ? AllTests(doc).ToList() : new List<ClashTest> { FindTest(doc, name) };
                return ran.Select(t => TestInfo(t, true)).ToList();
            });
        }

        private static object ZoomToClash(CommandContext ctx)
        {
            var doc = ctx.Doc;
            var test = FindTest(doc, ctx.Args.RequireStr("test"));
            var row = FindResult(test, ctx.Args.RequireStr("clash"));
            var vp = Tests(doc).TestsViewpointForResult(row.Result);
            if (vp != null) doc.CurrentViewpoint.CopyFrom(vp);

            var items = new ModelItemCollection();
            if (row.Result.Item1 != null) items.Add(row.Result.Item1);
            if (row.Result.Item2 != null) items.Add(row.Result.Item2);
            doc.CurrentSelection.CopyFrom(items);
            if (vp == null && items.Count > 0) VisualCommands.Zoom(doc, items);
            return ResultInfo(doc, row);
        }

        private static object SetClashStatus(CommandContext ctx)
        {
            var doc = ctx.Doc;
            var test = FindTest(doc, ctx.Args.RequireStr("test"));
            var status = ParseStatus(ctx.Args.RequireStr("status"));
            var names = ctx.Args.StrList("clashes");
            if (names.Count == 0) throw new CommandException("Provide 'clashes': a list of clash names or guids.");

            var tests = Tests(doc);
            var updated = new List<string>();
            foreach (var name in names)
            {
                // Look up again each time: editing a result can replace the objects in the test.
                var current = FindTest(doc, test.DisplayName);
                var row = FindResult(current, name);
                var assignee = row.Result.AssignedTo ?? new Assignee();
                tests.TestsEditResultStatus(row.Result, status, assignee);
                updated.Add(row.Result.DisplayName);
            }
            return new { test = test.DisplayName, status = status.ToString(), updated };
        }

        private static object AssignClash(CommandContext ctx)
        {
            var doc = ctx.Doc;
            var test = FindTest(doc, ctx.Args.RequireStr("test"));
            var assignee = ctx.Args.RequireStr("assignee");
            var names = ctx.Args.StrList("clashes");
            if (names.Count == 0) throw new CommandException("Provide 'clashes': a list of clash names or guids.");

            var tests = Tests(doc);
            var updated = new List<string>();
            foreach (var name in names)
            {
                var row = FindResult(FindTest(doc, test.DisplayName), name);
                tests.TestsEditResultAssignedTo(row.Result, new Assignee(assignee));
                updated.Add(row.Result.DisplayName);
            }
            return new { test = test.DisplayName, assignee, updated };
        }

        private static object CreateClashTest(CommandContext ctx)
        {
            var doc = ctx.Doc;
            var name = ctx.Args.RequireStr("name");
            if (AllTests(doc).Any(t => string.Equals(t.DisplayName, name, StringComparison.OrdinalIgnoreCase)))
                throw new CommandException($"A clash test named '{name}' already exists.");

            var test = new ClashTest { DisplayName = name };
            var typeText = ctx.Args.Str("type", "Hard");
            if (!Enum.TryParse(typeText, true, out ClashTestType type))
                throw new CommandException($"Unknown test type '{typeText}'. Use: {string.Join(", ", Enum.GetNames(typeof(ClashTestType)))}.");
            test.TestType = type;
            test.Tolerance = ctx.Args.Double("tolerance") ?? 0;

            ApplySelection(doc, test.SelectionA, ctx.Args.RequireStr("setA"));
            ApplySelection(doc, test.SelectionB, ctx.Args.RequireStr("setB"));
            test.SelectionA.SelfIntersect = ctx.Args.Bool("selfIntersect", false);

            var tests = Tests(doc);
            tests.TestsAddCopy(tests.Value.TestsRoot, test);

            if (ctx.Args.Bool("run", false))
            {
                ctx.Require(PermissionLevel.Interact, "running the clash test");
                var created = FindTest(doc, name);
                return Jobs.Start("run clash test '" + name + "'", () =>
                {
                    tests.TestsRunTest(created);
                    return TestInfo(FindTest(doc, name), true);
                });
            }
            return TestInfo(FindTest(doc, name), false);
        }

        /// <summary>Link the clash selection to a saved set (stays live if the set is a search set).</summary>
        private static void ApplySelection(Document doc, ClashSelection target, string setName)
        {
            var set = SavedItems.Find(doc.SelectionSets.Value, setName) as SelectionSet
                      ?? throw new CommandException($"Selection/search set '{setName}' not found. Use list_selection_sets.");
            var sources = new SelectionSourceCollection { doc.SelectionSets.CreateSelectionSource(set) };
            target.Selection.CopyFrom(sources);
        }

        private static object ExportClashReport(CommandContext ctx)
        {
            var doc = ctx.Doc;
            var name = ctx.Args.Str("test");
            var tests = string.IsNullOrEmpty(name) || name == "*" ? AllTests(doc).ToList() : new List<ClashTest> { FindTest(doc, name) };
            var statuses = ctx.Args.StrList("status").Select(ParseStatus).ToList();

            string path;
            if (ctx.Args.Has("path"))
            {
                ctx.Require(PermissionLevel.Modify, "writing a report to a custom path");
                path = ctx.Args.Str("path");
            }
            else
            {
                Directory.CreateDirectory(Protocol.OutputDirectory);
                path = Path.Combine(Protocol.OutputDirectory, $"clash-report-{DateTime.Now:yyyyMMdd-HHmmss}.csv");
            }

            var inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.AppendLine("Test;Clash;Group;Status;Distance;CenterX;CenterY;CenterZ;AssignedTo;Created;Item1 Id;Item1 Name;Item1 Path;Item2 Id;Item2 Name;Item2 Path;Description;Guid");
            int count = 0;
            foreach (var t in tests)
            {
                foreach (var row in Results(t))
                {
                    var r = row.Result;
                    if (statuses.Count > 0 && !statuses.Contains(r.Status)) continue;
                    string Csv(object o) => "\"" + (Convert.ToString(o, inv) ?? "").Replace("\"", "\"\"") + "\"";
                    string Id(ModelItem i) => i == null ? "" : ItemIds.ToId(doc, i);
                    sb.AppendLine(string.Join(";", new[]
                    {
                        Csv(t.DisplayName), Csv(r.DisplayName), Csv(row.Group), Csv(r.Status), Csv(r.Distance.ToString("0.####", inv)),
                        Csv(r.Center?.X.ToString("0.###", inv)), Csv(r.Center?.Y.ToString("0.###", inv)), Csv(r.Center?.Z.ToString("0.###", inv)),
                        Csv(r.AssignedTo?.DisplayName), Csv(r.CreatedTime?.ToString("yyyy-MM-dd HH:mm", inv)),
                        Csv(Id(r.Item1)), Csv(r.Item1?.DisplayName), Csv(r.Item1 == null ? "" : ItemIds.PathOf(r.Item1)),
                        Csv(Id(r.Item2)), Csv(r.Item2?.DisplayName), Csv(r.Item2 == null ? "" : ItemIds.PathOf(r.Item2)),
                        Csv(r.Description), Csv(r.Guid),
                    }));
                    count++;
                }
            }
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true)); // BOM so Excel reads UTF-8
            return new { file = path, rows = count, tests = tests.Count, format = "csv (semicolon separated)" };
        }
    }
}
