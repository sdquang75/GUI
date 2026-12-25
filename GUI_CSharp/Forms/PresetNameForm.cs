using System;
using System.Drawing;
using System.Windows.Forms;

namespace GUI.Forms
{
    /// <summary>Asks for the name of an own color preset.</summary>
    public class PresetNameForm : Form
    {
        private readonly TextBox _txtName;

        public string PresetName => _txtName.Text.Trim();

        public PresetNameForm(string suggestedName)
        {
            this.Text = "Save Preset";
            this.SuspendLayout(); // until every control is added, or nothing gets scaled (see MainForm)
            this.AutoScaleDimensions = new SizeF(96F, 96F);
            this.AutoScaleMode = AutoScaleMode.Dpi;
            this.ClientSize = new Size(300, 112);
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.ShowInTaskbar = false;
            this.StartPosition = FormStartPosition.CenterParent;
            this.BackColor = Color.FromArgb(240, 240, 240);
            this.Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            this.Icon = Utils.IconHelper.GetAppIcon();

            var lblPrompt = new Label { Text = "Preset name:", Location = new Point(14, 12), AutoSize = true };
            _txtName = new TextBox { Text = suggestedName, Location = new Point(14, 34), Size = new Size(272, 24), MaxLength = 30 };
            var btnSave = new Utils.GreenButton
            {
                Text = "Save",
                Location = new Point(118, 72),
                Size = new Size(80, 28),
                BackColor = Color.White,
                DialogResult = DialogResult.OK,
                Enabled = PresetName != ""
            };
            var btnCancel = new Utils.GreenButton
            {
                Text = "Cancel",
                Location = new Point(206, 72),
                Size = new Size(80, 28),
                BackColor = Color.White,
                DialogResult = DialogResult.Cancel
            };
            _txtName.TextChanged += (s, e) => btnSave.Enabled = PresetName != "";

            this.Controls.Add(lblPrompt);
            this.Controls.Add(_txtName);
            this.Controls.Add(btnSave);
            this.Controls.Add(btnCancel);
            this.AcceptButton = btnSave;
            this.CancelButton = btnCancel;

            Utils.LayoutScaling.Finish(this);
        }
    }
}
