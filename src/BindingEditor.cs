using System;
using System.Drawing;
using System.Windows.Forms;

namespace Switch2XInput
{
    internal sealed class KeyChoice
    {
        internal readonly int Code;
        internal KeyChoice(int code) { Code = code; }
        public override string ToString() { return BindingCatalog.KeyName(Code); }
    }

    internal sealed class CaptureKeyForm : Form
    {
        internal int KeyCode, Modifiers;
        internal CaptureKeyForm()
        {
            BackColor = Color.FromArgb(25,28,37); ForeColor = Color.FromArgb(237,237,245); Text = L.T("dialog.captureTitle"); Font = new Font("Yu Gothic UI", 11);
            ClientSize = new Size(440,115); FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; StartPosition = FormStartPosition.CenterParent;
            Controls.Add(new Label { Text = L.T("dialog.captureHelp"), Dock = DockStyle.Fill, Padding = new Padding(16), AutoSize = false });
        }
        private bool CaptureKey(Keys keyData)
        {
            int code = (int)(keyData & Keys.KeyCode);
            if (BindingCatalog.Modifier(code)) return true;
            if (!BindingCatalog.ValidKey(code)) return true;
            KeyCode = code;
            Modifiers = ((keyData & Keys.Control)!=0?1:0)|((keyData & Keys.Shift)!=0?2:0)|((keyData & Keys.Alt)!=0?4:0);
            DialogResult = DialogResult.OK; Close(); return true;
        }
        protected override bool ProcessCmdKey(ref Message message, Keys keyData) { return CaptureKey(keyData); }
        protected override void OnKeyDown(KeyEventArgs args)
        { if (CaptureKey(args.KeyData)) { args.Handled = true; args.SuppressKeyPress = true; } else base.OnKeyDown(args); }
    }

    internal sealed class KeyboardTestForm : Form, IMessageFilter
    {
        private readonly TextBox events;
        internal KeyboardTestForm()
        {
            BackColor = Color.FromArgb(25,28,37); ForeColor = Color.FromArgb(237,237,245); Text = L.T("dialog.testTitle"); Font = new Font("Yu Gothic UI", 10); ClientSize = new Size(530,300);
            StartPosition = FormStartPosition.CenterParent; KeyPreview = true;
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1, Padding = new Padding(12) };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); root.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100)); Controls.Add(root);
            root.Controls.Add(new Label { Text = L.T("dialog.testHelp"), AutoSize = true, MaximumSize = new Size(500,0), Margin = new Padding(0,0,0,12) });
            events = new TextBox { BackColor = Color.FromArgb(17,20,28), ForeColor = Color.FromArgb(237,237,245), Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical, AccessibleName = L.T("dialog.keyEvents") };
            root.Controls.Add(events);
            Shown += delegate { Application.AddMessageFilter(this); events.Focus(); };
            FormClosed += delegate { Application.RemoveMessageFilter(this); };
        }
        public bool PreFilterMessage(ref Message message)
        {
            var control = Control.FromChildHandle(message.HWnd);
            if (control != null && control.FindForm() == this && (message.Msg == 0x100 || message.Msg == 0x104 || message.Msg == 0x101 || message.Msg == 0x105))
            {
                int key = message.WParam.ToInt32(); bool released = message.Msg == 0x101 || message.Msg == 0x105;
                events.AppendText((released ? L.T("input.keyReleased") : L.T("input.keyPressed")) + BindingCatalog.KeyName(key) + Environment.NewLine);
                return true;
            }
            return false;
        }
    }
}
