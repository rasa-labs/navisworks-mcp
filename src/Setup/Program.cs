using System.Diagnostics;
using System.IO.Compression;
using System.Management;
using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NavisworksMcp.Setup;

/// <summary>
/// Installs (or removes) the Navisworks MCP bundle for the current Windows user and registers the
/// stdio server with local AI clients (VS Code, Visual Studio, Copilot CLI, Claude Code).
/// </summary>
internal static class Program
{
    private const string ServerName = "navisworks";
    private static readonly string[] KnownClients = { "vscode", "visualstudio", "copilotcli", "claude" };

    private static readonly string AppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    private static readonly string UserProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private static readonly string ProgramFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
    private static readonly string BundleDir = Path.Combine(AppData, "Autodesk", "ApplicationPlugins", "NavisworksMcp.bundle");
    private static readonly string ServerDll = Path.Combine(BundleDir, "Contents", "Server", "NavisworksMcp.Server.dll");
    private static readonly string Dotnet = Path.Combine(ProgramFiles, "dotnet", "dotnet.exe");
    private static readonly string Version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "?";

    private static bool _quiet;

    private static int Main(string[] args)
    {
        bool uninstall = false;
        string[]? clients = null;
        foreach (var raw in args)
        {
            var arg = raw.TrimStart('/', '-').ToLowerInvariant();
            if (arg is "uninstall" or "u") uninstall = true;
            else if (arg is "quiet" or "q") _quiet = true;
            else if (arg.StartsWith("clients:") || arg.StartsWith("clients="))
                clients = arg["clients:".Length..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            else if (arg is "?" or "h" or "help") { PrintHelp(); return 0; }
            else { Console.Error.WriteLine($"Unknown option: {raw}"); PrintHelp(); return 2; }
        }
        if (clients != null && clients.Except(KnownClients.Append("none")).ToArray() is { Length: > 0 } unknown)
        {
            Console.Error.WriteLine($"Unknown client(s): {string.Join(", ", unknown)}. Use {string.Join(", ", KnownClients)} or none.");
            return 2;
        }

        int code;
        try { code = uninstall ? Uninstall() : Install(clients); }
        catch (Exception ex) { Fail(ex.Message); code = 1; }

        if (!_quiet && !Console.IsInputRedirected)
        {
            Console.WriteLine();
            Console.Write("Press any key to close...");
            Console.ReadKey(true);
        }
        return code;
    }

    private static void PrintHelp()
    {
        Console.WriteLine($"""
            Navisworks MCP {Version} setup

              NavisworksMcp-Setup.exe             Install for the current user and register AI clients
              NavisworksMcp-Setup.exe /uninstall  Remove the plugin and the client registrations (same as Uninstall.cmd)
              Install.cmd [options]               Same as the .exe, for PCs that block new .exe files
              Options:
                /clients:vscode,visualstudio,copilotcli,claude   Only these clients (default: every one found)
                /clients:none                                     Do not register any client
                /quiet                                            No questions, no "press any key"
            """);
    }

    // ---------------------------------------------------------------- install

    private static int Install(string[]? requested)
    {
        Header($"Navisworks MCP {Version} - install");

        if (!WaitForNavisworksClosed()) return 1;

        var products = FindNavisworks();
        if (products.Count > 0) Ok("Found " + string.Join(", ", products));
        else Warn("Navisworks Manage / Simulate 2026 or 2027 not found. The plugin is installed anyway and loads once Navisworks is installed.");

        bool runtimeOk = HasAspNetCore8();
        if (runtimeOk) Ok("ASP.NET Core Runtime 8 found");
        else Warn("ASP.NET Core Runtime 8 (x64) is missing: the MCP server cannot start without it.\n" +
                  "      Install it with:  winget install Microsoft.DotNet.AspNetCore.8\n" +
                  "      or from https://dotnet.microsoft.com/download/dotnet/8.0 (ASP.NET Core Runtime, Windows x64).");

        using var zip = Assembly.GetExecutingAssembly().GetManifestResourceStream("NavisworksMcp.bundle.zip")
            ?? throw new InvalidOperationException("This setup was built without the plugin bundle. Build it with build.ps1.");

        if (!StopRunningServers()) return 1;

        var staging = BundleDir + ".new";
        try
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
            using (var archive = new ZipArchive(zip, ZipArchiveMode.Read)) archive.ExtractToDirectory(staging);
            if (Directory.Exists(BundleDir)) Directory.Delete(BundleDir, true);
            Directory.Move(staging, BundleDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new IOException($"Could not replace {BundleDir}: {ex.Message}\n" +
                                  "      Close Navisworks, VS Code, Visual Studio and Claude Code, then run setup again.", ex);
        }
        Ok("Plugin installed to " + BundleDir);

        var clients = ResolveClients(requested);
        if (clients.Count == 0) Info("No AI client registered (use /clients:... to pick some).");
        foreach (var client in clients)
        {
            try { Register(client); }
            catch (Exception ex) { Warn($"{ClientTitle(client)}: {ex.Message}"); }
        }

        Console.WriteLine();
        Info("Next steps:");
        Info("  - Start Navisworks and open a model. The ribbon has a new 'AI / MCP' tab.");
        if (clients.Count > 0)
            Info("  - Restart your AI client (" + string.Join(", ", clients.Select(ClientTitle)) + ") so it picks up the 'navisworks' server.");
        Info("  - Ask, for example: \"Get the clash summary\".");
        Info("  - Manual: AI / MCP > Help in Navisworks, or Manual.html next to the setup.");
        if (!runtimeOk) Warn("Install the ASP.NET Core Runtime 8 first (see above).");
        return 0;
    }

    private static List<string> ResolveClients(string[]? requested)
    {
        if (requested != null) return requested.Where(c => c != "none").Distinct().ToList();

        var found = new List<string>();
        if (Directory.Exists(Path.Combine(AppData, "Code", "User"))) found.Add("vscode");
        if (VisualStudioInstalled()) found.Add("visualstudio");
        if (Directory.Exists(Path.Combine(UserProfile, ".copilot")) || FindOnPath("copilot") != null) found.Add("copilotcli");
        if (FindOnPath("claude") != null) found.Add("claude");
        return found;
    }

    private static void Register(string client)
    {
        if (!File.Exists(Dotnet)) throw new InvalidOperationException($"{Dotnet} not found. Install the ASP.NET Core Runtime 8.");

        JsonObject Stdio() => new() { ["type"] = "stdio", ["command"] = Dotnet, ["args"] = new JsonArray(ServerDll, "--stdio") };

        switch (client)
        {
            case "vscode":
                SetServerEntry(Path.Combine(AppData, "Code", "User", "mcp.json"), "servers", Stdio());
                break;
            case "visualstudio":
                SetServerEntry(Path.Combine(UserProfile, ".mcp.json"), "servers", Stdio());
                break;
            case "copilotcli":
                SetServerEntry(Path.Combine(UserProfile, ".copilot", "mcp-config.json"), "mcpServers", new JsonObject
                {
                    ["type"] = "local", ["command"] = Dotnet, ["args"] = new JsonArray(ServerDll, "--stdio"), ["tools"] = new JsonArray("*"),
                });
                break;
            case "claude":
                var claude = FindOnPath("claude") ?? throw new InvalidOperationException("claude not found on PATH.");
                RunTool(claude, $"mcp remove --scope user {ServerName}", ignoreFailure: true);
                RunTool(claude, $"mcp add --scope user {ServerName} -- \"{Dotnet}\" \"{ServerDll}\" --stdio");
                break;
        }
        Ok($"Registered with {ClientTitle(client)}");
    }

    // ---------------------------------------------------------------- uninstall

    private static int Uninstall()
    {
        Header($"Navisworks MCP {Version} - uninstall");
        if (!WaitForNavisworksClosed()) return 1;
        if (!StopRunningServers()) return 1;

        if (Directory.Exists(BundleDir))
        {
            Directory.Delete(BundleDir, true);
            Ok("Removed " + BundleDir);
        }
        else Info("Plugin was not installed.");

        RemoveServerEntry(Path.Combine(AppData, "Code", "User", "mcp.json"), "servers", "VS Code");
        RemoveServerEntry(Path.Combine(UserProfile, ".mcp.json"), "servers", "Visual Studio");
        RemoveServerEntry(Path.Combine(UserProfile, ".copilot", "mcp-config.json"), "mcpServers", "Copilot CLI");
        if (FindOnPath("claude") is { } claude && RunTool(claude, $"mcp remove --scope user {ServerName}", ignoreFailure: true))
            Ok("Removed from Claude Code");

        Info(@"Settings and the API key are kept in %APPDATA%\NavisworksMcp (delete that folder to remove them).");
        return 0;
    }

    // ---------------------------------------------------------------- helpers: processes

    private static bool WaitForNavisworksClosed()
    {
        while (Process.GetProcessesByName("Roamer").Length > 0)
        {
            if (_quiet || Console.IsInputRedirected) { Fail("Navisworks is running. Close it and run setup again."); return false; }
            Warn("Navisworks is running. Close it, then press Enter to continue (Esc cancels).");
            if (Console.ReadKey(true).Key == ConsoleKey.Escape) return false;
        }
        return true;
    }

    /// <summary>VS Code, Claude Code etc. keep "dotnet ...Server.dll --stdio" running, which locks the installed files.</summary>
    private static bool StopRunningServers()
    {
        var running = new List<int>();
        try
        {
            using var search = new ManagementObjectSearcher("SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name = 'dotnet.exe'");
            foreach (ManagementObject p in search.Get())
            {
                var cmd = p["CommandLine"] as string ?? "";
                if (cmd.Contains(ServerDll, StringComparison.OrdinalIgnoreCase)) running.Add(Convert.ToInt32(p["ProcessId"]));
            }
        }
        catch { return true; } // WMI unavailable: the file copy reports a lock if there is one

        if (running.Count == 0) return true;

        Warn($"{running.Count} Navisworks MCP server process(es) are running (started by VS Code, Visual Studio or Claude Code).\n" +
             "      They lock the plugin files and are stopped now; the AI client restarts its server when needed.");
        if (!_quiet && !Console.IsInputRedirected)
        {
            Console.Write("      Stop them? [Y/n] ");
            var key = Console.ReadKey();
            Console.WriteLine();
            if (key.Key == ConsoleKey.N) { Fail("Cancelled. Stop the 'navisworks' MCP server in your AI client and run setup again."); return false; }
        }
        foreach (var pid in running)
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                p.Kill();
                p.WaitForExit(5000);
            }
            catch { /* already gone */ }
        }
        Ok("Stopped the running MCP server process(es)");
        return true;
    }

    /// <summary>Runs a CLI that may be a .exe or an npm .cmd shim. Returns true on exit code 0.</summary>
    private static bool RunTool(string path, string arguments, bool ignoreFailure = false)
    {
        var isScript = path.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".bat", StringComparison.OrdinalIgnoreCase);
        var psi = isScript
            ? new ProcessStartInfo("cmd.exe", $"/d /s /c \"\"{path}\" {arguments}\"")
            : new ProcessStartInfo(path, arguments);
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0 && !ignoreFailure)
            throw new InvalidOperationException($"'{Path.GetFileName(path)} {arguments}' failed: {(stderr + stdout.Result).Trim()}");
        return p.ExitCode == 0;
    }

    // ---------------------------------------------------------------- helpers: detection

    private static List<string> FindNavisworks()
    {
        var found = new List<string>();
        foreach (var year in new[] { "2026", "2027" })
            foreach (var edition in new[] { "Manage", "Simulate" })
                if (File.Exists(Path.Combine(ProgramFiles, "Autodesk", $"Navisworks {edition} {year}", "Roamer.exe")))
                    found.Add($"Navisworks {edition} {year}");
        return found;
    }

    private static bool HasAspNetCore8()
    {
        var dir = Path.Combine(ProgramFiles, "dotnet", "shared", "Microsoft.AspNetCore.App");
        return Directory.Exists(dir) && Directory.GetDirectories(dir, "8.*").Length > 0;
    }

    private static bool VisualStudioInstalled()
    {
        var vswhere = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft Visual Studio", "Installer", "vswhere.exe");
        if (!File.Exists(vswhere)) return false;
        try
        {
            using var p = Process.Start(new ProcessStartInfo(vswhere, "-latest -property installationPath")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return !string.IsNullOrWhiteSpace(output);
        }
        catch { return false; }
    }

    private static string? FindOnPath(string name)
    {
        var exts = (Environment.GetEnvironmentVariable("PATHEXT") ?? ".EXE;.CMD;.BAT").Split(';', StringSplitOptions.RemoveEmptyEntries);
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
            foreach (var ext in exts)
            {
                try
                {
                    var candidate = Path.Combine(dir.Trim().Trim('"'), name + ext);
                    if (File.Exists(candidate)) return candidate;
                }
                catch (ArgumentException) { /* malformed PATH entry */ }
            }
        return null;
    }

    private static string ClientTitle(string client) => client switch
    {
        "vscode" => "GitHub Copilot in VS Code",
        "visualstudio" => "GitHub Copilot in Visual Studio",
        "copilotcli" => "GitHub Copilot CLI",
        "claude" => "Claude Code",
        _ => client,
    };

    // ---------------------------------------------------------------- helpers: JSON configs

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Reads a client config. VS Code allows // comments and trailing commas; they are accepted (comments are not kept).</summary>
    private static JsonObject ReadConfig(string path)
    {
        if (!File.Exists(path)) return new JsonObject();
        var text = File.ReadAllText(path);
        if (string.IsNullOrWhiteSpace(text)) return new JsonObject();
        try
        {
            return JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })
                as JsonObject ?? throw new InvalidDataException("not a JSON object");
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException)
        {
            throw new InvalidDataException($"Could not read {path} ({ex.Message}). Add the '{ServerName}' server by hand (see Manual.html).");
        }
    }

    private static void WriteConfig(string path, JsonObject config)
    {
        if (File.Exists(path)) File.Copy(path, path + ".bak", true);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, config.ToJsonString(WriteOptions), new UTF8Encoding(false));
    }

    private static void SetServerEntry(string path, string sectionName, JsonObject entry)
    {
        var config = ReadConfig(path);
        if (config[sectionName] is not JsonObject section)
        {
            section = new JsonObject();
            config[sectionName] = section;
        }
        section[ServerName] = entry;
        WriteConfig(path, config);
    }

    private static void RemoveServerEntry(string path, string sectionName, string clientTitle)
    {
        if (!File.Exists(path)) return;
        try
        {
            var config = ReadConfig(path);
            if (config[sectionName] is JsonObject section && section.Remove(ServerName))
            {
                WriteConfig(path, config);
                Ok("Removed from " + clientTitle);
            }
        }
        catch (Exception ex) { Warn($"{clientTitle}: {ex.Message}"); }
    }

    // ---------------------------------------------------------------- helpers: console

    private static void Header(string text)
    {
        Console.WriteLine();
        Console.WriteLine("  " + text);
        Console.WriteLine("  " + new string('-', text.Length));
        Console.WriteLine();
    }

    private static void Ok(string text) => Line("  OK  ", ConsoleColor.Green, text);
    private static void Warn(string text) => Line("  !!  ", ConsoleColor.Yellow, text);
    private static void Fail(string text) => Line(" FAIL ", ConsoleColor.Red, text);
    private static void Info(string text) => Console.WriteLine("      " + text);

    private static void Line(string tag, ConsoleColor color, string text)
    {
        var old = Console.ForegroundColor;
        Console.ForegroundColor = color;
        Console.Write(tag);
        Console.ForegroundColor = old;
        Console.WriteLine(text);
    }
}
