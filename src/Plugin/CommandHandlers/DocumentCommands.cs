using System;
using System.CodeDom.Compiler;
using System.IO;
using System.Linq;
using Autodesk.Navisworks.Api;
using NavisworksMcp.Shared;
using Microsoft.CSharp;
using NwApp = Autodesk.Navisworks.Api.Application;
using NavisworksMcp.Plugin.NavisworksApi;
using NavisworksMcp.Plugin.Pipe;

namespace NavisworksMcp.Plugin.CommandHandlers
{
    /// <summary>Sets, files, and (opt-in) code execution.</summary>
    internal static class DocumentCommands
    {
        public static void Register(CommandRouter r)
        {
            r.Register(Commands.CreateSelectionSet, PermissionLevel.Modify, CreateSelectionSet);
            r.Register(Commands.CreateSearchSet, PermissionLevel.Modify, CreateSearchSet);
            r.Register(Commands.OpenFile, PermissionLevel.Modify, OpenFile);
            r.Register(Commands.AppendFile, PermissionLevel.Modify, AppendFile);
            r.Register(Commands.SaveFile, PermissionLevel.Modify, SaveFile, timeoutSeconds: 600);
            r.Register(Commands.PublishNwd, PermissionLevel.Modify, PublishNwd, timeoutSeconds: 600);
            r.Register(Commands.ExecuteCode, PermissionLevel.Code, ExecuteCode, timeoutSeconds: 300);
        }

        private static object CreateSelectionSet(CommandContext ctx)
        {
            var doc = ctx.Doc;
            var name = ctx.Args.RequireStr("name");
            var items = ItemResolver.Resolve(ctx);
            var set = new SelectionSet(items) { DisplayName = name };
            doc.SelectionSets.AddCopy(set);
            return new { created = name, type = "selection set", itemCount = items.Count };
        }

        private static object CreateSearchSet(CommandContext ctx)
        {
            var doc = ctx.Doc;
            var name = ctx.Args.RequireStr("name");
            var search = SearchBuilder.Build(doc, ctx.Args);
            var count = search.FindAll(doc, false).Count;
            doc.SelectionSets.AddCopy(new SelectionSet(search) { DisplayName = name });
            return new { created = name, type = "search set", currentMatchCount = count };
        }

        private static string RequireExistingFile(CommandContext ctx)
        {
            var path = ctx.Args.RequireStr("path");
            if (!File.Exists(path)) throw new CommandException($"File not found: {path}");
            return path;
        }

        private static object OpenFile(CommandContext ctx)
        {
            var path = RequireExistingFile(ctx);
            return Jobs.Start("open " + Path.GetFileName(path), () =>
            {
                if (!NwApp.ActiveDocument.TryOpenFile(path)) throw new CommandException($"Navisworks could not open {path}.");
                return new { opened = path, title = NwApp.ActiveDocument.Title, models = NwApp.ActiveDocument.Models.Count };
            }, defaultWaitSeconds: 25);
        }

        private static object AppendFile(CommandContext ctx)
        {
            var path = RequireExistingFile(ctx);
            return Jobs.Start("append " + Path.GetFileName(path), () =>
            {
                if (!NwApp.ActiveDocument.TryAppendFile(path)) throw new CommandException($"Navisworks could not append {path}.");
                return new { appended = path, models = NwApp.ActiveDocument.Models.Count };
            }, defaultWaitSeconds: 25);
        }

        private static object SaveFile(CommandContext ctx)
        {
            var doc = ctx.Doc;
            var path = ctx.Args.Str("path") ?? doc.FileName;
            if (string.IsNullOrEmpty(path)) throw new CommandException("The document has no file name yet. Provide 'path' (.nwf or .nwd).");
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext != ".nwf" && ext != ".nwd") throw new CommandException("Save path must end with .nwf or .nwd.");
            if (!doc.TrySaveFile(path)) throw new CommandException($"Navisworks could not save to {path}.");
            return new { saved = path };
        }

        private static object PublishNwd(CommandContext ctx)
        {
            var doc = ctx.Doc;
            var path = ctx.Args.RequireStr("path");
            if (!path.EndsWith(".nwd", StringComparison.OrdinalIgnoreCase)) throw new CommandException("Publish path must end with .nwd.");
            if (!doc.TryPublishFile(path, new NwdExportOptions(), new PublishProperties()))
                throw new CommandException($"Navisworks could not publish to {path}.");
            return new { published = path };
        }

        /// <summary>
        /// Compiles and runs a C# method body with access to `doc` (the active Document).
        /// Uses the .NET Framework CodeDom compiler (C# 5 syntax), so no extra assemblies are loaded.
        /// </summary>
        private static object ExecuteCode(CommandContext ctx)
        {
            var body = ctx.Args.RequireStr("code");
            if (!body.Contains("return")) body += "\nreturn null;";

            var source = @"
using System;
using System.Linq;
using System.Collections.Generic;
using Autodesk.Navisworks.Api;
using Autodesk.Navisworks.Api.Clash;
public static class McpScript
{
    public static object Run(Document doc)
    {
" + body + @"
    }
}";
            var parameters = new CompilerParameters { GenerateInMemory = true, GenerateExecutable = false, TreatWarningsAsErrors = false };
            parameters.ReferencedAssemblies.AddRange(new[]
            {
                "System.dll", "System.Core.dll", "System.Drawing.dll", "System.Windows.Forms.dll",
                typeof(Document).Assembly.Location,
                typeof(Autodesk.Navisworks.Api.Clash.DocumentClash).Assembly.Location,
            });

            CompilerResults compiled;
            using (var provider = new CSharpCodeProvider())
                compiled = provider.CompileAssemblyFromSource(parameters, source);

            if (compiled.Errors.HasErrors)
            {
                var errors = compiled.Errors.Cast<CompilerError>().Where(e => !e.IsWarning)
                    .Select(e => $"line {e.Line - 10}: {e.ErrorText}").Take(10);
                throw new CommandException("Compile errors (C# 5 syntax; `doc` is the active Document):\n" + string.Join("\n", errors));
            }

            var run = compiled.CompiledAssembly.GetType("McpScript").GetMethod("Run");
            object result;
            try { result = run.Invoke(null, new object[] { NwApp.ActiveDocument }); }
            catch (System.Reflection.TargetInvocationException ex) when (ex.InnerException != null)
            {
                throw new CommandException("Script error: " + ex.InnerException.GetType().Name + ": " + ex.InnerException.Message);
            }

            // Make sure the result can be serialized; fall back to ToString().
            try { Json.Serialize(result); return new { result }; }
            catch { return new { result = result?.ToString() }; }
        }
    }
}
