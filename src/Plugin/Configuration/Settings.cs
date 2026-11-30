using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using NavisworksMcp.Shared;
using NavisworksMcp.Plugin.Pipe;

namespace NavisworksMcp.Plugin.Configuration
{
    /// <summary>User settings, stored in %APPDATA%\NavisworksMcp\settings.json.</summary>
    internal sealed class Settings
    {
        public int Port { get; set; } = Protocol.DefaultHttpPort;
        public string ApiKey { get; set; } = "";
        /// <summary>Persistent Dev Tunnel id (from `devtunnel create`). Empty = no tunnel, localhost only.</summary>
        public string TunnelId { get; set; } = "";
        /// <summary>Full path to devtunnel.exe; empty = look on PATH.</summary>
        public string DevTunnelPath { get; set; } = "";
        /// <summary>Full path to NavisworksMcp.Server.dll; empty = Contents\Server next to the plugin.</summary>
        public string ServerPath { get; set; } = "";
        public bool AutoStart { get; set; }
        /// <summary>Permission for local stdio clients (AI tools on this PC).</summary>
        public PermissionLevel LocalPermission { get; set; } = PermissionLevel.Modify;
        /// <summary>Permission for remote HTTP clients.</summary>
        public PermissionLevel RemotePermission { get; set; } = PermissionLevel.Interact;
        public bool AllowCodeLocal { get; set; }
        public bool AllowCodeRemote { get; set; }

        private static readonly object Gate = new object();
        private static Settings _current;

        public static Settings Current
        {
            get
            {
                lock (Gate)
                {
                    return _current ??= Load();
                }
            }
        }

        public bool IsAllowed(PermissionLevel required, string client)
        {
            bool remote = string.Equals(client, Protocol.ClientRemote, StringComparison.OrdinalIgnoreCase);
            if (required == PermissionLevel.Code) return remote ? AllowCodeRemote : AllowCodeLocal;
            var granted = remote ? RemotePermission : LocalPermission;
            if (granted == PermissionLevel.Code) granted = PermissionLevel.Modify;
            return required <= granted;
        }

        public static string GenerateApiKey()
        {
            var bytes = new byte[32];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
            return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        private static Settings Load()
        {
            Settings s = null;
            try
            {
                if (File.Exists(Protocol.SettingsPath))
                {
                    var d = Json.ParseObject(File.ReadAllText(Protocol.SettingsPath));
                    s = FromDictionary(new Args(d));
                }
            }
            catch
            {
                // Corrupt settings: fall back to defaults (and keep the old file for inspection).
                try { File.Copy(Protocol.SettingsPath, Protocol.SettingsPath + ".bad", true); } catch { }
            }

            s ??= new Settings();
            if (string.IsNullOrEmpty(s.ApiKey))
            {
                s.ApiKey = GenerateApiKey();
                s.Save();
            }
            return s;
        }

        public void Save()
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Protocol.SettingsPath));
                File.WriteAllText(Protocol.SettingsPath, Json.Serialize(new Dictionary<string, object>
                {
                    ["port"] = Port,
                    ["apiKey"] = ApiKey,
                    ["tunnelId"] = TunnelId,
                    ["devTunnelPath"] = DevTunnelPath,
                    ["serverPath"] = ServerPath,
                    ["autoStart"] = AutoStart,
                    ["localPermission"] = LocalPermission.ToString(),
                    ["remotePermission"] = RemotePermission.ToString(),
                    ["allowCodeLocal"] = AllowCodeLocal,
                    ["allowCodeRemote"] = AllowCodeRemote,
                }));
                _current = this;
            }
        }

        private static Settings FromDictionary(Args a)
        {
            var s = new Settings
            {
                Port = a.Int("port", Protocol.DefaultHttpPort),
                ApiKey = a.Str("apiKey", ""),
                TunnelId = a.Str("tunnelId", ""),
                DevTunnelPath = a.Str("devTunnelPath", ""),
                ServerPath = a.Str("serverPath", ""),
                AutoStart = a.Bool("autoStart", false),
                AllowCodeLocal = a.Bool("allowCodeLocal", false),
                AllowCodeRemote = a.Bool("allowCodeRemote", false),
            };
            if (Enum.TryParse(a.Str("localPermission", ""), true, out PermissionLevel lp)) s.LocalPermission = lp;
            if (Enum.TryParse(a.Str("remotePermission", ""), true, out PermissionLevel rp)) s.RemotePermission = rp;
            return s;
        }
    }
}
