using System;
using System.Drawing;
using System.Windows.Forms;
using NavisworksMcp.Plugin.Pipe;

namespace NavisworksMcp.Plugin.UI
{
    /// <summary>Lists recent MCP tool calls so the Navisworks user can see what the AI is doing.</summary>
    internal sealed class ActivityControl : UserControl
    {
        private readonly ListView _list;

        public ActivityControl()
        {
            _list = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                HeaderStyle = ColumnHeaderStyle.Nonclickable,
                ShowItemToolTips = true,
            };
            _list.Columns.Add("Time", 70);
            _list.Columns.Add("Client", 60);
            _list.Columns.Add("Command", 150);
            _list.Columns.Add("ms", 55, HorizontalAlignment.Right);
            _list.Columns.Add("Details", 400);
            Controls.Add(_list);

            ActivityLog.Changed += OnChanged;
            Refill();
        }

        private void OnChanged(object sender, EventArgs e)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(new Action(Refill)); } catch (InvalidOperationException) { }
        }

        private void Refill()
        {
            _list.BeginUpdate();
            _list.Items.Clear();
            foreach (var e in ActivityLog.Snapshot())
            {
                var item = new ListViewItem(new[]
                {
                    e.Time.ToString("HH:mm:ss"), e.Client, e.Command, e.DurationMs.ToString(), e.Detail ?? "",
                })
                {
                    ForeColor = e.Ok ? SystemColors.WindowText : Color.Firebrick,
                    ToolTipText = e.Detail,
                };
                _list.Items.Add(item);
            }
            _list.EndUpdate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) ActivityLog.Changed -= OnChanged;
            base.Dispose(disposing);
        }
    }
}
