using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NavisworksMcp.Shared;
using NavisworksMcp.Plugin.Pipe;
using NavisworksMcp.Plugin.Configuration;

namespace NavisworksMcp.Plugin.McpServer
{
    /// <summary>
    /// Starts/stops the MCP server in HTTP mode (for remote clients) and,
    /// when a tunnel id is configured, `devtunnel host` to publish it over HTTPS.
    /// Local clients do not need this: they launch the server themselves in stdio mode.
    /// </summary>
    internal static class ServerProcessManager
    {
        private static Process _server;
        private static Process _tunnel;
        private static readonly object Gate = new object();
        private static readonly Regex TunnelUrl = new Regex(@"https://[a-z0-9\-]+\.[a-z0-9\-]+\.devtunnels\.ms/?", RegexOptions.IgnoreCase);

        public static bool IsServerRunning { get { lock (Gate) return IsAlive(_server); } }
        public static bool IsTunnelRunning { get { lock (Gate) return IsAlive(_tunnel); } }
        public static string PublicUrl { get; private set; }
        public static string LastError { get; private set; }

        public static string LocalUrl => $"http://127.0.0.1:{Settings.Current.Port}/mcp";

        /// <summary>URL to register in a remote client: the tunnel URL if available, else the local one.</summary>
        public static string McpUrl => PublicUrl != null ? PublicUrl.TrimEnd('/') + "/mcp" : LocalUrl;

        public static string ServerLogPath => Path.Combine(Protocol.LogDirectory, "server-http.log");

        public static string ResolveServerExe()
        {
            var s = Settings.Current;
            if (!string.IsNullOrWhiteSpace(s.ServerPath)) return s.ServerPath;
            // Bundle layout: Contents\v23\Plugin.dll  ->  Contents\Server\NavisworksMcp.Server.dll
            var pluginDir = Path.GetDirectoryName(typeof(ServerProcessManager).Assembly.Location);
            return Path.GetFullPath(Path.Combine(pluginDir, "..", "Server", "NavisworksMcp.Server.dll"));
        }

        /// <summary>
        /// The server ships framework-dependent and runs via dotnet.exe (Program Files), because managed-PC
        /// AppLocker policies typically block unsigned .exe files under the user profile.
        /// </summary>
        public static string ResolveDotnet()
        {
            var pf = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "dotnet.exe");
            return File.Exists(pf) ? pf : FindOnPath("dotnet.exe")
                ?? throw new FileNotFoundException("dotnet.exe not found. Install the ASP.NET Core Runtime 8 (x64): winget install Microsoft.DotNet.AspNetCore.8");
        }

        public static void Start(string pipeName)
        {
            lock (Gate)
            {
                LastError = null;
                var s = Settings.Current;
                if (!IsAlive(_server))
                {
                    var exe = ResolveServerExe();
                    if (!File.Exists(exe))
                        throw new FileNotFoundException("MCP server not found. Reinstall the bundle or set the path in Settings.", exe);

                    Directory.CreateDirectory(Protocol.LogDirectory);
                    var args = $"--http --port {s.Port} --pipe \"{pipeName}\"" + (s.AllowCodeRemote ? " --allow-code" : "");
                    bool isDll = exe.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
                    var psi = new ProcessStartInfo(isDll ? ResolveDotnet() : exe, isDll ? $"\"{exe}\" {args}" : args)
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        WorkingDirectory = Path.GetDirectoryName(exe),
                    };
                    // Pass the key via environment, never on the command line (visible in task manager).
                    psi.EnvironmentVariables[Protocol.ApiKeyEnvVar] = s.ApiKey;

                    _server = Process.Start(psi);
                    PipeToLog(_server, ServerLogPath);
                }

                if (!string.IsNullOrWhiteSpace(s.TunnelId) && !IsAlive(_tunnel))
                    StartTunnel(s);
            }
        }

        private static void StartTunnel(Settings s)
        {
            PublicUrl = null;
            var exe = string.IsNullOrWhiteSpace(s.DevTunnelPath) ? FindOnPath("devtunnel.exe") : s.DevTunnelPath;
            if (exe == null || !File.Exists(exe))
            {
                LastError = "devtunnel.exe not found. Install it (winget install Microsoft.devtunnel) or set its path in Settings.";
                return;
            }

            var psi = new ProcessStartInfo(exe, $"host {s.TunnelId}")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            _tunnel = Process.Start(psi);
            var log = Path.Combine(Protocol.LogDirectory, "devtunnel.log");
            _tunnel.OutputDataReceived += (_, e) => OnTunnelOutput(e.Data, log);
            _tunnel.ErrorDataReceived += (_, e) => OnTunnelOutput(e.Data, log);
            _tunnel.BeginOutputReadLine();
            _tunnel.BeginErrorReadLine();
        }

        private static void OnTunnelOutput(string line, string log)
        {
            if (line == null) return;
            try { File.AppendAllText(log, line + Environment.NewLine); } catch { }
            // "Connect via browser: https://abc123-5310.euw.devtunnels.ms" (skip the "-inspect" URL)
            var m = TunnelUrl.Match(line);
            if (m.Success && PublicUrl == null && m.Value.IndexOf("-inspect", StringComparison.OrdinalIgnoreCase) < 0)
                PublicUrl = m.Value.TrimEnd('/');
        }

        public static void Stop()
        {
            lock (Gate)
            {
                Kill(_server);
                Kill(_tunnel);
                _server = null;
                _tunnel = null;
                PublicUrl = null;
            }
        }

        private static void PipeToLog(Process p, string logPath)
        {
            void Write(string line)
            {
                if (line == null) return;
                try { File.AppendAllText(logPath, line + Environment.NewLine); } catch { }
            }
            p.OutputDataReceived += (_, e) => Write(e.Data);
            p.ErrorDataReceived += (_, e) => Write(e.Data);
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
        }

        private static bool IsAlive(Process p)
        {
            try { return p != null && !p.HasExited; } catch { return false; }
        }

        private static void Kill(Process p)
        {
            try { if (IsAlive(p)) p.Kill(); } catch { }
            try { p?.Dispose(); } catch { }
        }

        private static string FindOnPath(string exe)
        {
            var paths = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator);
            var candidates = paths.Select(p => { try { return Path.Combine(p.Trim(), exe); } catch { return null; } });
            var local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Links", exe);
            return candidates.Concat(new[] { local }).FirstOrDefault(p => p != null && File.Exists(p));
        }
    }
}
