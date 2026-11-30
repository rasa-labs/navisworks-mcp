using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using NavisworksMcp.Shared;
using NavisworksMcp.Plugin.McpServer;
using NavisworksMcp.Plugin.Configuration;

namespace NavisworksMcp.Plugin.UI
{
    internal sealed class SettingsForm : Form
    {
        private readonly NumericUpDown _port = new NumericUpDown { Minimum = 1024, Maximum = 65535, Width = 90 };
        private readonly TextBox _apiKey = new TextBox { ReadOnly = true, Width = 300, UseSystemPasswordChar = true };
        private readonly TextBox _tunnelId = new TextBox { Width = 200 };
        private readonly TextBox _devTunnelPath = new TextBox { Width = 300 };
        private readonly TextBox _serverPath = new TextBox { Width = 300 };
        private readonly CheckBox _autoStart = new CheckBox { Text = "Start HTTP server automatically when Navisworks starts", AutoSize = true };
        private readonly ComboBox _localPerm = PermissionCombo();
        private readonly ComboBox _remotePerm = PermissionCombo();
        private readonly CheckBox _codeLocal = new CheckBox { Text = "Allow code execution for local clients", AutoSize = true };
        private readonly CheckBox _codeRemote = new CheckBox { Text = "Allow code execution for remote clients – not recommended", AutoSize = true, ForeColor = Color.Firebrick };

        public SettingsForm()
        {
            Text = "AI / MCP Settings";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(12);

            var s = Settings.Current;
            _port.Value = s.Port;
            _apiKey.Text = s.ApiKey;
            _tunnelId.Text = s.TunnelId;
            _devTunnelPath.Text = s.DevTunnelPath;
            _serverPath.Text = s.ServerPath;
            _autoStart.Checked = s.AutoStart;
            _localPerm.SelectedItem = s.LocalPermission == PermissionLevel.Code ? PermissionLevel.Modify : s.LocalPermission;
            _remotePerm.SelectedItem = s.RemotePermission == PermissionLevel.Code ? PermissionLevel.Modify : s.RemotePermission;
            _codeLocal.Checked = s.AllowCodeLocal;
            _codeRemote.Checked = s.AllowCodeRemote;

            var grid = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill };
            void Row(string label, Control c) { grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(0, 6, 8, 0) }); grid.Controls.Add(c); }
            void Full(Control c) { grid.Controls.Add(c); grid.SetColumnSpan(c, 2); }
            Label Header(string t) => new Label { Text = t, AutoSize = true, Font = new Font(Font, FontStyle.Bold), Padding = new Padding(0, 10, 0, 2) };

            Full(Header("HTTP server (remote clients)"));
            Row("Port", _port);
            var keyPanel = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            var show = new Button { Text = "Show", AutoSize = true };
            show.Click += (_, __) => _apiKey.UseSystemPasswordChar = !_apiKey.UseSystemPasswordChar;
            var regen = new Button { Text = "Regenerate", AutoSize = true };
            regen.Click += (_, __) =>
            {
                if (MessageBox.Show(this, "Generate a new API key? Remote clients using the old key will stop working.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                    _apiKey.Text = Settings.GenerateApiKey();
            };
            keyPanel.Controls.AddRange(new Control[] { _apiKey, show, regen });
            Row("API key (header X-API-Key)", keyPanel);
            Full(_autoStart);

            Full(Header("Dev Tunnel (makes the server reachable over HTTPS)"));
            Row("Tunnel id", _tunnelId);
            Row("devtunnel.exe (optional)", _devTunnelPath);
            var help = new LinkLabel { Text = "One-time setup: winget install Microsoft.devtunnel; devtunnel user login; devtunnel create nw-mcp; devtunnel port create nw-mcp -p 5310", AutoSize = true, MaximumSize = new Size(560, 0) };
            help.LinkClicked += (_, __) => Process.Start("https://learn.microsoft.com/azure/developer/dev-tunnels/get-started");
            Full(help);

            Full(Header("Permissions"));
            Row("Local clients (this PC)", _localPerm);
            Row("Remote clients (HTTP)", _remotePerm);
            Full(new Label { Text = "Read = query only · Interact = select/hide/color/zoom/run clash · Modify = create sets/tests, edit clash status, open/save files", AutoSize = true, MaximumSize = new Size(560, 0), ForeColor = SystemColors.GrayText });
            Full(_codeLocal);
            Full(_codeRemote);

            Full(Header("Advanced"));
            Row("Server DLL (optional)", _serverPath);

            var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, Padding = new Padding(0, 12, 0, 0) };
            var ok = new Button { Text = "Save", DialogResult = DialogResult.OK, AutoSize = true };
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
            ok.Click += (_, __) => SaveSettings();
            buttons.Controls.AddRange(new Control[] { cancel, ok });
            Full(buttons);

            AcceptButton = ok;
            CancelButton = cancel;
            Controls.Add(grid);
        }

        private static ComboBox PermissionCombo()
        {
            var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120 };
            c.Items.AddRange(new object[] { PermissionLevel.Read, PermissionLevel.Interact, PermissionLevel.Modify });
            return c;
        }

        private void SaveSettings()
        {
            var s = Settings.Current;
            bool restartNeeded = ServerProcessManager.IsServerRunning &&
                                 (s.Port != (int)_port.Value || s.ApiKey != _apiKey.Text || s.TunnelId != _tunnelId.Text.Trim());

            s.Port = (int)_port.Value;
            s.ApiKey = _apiKey.Text;
            s.TunnelId = _tunnelId.Text.Trim();
            s.DevTunnelPath = _devTunnelPath.Text.Trim();
            s.ServerPath = _serverPath.Text.Trim();
            s.AutoStart = _autoStart.Checked;
            s.LocalPermission = (PermissionLevel)_localPerm.SelectedItem;
            s.RemotePermission = (PermissionLevel)_remotePerm.SelectedItem;
            s.AllowCodeLocal = _codeLocal.Checked;
            s.AllowCodeRemote = _codeRemote.Checked;
            s.Save();

            if (restartNeeded)
                MessageBox.Show(this, "Stop and start the server for the port/key/tunnel change to take effect.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }
}
