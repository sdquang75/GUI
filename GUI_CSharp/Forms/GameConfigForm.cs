using System;
using System.Text.Json;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using GUI.Config;
using GUI.Engine;

namespace GUI.Forms
{
    public class GameConfigForm : Form
    {
        private readonly string _exeName;
        private GameProfile _profile;
        // As opened, or as of the last Apply: what Revert goes back to
        private GameProfile _savedProfile;
        private string? _savedText;
        private readonly IVibranceEngine? _vibrance;
        private readonly GammaEngine? _gammaEngine;

        private bool _isTesting = false;
        private GammaState _prevGammaState;

        private TrackBar _tbVibrance;
        private Label _lblVibranceVal;

        private CheckBox _chkGamma;
        private TrackBar _tbGamma;
        private Label _lblGammaVal;

        private CheckBox _chkBoost;
        private TrackBar _tbBoost;
        private Label _lblBoostVal;

        // Global "Affect game monitor only" setting; the Test preview then uses the monitor this dialog is on
        private readonly Func<bool> _gameMonitorOnly;
        private string? _prevTargetDisplay;

        // Color filter
        private GroupBox _gbVib, _gbGamma, _gbBoost, _gbColor;
        private ComboBox _cbPreset;
        private LinkLabel _lnkPreset;
        private TrackBar _tbTemperature, _tbTint, _tbKey, _tbPictureContrast, _tbHighlights, _tbShadows, _tbSplitTone, _tbFade;
        private Label _lblTemperatureVal, _lblTintVal, _lblKeyVal, _lblPictureContrastVal, _lblHighlightsVal, _lblShadowsVal, _lblSplitToneVal, _lblFadeVal;

        // Per-map looks (CS2 only). The sliders edit one look at a time: _profile's own (null) or the one of _editMap.
        private const string DefaultMapItem = "Default";
        private static readonly string[] KnownMaps =
        {
            "de_ancient", "de_anubis", "de_cache", "de_dust2", "de_inferno", "de_mirage",
            "de_nuke", "de_overpass", "de_train", "de_vertigo"
        };
        private ComboBox? _cbMap;
        private CheckBox? _chkOwnLook;
        private LinkLabel? _lnkDeleteMap;
        private Panel _content;
        private Size _fullSize;
        private LinkLabel? _lblNowPlaying;
        private string? _playingMap = null;
        private Label? _lblMapLocked;
        private string? _editMap = null;
        private readonly Dictionary<string, ColorLook> _removedLooks = new(StringComparer.OrdinalIgnoreCase);
        // Set while controls are filled from a look, so they neither preview nor react one by one
        private bool _loadingLook = false;

        private GroupBox? _gbAntiFlash;
        private CheckBox? _chkAntiFlash;
        private TrackBar? _tbMaxDim;
        private Label? _lblMaxDimVal;
        private Button? _btnSetup;
        private Label? _lblSetupStatus;
        private Label? _lblGsiConnection;
        private System.Windows.Forms.Timer? _statusTimer;
        private Cs2GsiListener? _gsiListener;

        private Button _btnSave;
        private Button _btnApply;
        private LinkLabel _lnkRevert;
        private Button _btnTest;
        private Button _btnCancel;

        public GameProfile ResultProfile { get; private set; }

        /// <summary>Apply was pressed: save ResultProfile, the dialog stays open. False = it could not be saved.</summary>
        public event Func<bool>? Applied;

        /// <summary>Shows the preview through the running game's profile (its monitor, its black flash). False = no game in focus.</summary>
        public Func<bool>? ReapplyRunningGame { get; set; }

        /// <summary>What the sliders show while Test Preview runs, else null.</summary>
        public ColorLook? PreviewLook
        {
            get
            {
                if (!_isTesting) return null;
                var look = new ColorLook();
                ReadSliders(look);
                return look;
            }
        }

        public GameConfigForm(string exeName, GameProfile? initialProfile = null, IVibranceEngine? vibrance = null, GammaEngine? gamma = null, Cs2GsiListener? gsi = null, Func<bool>? gameMonitorOnly = null,
            Dictionary<string, ColorLook>? ownPresets = null, Func<bool>? savePresets = null)
        {
            _exeName = exeName;
            _gameMonitorOnly = gameMonitorOnly ?? (() => false);
            _vibrance = vibrance;
            _gammaEngine = gamma;
            _gsiListener = gsi;
            _ownPresets = ownPresets ?? new Dictionary<string, ColorLook>(StringComparer.OrdinalIgnoreCase);
            _savePresets = savePresets ?? (() => true);

            // A copy: the looks are edited in place while switching between maps, and Cancel must drop all of it
            _profile = initialProfile?.Clone() ?? new GameProfile
            {
                Name = Path.GetFileNameWithoutExtension(exeName),
                VibranceEnabled = true,
                Vibrance = 50,
                GammaEnabled = false,
                Gamma = 1.80,
                BoostEnabled = false,
                Boost = 0
            };
            ResultProfile = _profile;
            _savedProfile = _profile.Clone();

            InitializeComponent();
            LoadProfileData();
            // CS2 is on a map with its own colors: those are what is on screen, so start there instead of Default
            if (_cbMap?.Enabled == true && _playingMap != null && _profile.Maps.ContainsKey(_playingMap)) TogglePlayingMap();
            MarkSaved();
            WatchForChanges(this);

            // Dragged to another monitor
            this.ResizeEnd += (s, e) => { if (_gameMonitorOnly()) ApplyPreview(); };
            this.FormClosing += (s, e) =>
            {
                _statusTimer?.Stop();
                _statusTimer?.Dispose();
                if (_isTesting)
                {
                    RevertPreview();
                    _isTesting = false;
                }
            };
        }

        private void InitializeComponent()
        {
            this.Text = $"{_exeName} - Game Profile Configuration";
            bool isCs2 = string.Equals(_exeName, "cs2.exe", StringComparison.OrdinalIgnoreCase);

            // 14px outer margins, 328px wide columns. Two columns, so the buttons stay on small / highly scaled screens.
            const int colWidth = 328;
            const int leftColX = 14;
            const int rightColX = leftColX + colWidth + 14;
            int contentW = rightColX + colWidth - leftColX;
            int clientW = leftColX + contentW + leftColX;

            const int trackH = 32; // TrackBar ignores Size.Height unless AutoSize = false (default 45px overlaps the next row)
            const int colorH = 320;
            // CS2: the map row on top, then 100+183+183 on the left and 320+154 on the right (8px gaps, both 482).
            // Others: 100+320 on the left, 210+210 on the right (both 428)
            int topY = isCs2 ? 12 + 58 + 8 : 12;
            int columnBottom = topY + (isCs2 ? 482 : 428);
            int separatorY = columnBottom + 10;
            int btnY = separatorY + 10;
            int clientH = btnY + 30 + 12;

            // Scale the hand-placed layout with the system DPI, otherwise larger fonts overlap fixed positions.
            // Layout stays suspended until every control is added: setting AutoScaleMode on a live form scales it on
            // the spot, while it is still empty, and nothing added later would be scaled.
            this.SuspendLayout();
            this.AutoScaleDimensions = new SizeF(96F, 96F);
            this.AutoScaleMode = AutoScaleMode.Dpi;
            this.ClientSize = new Size(clientW, clientH);
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.StartPosition = FormStartPosition.CenterParent;
            this.BackColor = Color.FromArgb(243, 244, 246);
            this.Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            this.Icon = Utils.IconHelper.GetAppIcon();

            // Settings scroll when the screen is too low for them (OnLoad); the buttons below always stay in view
            _content = new Panel { Dock = DockStyle.Fill };
            var bottomBar = new Panel { Dock = DockStyle.Bottom, Height = clientH - separatorY };

            // Group 1: In-game Vibrance Level
            const int vibH = 100;
            var gbVib = new GroupBox
            {
                Text = "In-game Vibrance Level",
                Location = new Point(leftColX, topY),
                Size = new Size(colWidth, vibH),
                Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point)
            };

            _lblVibranceVal = new Label
            {
                Text = "50%",
                Location = new Point(246, 22),
                Size = new Size(70, 20),
                TextAlign = ContentAlignment.MiddleRight,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold, GraphicsUnit.Point)
            };

            _tbVibrance = new Utils.StepTrackBar
            {
                Minimum = 0,
                Maximum = 100,
                Value = 50,
                TickFrequency = 10,
                AutoSize = false,
                Location = new Point(10, 46),
                Size = new Size(308, trackH)
            };
            _tbVibrance.ValueChanged += (s, e) =>
            {
                _lblVibranceVal.Text = $"{_tbVibrance.Value}%";
                if (!_loadingLook)
                {
                    _ownVibrance[_editMap ?? ""] = _tbVibrance.Value;
                    if (_custom != null) _custom = (_custom.Value.Tone, _tbVibrance.Value);
                    SyncPreset();
                }
                if (_isTesting) ApplyPreview();
            };

            gbVib.Controls.Add(_lblVibranceVal);
            gbVib.Controls.Add(_tbVibrance);

            // Group 2: Gamma Setting
            int gammaX = isCs2 ? leftColX : rightColX;
            int gammaY = isCs2 ? topY + vibH + 8 : topY;
            int gammaH = isCs2 ? 183 : 210;
            var gbGamma = new GroupBox
            {
                Text = "Gamma Setting",
                Location = new Point(gammaX, gammaY),
                Size = new Size(colWidth, gammaH),
                Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point)
            };

            _chkGamma = new Utils.GreenCheckBox
            {
                Text = "Enable Gamma",
                Location = new Point(12, 24),
                AutoSize = true
            };
            _chkGamma.CheckedChanged += (s, e) =>
            {
                UpdateGammaControlsEnabled();
                if (_isTesting) ApplyPreview();
            };

            _lblGammaVal = new Label
            {
                Text = "1.80",
                Location = new Point(246, 24),
                Size = new Size(70, 20),
                TextAlign = ContentAlignment.MiddleRight,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold, GraphicsUnit.Point)
            };

            _tbGamma = new Utils.StepTrackBar
            {
                Minimum = 140,
                Maximum = 240,
                Value = 180,
                TickFrequency = 10,
                AutoSize = false,
                Location = new Point(10, 50),
                Size = new Size(308, trackH)
            };
            _tbGamma.ValueChanged += (s, e) =>
            {
                _lblGammaVal.Text = $"{(_tbGamma.Value / 100.0):0.00}";
                if (_isTesting) ApplyPreview();
            };

            gbGamma.Controls.Add(_chkGamma);
            gbGamma.Controls.Add(_lblGammaVal);
            gbGamma.Controls.Add(_tbGamma);

            var lblGammaTip = new Label
            {
                Text = "Default is 2.20. Lower values brighten dark areas.",
                Location = new Point(12, 100),
                Size = new Size(304, 20),
                ForeColor = Color.FromArgb(100, 100, 100),
                Font = new Font("Segoe UI", 8F, FontStyle.Regular, GraphicsUnit.Point)
            };
            gbGamma.Controls.Add(lblGammaTip);

            // Group 3: Black Boost
            int boostY = gammaY + gammaH + 8;
            int boostH = gammaH;
            var gbBoost = new GroupBox
            {
                Text = "Black Boost",
                Location = new Point(gammaX, boostY),
                Size = new Size(colWidth, boostH),
                Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point)
            };

            _chkBoost = new Utils.GreenCheckBox
            {
                Text = "Enable Black Boost",
                Location = new Point(12, 24),
                AutoSize = true
            };
            _chkBoost.CheckedChanged += (s, e) =>
            {
                UpdateBoostControlsEnabled();
                if (_isTesting) ApplyPreview();
            };

            _lblBoostVal = new Label
            {
                Text = "0%",
                Location = new Point(246, 24),
                Size = new Size(70, 20),
                TextAlign = ContentAlignment.MiddleRight,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold, GraphicsUnit.Point)
            };

            _tbBoost = new Utils.StepTrackBar
            {
                Minimum = 0,
                Maximum = 100,
                Value = 0,
                TickFrequency = 10,
                AutoSize = false,
                Location = new Point(10, 50),
                Size = new Size(308, trackH)
            };
            _tbBoost.ValueChanged += (s, e) =>
            {
                _lblBoostVal.Text = $"{_tbBoost.Value}%";
                if (_isTesting) ApplyPreview();
            };

            gbBoost.Controls.Add(_chkBoost);
            gbBoost.Controls.Add(_lblBoostVal);
            gbBoost.Controls.Add(_tbBoost);

            var lblBoostTip = new Label
            {
                Text = "Lifts dark shadows without washing out highlights.",
                Location = new Point(12, 100),
                Size = new Size(304, 20),
                ForeColor = Color.FromArgb(100, 100, 100),
                Font = new Font("Segoe UI", 8F, FontStyle.Regular, GraphicsUnit.Point)
            };
            gbBoost.Controls.Add(lblBoostTip);

            // Group 4: Color filter
            _gbVib = gbVib;
            _gbGamma = gbGamma;
            _gbBoost = gbBoost;
            _gbColor = new GroupBox
            {
                Text = "Color",
                Location = isCs2 ? new Point(rightColX, topY) : new Point(leftColX, topY + vibH + 8),
                Size = new Size(colWidth, colorH),
                Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point)
            };
            var lblPreset = new Label { Text = "Preset:", Location = new Point(12, 25), Size = new Size(84, 20) };
            _cbPreset = new Utils.GreenComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(102, 22),
                Size = new Size(160, 24),
                MaxDropDownItems = 20,
                // The user's own presets are green in the list
                ItemColor = name => _ownPresets.ContainsKey(name) ? Utils.Theme.Green : null
            };
            _lnkPreset = new LinkLabel
            {
                Location = new Point(270, 25),
                AutoSize = true,
                LinkBehavior = LinkBehavior.AlwaysUnderline,
                LinkColor = Utils.Theme.Green,
                ActiveLinkColor = Utils.Theme.GreenDark
            };
            _lnkPreset.LinkClicked += (s, e) =>
            {
                if (OwnPresetShown) AskDeletePreset();
                else AskPresetName();
            };
            new ToolTip().SetToolTip(_lnkPreset, "Save the color sliders and Vibrance as your own preset, for every game and map, or delete it.\nTakes effect right away; Cancel and Revert do not undo it.");
            FillPresets();
            SettlePreset();
            IgnoreWheel(_cbPreset);
            _cbPreset.SelectionChangeCommitted += (s, e) => ApplyPreset(_cbPreset.SelectedIndex);
            // Posted, so a pick made in the list is handled first
            _cbPreset.DropDownClosed += (s, e) => this.BeginInvoke((MethodInvoker)SettlePreset);
            _gbColor.Controls.Add(lblPreset);
            _gbColor.Controls.Add(_cbPreset);
            _gbColor.Controls.Add(_lnkPreset);

            var tip = new ToolTip();
            (_tbTemperature, _lblTemperatureVal) = AddColorRow("Temperature", 60, trackH, tip, "Left: cooler (less red). Right: warmer (less blue).");
            (_tbTint, _lblTintVal) = AddColorRow("Tint", 92, trackH, tip, "Left: greener. Right: more magenta.");
            (_tbKey, _lblKeyVal) = AddColorRow("High/Low key", 124, trackH, tip, "Left: low key, darker midtones and mood. Right: high key, bright and airy.\nUnlike Gamma it leaves the darkest and brightest parts alone.");
            (_tbPictureContrast, _lblPictureContrastVal) = AddColorRow("Contrast", 156, trackH, tip, "Midtone contrast; black and white stay where they are.\nThe darkest parts stay too, unless Gamma or Black Boost has lifted them.");
            (_tbHighlights, _lblHighlightsVal) = AddColorRow("Highlights", 188, trackH, tip, "Left: softer sky and lamps. Right: brighter. Pure white has no detail to bring back, it only turns grey.");
            (_tbShadows, _lblShadowsVal) = AddColorRow("Shadows", 220, trackH, tip, "Left: deeper shadows. Right: brighter shadows.\nBlack Boost lifts the same dark areas, so the two can work against each other.");
            (_tbSplitTone, _lblSplitToneVal) = AddColorRow("Split tone", 252, trackH, tip, "Right: teal shadows, orange highlights (movie look). Left: the other way round.");
            (_tbFade, _lblFadeVal) = AddColorRow("Fade", 284, trackH, tip, "Faded film: black turns dark grey, highlights get softer. Dark areas lose contrast.", min: 0);
            _content.Controls.Add(_gbColor);

            if (isCs2) BuildMapRow(leftColX, contentW);

            // Group 5: CS2 Anti-Flashbang (Only for CS2)
            if (isCs2)
            {
                _gbAntiFlash = new GroupBox
                {
                    Text = "CS2 Anti-Flashbang",
                    Location = new Point(rightColX, topY + colorH + 8),
                    Size = new Size(colWidth, 154),
                    Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point)
                };

                _chkAntiFlash = new Utils.GreenCheckBox
                {
                    Text = "Enable Black Flash",
                    Location = new Point(12, 24),
                    AutoSize = true
                };
                _chkAntiFlash.CheckedChanged += (s, e) => UpdateAntiFlashControlsEnabled();

                var lblDimPrompt = new Label
                {
                    Text = "Dim:",
                    Location = new Point(12, 56),
                    Size = new Size(34, 20),
                    Font = new Font("Segoe UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point)
                };

                _lblMaxDimVal = new Label
                {
                    Text = "100%",
                    Location = new Point(46, 56),
                    Size = new Size(42, 20),
                    Font = new Font("Segoe UI", 8.5F, FontStyle.Bold, GraphicsUnit.Point)
                };

                _tbMaxDim = new Utils.StepTrackBar
                {
                    Minimum = 20,
                    Maximum = 100,
                    Value = 100,
                    TickFrequency = 10,
                    AutoSize = false,
                    Location = new Point(88, 50),
                    Size = new Size(142, trackH)
                };
                _tbMaxDim.ValueChanged += (s, e) =>
                {
                    if (_lblMaxDimVal != null) _lblMaxDimVal.Text = $"{_tbMaxDim.Value}%";
                };

                _btnSetup = new Utils.GreenButton
                {
                    Text = "Setup",
                    Location = new Point(236, 52),
                    Size = new Size(80, 28),
                    BackColor = Color.White,
                    Font = new Font("Segoe UI", 8.5F, FontStyle.Bold, GraphicsUnit.Point)
                };
                _btnSetup.Click += (s, e) => OnSetupClick();

                _lblSetupStatus = new Label
                {
                    Location = new Point(12, 92),
                    Size = new Size(304, 20),
                    Font = new Font("Segoe UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point)
                };

                _lblGsiConnection = new Label
                {
                    Location = new Point(12, 116),
                    Size = new Size(304, 20),
                    Font = new Font("Segoe UI", 8.5F, FontStyle.Bold, GraphicsUnit.Point)
                };

                _gbAntiFlash.Controls.Add(_chkAntiFlash);
                _gbAntiFlash.Controls.Add(lblDimPrompt);
                _gbAntiFlash.Controls.Add(_lblMaxDimVal);
                _gbAntiFlash.Controls.Add(_tbMaxDim);
                _gbAntiFlash.Controls.Add(_btnSetup);
                _gbAntiFlash.Controls.Add(_lblSetupStatus);
                _gbAntiFlash.Controls.Add(_lblGsiConnection);
                _content.Controls.Add(_gbAntiFlash);

                UpdateCs2StatusUi();

                _statusTimer = new System.Windows.Forms.Timer { Interval = 600 };
                _statusTimer.Tick += (s, e) => UpdateCs2StatusUi();
                _statusTimer.Start();
            }

            // ==========================================
            // BOTTOM BAR: Separator & Balanced Action Buttons
            // ==========================================
            var pnlSeparator = new Panel
            {
                Location = new Point(leftColX, 0),
                Size = new Size(contentW, 1),
                BackColor = Color.FromArgb(220, 224, 230)
            };

            // Left anchor: Test Preview button
            _btnTest = new Utils.GreenButton
            {
                Text = "Test Preview",
                Location = new Point(leftColX, btnY - separatorY),
                Size = new Size(110, 30),
                BackColor = Color.White,
                Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point)
            };
            _btnTest.Click += (s, e) => OnToggleTest();

            // Right anchor: Save (Accept) and Cancel buttons
            _btnSave = new Utils.GreenButton
            {
                Text = "Save",
                Location = new Point(leftColX + contentW - 96 - 8 - 96, btnY - separatorY),
                Size = new Size(96, 30),
                BackColor = Color.White,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold, GraphicsUnit.Point)
            };
            _btnSave.Click += (s, e) => OnSave();

            _btnApply = new Utils.GreenButton
            {
                Text = "Apply",
                Location = new Point(leftColX + contentW - 96 - 8 - 96 - 8 - 96, btnY - separatorY),
                Size = new Size(96, 30),
                BackColor = Color.White,
                Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point)
            };
            _btnApply.Click += (s, e) => OnApply();
            new ToolTip().SetToolTip(_btnApply, "Save the settings and keep this window open. Cancel does not undo them.");

            _lnkRevert = new LinkLabel
            {
                Text = "Revert",
                Location = new Point(_btnApply.Left - 8 - 60, btnY - separatorY + 5),
                Size = new Size(60, 20),
                TextAlign = ContentAlignment.MiddleRight,
                LinkBehavior = LinkBehavior.AlwaysUnderline,
                LinkColor = Utils.Theme.Green,
                ActiveLinkColor = Utils.Theme.GreenDark
            };
            _lnkRevert.LinkClicked += (s, e) => OnRevert();
            new ToolTip().SetToolTip(_lnkRevert, "Undo every change since the last Apply or Save, on all maps.");

            _btnCancel = new Utils.GreenButton
            {
                Text = "Cancel",
                Location = new Point(leftColX + contentW - 96, btnY - separatorY),
                Size = new Size(96, 30),
                BackColor = Color.White,
                Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point)
            };
            _btnCancel.Click += (s, e) => { this.DialogResult = DialogResult.Cancel; this.Close(); };

            _content.Controls.Add(gbVib);
            _content.Controls.Add(gbGamma);
            _content.Controls.Add(gbBoost);
            bottomBar.Controls.Add(pnlSeparator);
            bottomBar.Controls.Add(_btnTest);
            bottomBar.Controls.Add(_lnkRevert);
            bottomBar.Controls.Add(_btnApply);
            bottomBar.Controls.Add(_btnSave);
            bottomBar.Controls.Add(_btnCancel);
            this.Controls.Add(_content);
            this.Controls.Add(bottomBar);

            this.AcceptButton = _btnSave;
            this.CancelButton = _btnCancel;
            this.ActiveControl = _btnSave;

            // Tab follows the layout (the groups are not added in that order)
            int tab = 0;
            foreach (Control? c in new Control?[]
                { _cbMap?.Parent, gbVib, gbGamma, gbBoost, _gbColor, _gbAntiFlash, _btnTest, _lnkRevert, _btnApply, _btnSave, _btnCancel })
            {
                if (c != null) c.TabIndex = tab++;
            }

            Utils.LayoutScaling.Finish(this);
        }

        // Minimizing the main window hides the windows it owns, and a hidden modal dialog counts as closed: the edits
        // would be gone. Stay open instead (the main window can be minimized because it is kept enabled).
        protected override void WndProc(ref Message m)
        {
            const int WM_SHOWWINDOW = 0x0018, SW_PARENTCLOSING = 1;
            if (m.Msg == WM_SHOWWINDOW && m.WParam == IntPtr.Zero && m.LParam == (IntPtr)SW_PARENTCLOSING) return;
            base.WndProc(ref m);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            _fullSize = this.Size;
            FitToScreen(this.Owner ?? (Control)this);
        }

        /// <summary>The resolution changed while the dialog is open.</summary>
        public void RefitToScreen() => FitToScreen(this);

        private void FitToScreen(Control onScreenOf) =>
            Utils.LayoutScaling.FitToScreen(this, _content, _fullSize, Screen.FromControl(onScreenOf).WorkingArea);

        // Scrolling over a focused combo box would switch it, and with it overwrite the sliders
        private static void IgnoreWheel(ComboBox box) =>
            box.MouseWheel += (s, e) => { if (!box.DroppedDown && e is HandledMouseEventArgs h) h.Handled = true; };

        private (TrackBar, Label) AddColorRow(string name, int y, int trackH, ToolTip tip, string help, int min = -100)
        {
            var lblName = new Label { Text = name + ":", Location = new Point(12, y + 4), Size = new Size(84, 20) };
            var track = new Utils.StepTrackBar
            {
                Minimum = min,
                Maximum = 100,
                Value = 0,
                TickFrequency = 50,
                AutoSize = false,
                Location = new Point(94, y),
                Size = new Size(180, trackH)
            };
            var lblVal = new Label
            {
                Text = "0",
                Location = new Point(274, y + 4),
                Size = new Size(42, 20),
                TextAlign = ContentAlignment.MiddleRight,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold, GraphicsUnit.Point)
            };
            track.ValueChanged += (s, e) =>
            {
                lblVal.Text = track.Value > 0 && min < 0 ? $"+{track.Value}" : track.Value.ToString();
                if (!_loadingLook) SyncPreset();
                if (_isTesting) ApplyPreview();
            };
            help += "\nNot available while Windows blocks the gamma ramp (e.g. HDR).";
            tip.SetToolTip(track, help);
            tip.SetToolTip(lblName, help);
            _gbColor.Controls.Add(lblName);
            _gbColor.Controls.Add(track);
            _gbColor.Controls.Add(lblVal);
            return (track, lblVal);
        }

        // Starting points for the color sliders. Vibrance stays as set unless the preset has a level of its own (the film
        // looks modeled on the Ricoh GR image controls need one); Gamma and Black Boost always stay.
        private sealed record LookPreset(string Name, ColorTone Tone, int? Vibrance = null);
        private static readonly LookPreset[] Presets =
        {
            new("Neutral", new ColorTone(0, 0, 0)),
            new("Cool", new ColorTone(-50, 0, 0)),
            new("Warm", new ColorTone(50, 0, 0)),
            new("Vivid", new ColorTone(0, 0, 60), Vibrance: 65),
            new("Teal & Orange", new ColorTone(0, 0, 30, 60, 10, Highlights: -20, Shadows: -25)),
            new("Old Film", new ColorTone(30, 0, 20, 20, 60, Highlights: -30)),
            new("Cold Night", new ColorTone(-45, 0, 20, 30, 10, Highlights: -50, Shadows: -60)),
            new("Positive Film", new ColorTone(5, 5, 55, 0, 0, Highlights: 10, Shadows: -40), Vibrance: 68),
            new("Negative Film", new ColorTone(20, 5, -20, 15, 20, Highlights: -20, Key: 25), Vibrance: 42),
            new("Bleach Bypass", new ColorTone(-10, 0, 90, 0, 0, Highlights: 25, Shadows: -50), Vibrance: 22),
            new("Retro", new ColorTone(60, -20, -10, 10, 45, Highlights: -20, Key: 10), Vibrance: 38)
        };
        // Last item of the list, after the presets
        private const string CustomPresetItem = "Custom";

        // The user's own presets (the ones in the config, shared by every game) and what writes them to disk
        private readonly Dictionary<string, ColorLook> _ownPresets;
        private readonly Func<bool> _savePresets;
        // What the list shows above Custom: the built-in presets, then the own ones
        private List<LookPreset> _presets = new();
        // Suggested when saving, so an own preset can be changed under its name
        private string _lastOwnPreset = "";

        private void FillPresets()
        {
            _presets = Presets.Concat(_ownPresets.OrderBy(p => p.Key, StringComparer.CurrentCultureIgnoreCase)
                .Select(p => new LookPreset(p.Key, p.Value.Tone, Math.Clamp(p.Value.Vibrance, 0, 100)))).ToList();
            _cbPreset.Items.Clear();
            foreach (var p in _presets) _cbPreset.Items.Add(p.Name);
            _cbPreset.Items.Add(CustomPresetItem);
        }

        private void AskPresetName()
        {
            string name = _lastOwnPreset;
            while (true)
            {
                using var dlg = new PresetNameForm(name);
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                name = dlg.PresetName;
                if (IsBuiltInPreset(name))
                {
                    MessageBox.Show(this, $"\"{name}\" is a built-in preset. Please choose another name.", "Save Preset", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    continue;
                }
                if (!_ownPresets.ContainsKey(name) ||
                    MessageBox.Show(this, $"Replace your preset \"{name}\"?", "Save Preset", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                {
                    break;
                }
            }
            StorePreset(name);
        }

        private static bool IsBuiltInPreset(string name) =>
            Presets.Select(p => p.Name).Append(CustomPresetItem).Contains(name, StringComparer.OrdinalIgnoreCase);

        private void StorePreset(string name)
        {
            var sliders = new ColorLook();
            ReadSliders(sliders);
            // Gamma and Black Boost are not part of a preset
            var tone = sliders.Tone;
            _ownPresets.Remove(name); // so a new upper / lower case spelling is kept
            _ownPresets[name] = new ColorLook
            {
                Vibrance = sliders.Vibrance,
                Temperature = tone.Temperature,
                Tint = tone.Tint,
                PictureContrast = tone.Contrast,
                SplitTone = tone.Split,
                Fade = tone.Fade,
                Highlights = tone.Highlights,
                Shadows = tone.Shadows,
                Key = tone.Key
            };
            _savePresets();
            FillPresets();
            _shownPreset = _presets.FindIndex(Presets.Length, p => p.Name == name);
            SettlePreset();
        }

        private void AskDeletePreset()
        {
            string name = _presets[_shownPreset].Name;
            if (MessageBox.Show(this, $"Delete your preset \"{name}\"? Games and maps that use it keep their colors.", "Delete Preset", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                DeletePreset(name);
            }
        }

        private void DeletePreset(string name)
        {
            _ownPresets.Remove(name);
            _lastOwnPreset = "";
            _savePresets();
            FillPresets();
            SyncPreset();
        }

        // Item the preset box stands for: the last one picked, or what SyncPreset found
        private int _shownPreset = 0;
        // Vibrance when the preset was picked or the look was opened
        private int _pickedVibrance = 50;
        // Last own setting of the look being edited, so picking Custom after trying a preset brings it back
        private (ColorTone Tone, int Vibrance)? _custom;
        // Vibrance to go back to after a preset that brings its own, per map ("" = Default)
        private Dictionary<string, int> _ownVibrance = new(StringComparer.OrdinalIgnoreCase);
        // The same at the last save, for Revert
        private Dictionary<string, int> _savedOwnVibrance = new();

        // Unknown (50) when the look was already saved with such a preset
        private int OwnVibrance =>
            _ownVibrance.TryGetValue(_editMap ?? "", out int own) || _ownVibrance.TryGetValue("", out own) ? own : 50;

        private ColorTone SliderTone =>
            new(_tbTemperature.Value, _tbTint.Value, _tbPictureContrast.Value, _tbSplitTone.Value, _tbFade.Value,
                _tbHighlights.Value, _tbShadows.Value, _tbKey.Value);

        private void SetToneSliders(ColorTone tone)
        {
            _tbTemperature.Value = tone.Temperature;
            _tbTint.Value = tone.Tint;
            _tbPictureContrast.Value = tone.Contrast;
            _tbSplitTone.Value = tone.Split;
            _tbFade.Value = tone.Fade;
            _tbHighlights.Value = tone.Highlights;
            _tbShadows.Value = tone.Shadows;
            _tbKey.Value = tone.Key;
        }

        private bool OwnPresetShown => _shownPreset >= Presets.Length && _shownPreset < _presets.Count;

        // The list was browsed with the keyboard but closed without a pick: back to the preset in effect
        private void SettlePreset()
        {
            if (this.IsDisposed) return;
            _cbPreset.SelectedIndex = _shownPreset;
            // Something to save: own colors, or vibrance moved since a preset without a level of its own was picked
            bool own = _shownPreset == _presets.Count || (_presets[_shownPreset].Vibrance == null && _tbVibrance.Value != _pickedVibrance);
            _lnkPreset.Text = OwnPresetShown ? "Delete" : "Save";
            _lnkPreset.Visible = OwnPresetShown || own;
            if (OwnPresetShown) _lastOwnPreset = _presets[_shownPreset].Name;
        }

        // Shows the preset the color sliders stand on (all at 0 = Neutral), else Custom
        private void SyncPreset()
        {
            var tone = SliderTone;
            // An exact match first: an own preset may have the colors of a built-in one that leaves vibrance alone
            int index = _presets.FindIndex(p => p.Tone == tone && p.Vibrance == _tbVibrance.Value);
            if (index < 0) index = _presets.FindIndex(p => p.Tone == tone && p.Vibrance == null);
            if (index < 0)
            {
                index = _presets.Count;
                _custom = (tone, _tbVibrance.Value);
            }
            _shownPreset = index;
            SettlePreset();
        }

        private void ApplyPreset(int index)
        {
            if (index < 0 || index > _presets.Count) return;
            _shownPreset = index;
            if (index < Presets.Length) _lastOwnPreset = "";
            // Custom without an own setting yet: start from where the sliders are
            var preset = index < _presets.Count ? _presets[index] : null;
            var custom = _custom ?? (SliderTone, _tbVibrance.Value);
            _loadingLook = true;
            try
            {
                _tbVibrance.Value = preset == null ? custom.Vibrance : preset.Vibrance ?? OwnVibrance;
                SetToneSliders(preset?.Tone ?? custom.Tone);
            }
            finally
            {
                _loadingLook = false;
            }
            _pickedVibrance = _tbVibrance.Value;
            SettlePreset();
            ApplyPreview();
            UpdateRevertLink();
        }

        // ---- Per-map looks ----

        private void BuildMapRow(int x, int width)
        {
            var gbMap = new GroupBox
            {
                Text = "Map",
                Location = new Point(x, 12),
                Size = new Size(width, 58),
                Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point)
            };
            // Editable: a map that is not listed can be typed in
            _cbMap = new Utils.GreenComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDown,
                Location = new Point(12, 23),
                Size = new Size(220, 24),
                MaxDropDownItems = 16,
                // Maps with their own colors are green in the list
                ItemColor = name => _profile.Maps.ContainsKey(name) ? Utils.Theme.Green : null
            };
            _cbMap.Items.Add(DefaultMapItem);
            var names = new SortedSet<string>(KnownMaps, StringComparer.OrdinalIgnoreCase);
            names.UnionWith(_profile.Maps.Keys);
            if (_gsiListener?.CurrentMap is string playing) names.Add(playing);
            foreach (var n in names) _cbMap.Items.Add(n);
            _cbMap.SelectedIndex = 0;
            IgnoreWheel(_cbMap);
            _cbMap.SelectedIndexChanged += (s, e) => CommitMapChoice();
            _cbMap.Leave += (s, e) => CommitMapChoice();
            // Closing the list can complete half-typed text without a selection event
            _cbMap.DropDownClosed += (s, e) => this.BeginInvoke((MethodInvoker)delegate { if (!this.IsDisposed) CommitMapChoice(); });
            new ToolTip().SetToolTip(_cbMap, "Pick a map, or type its name (e.g. a workshop map) and press Enter.");

            _chkOwnLook = new Utils.GreenCheckBox
            {
                Text = "Own colors for this map",
                Location = new Point(246, 25),
                AutoSize = true
            };
            _chkOwnLook.CheckedChanged += (s, e) =>
            {
                if (_loadingLook || _editMap == null) return;
                // Checked: starts as a copy of the default look. Unchecked: the map goes back to the default, but its
                // look is kept while the dialog is open in case the box is ticked again.
                if (_chkOwnLook.Checked)
                {
                    bool isKept = _removedLooks.Remove(_editMap, out var kept);
                    _profile.Maps[_editMap] = isKept ? kept! : _profile.CloneLook();
                    // The copy also takes over which vibrance to go back to after a preset
                    if (!isKept && _ownVibrance.TryGetValue("", out int own)) _ownVibrance[_editMap] = own;
                }
                else
                {
                    StoreLook();
                    if (_profile.Maps.Remove(_editMap, out var look)) _removedLooks[_editMap] = look;
                }
                ShowLook();
            };

            _lnkDeleteMap = new LinkLabel
            {
                Text = "Delete",
                Location = new Point(418, 26),
                AutoSize = true,
                LinkBehavior = LinkBehavior.AlwaysUnderline,
                LinkColor = Utils.Theme.Green,
                ActiveLinkColor = Utils.Theme.GreenDark,
                Visible = false
            };
            _lnkDeleteMap.LinkClicked += (s, e) => DeleteMapLook();
            new ToolTip().SetToolTip(_lnkDeleteMap, "Delete this map's own colors (takes effect on Apply or Save).");

            _lblNowPlaying = new LinkLabel
            {
                Location = new Point(486, 25),
                Size = new Size(width - 486 - 12, 20),
                AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleRight,
                LinkBehavior = LinkBehavior.HoverUnderline,
                LinkColor = Utils.Theme.Green,
                ActiveLinkColor = Utils.Theme.GreenDark,
                Visible = false
            };
            _lblNowPlaying.LinkClicked += (s, e) => TogglePlayingMap();
            new ToolTip().SetToolTip(_lblNowPlaying, "Click to edit this map; click again to go back to Default.");

            // In place of the checkbox and Delete, which are hidden while the row is locked
            _lblMapLocked = new Label
            {
                Text = "Click Setup to enable per-map colors",
                Location = new Point(246, 25),
                Size = new Size(width - 246 - 12, 20),
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Color.FromArgb(180, 83, 9),
                Visible = false
            };

            gbMap.Controls.Add(_lblMapLocked);
            gbMap.Controls.Add(_cbMap);
            gbMap.Controls.Add(_chkOwnLook);
            gbMap.Controls.Add(_lnkDeleteMap);
            gbMap.Controls.Add(_lblNowPlaying);
            _content.Controls.Add(gbMap);
        }

        // Unlike unticking the box, this forgets the look right away, and a map that is only listed because of it
        // leaves the list. Like every edit here it is undone by Cancel.
        private void DeleteMapLook()
        {
            string? map = _editMap;
            if (_cbMap == null || map == null) return;
            _profile.Maps.Remove(map);
            _removedLooks.Remove(map);
            _ownVibrance.Remove(map);

            if (Array.IndexOf(KnownMaps, map) < 0 && map != _gsiListener?.CurrentMap)
            {
                _editMap = null;
                _loadingLook = true;
                try
                {
                    _cbMap.SelectedIndex = 0;
                    // The index can already be 0 under a typed name, and setting it again would leave that text
                    _cbMap.Text = DefaultMapItem;
                    _cbMap.Items.Remove(map);
                }
                finally { _loadingLook = false; }
            }
            _cbMap.Focus();
            ShowLook();
        }

        // Without the GSI file CS2 never tells which map is played, so per-map colors could be set up but would never
        // show. Saved ones are kept, only out of reach until Setup.
        private void SetMapRowLocked(bool locked)
        {
            if (_cbMap == null || _lblMapLocked == null || _cbMap.Enabled == !locked) return;
            if (locked)
            {
                _cbMap.DroppedDown = false;
                _cbMap.Text = DefaultMapItem;
                CommitMapChoice();
            }
            _cbMap.Enabled = !locked;
            _lblMapLocked.Visible = locked;
        }

        private void ShowPlayingMap(string? map)
        {
            if (_lblNowPlaying == null || _cbMap == null || map == _playingMap) return;
            _playingMap = map;
            _lblNowPlaying.Text = map == null ? "" : $"Now playing: {map}";
            _lblNowPlaying.Visible = map != null;
            if (map != null && !_cbMap.Items.Contains(map)) _cbMap.Items.Add(map);
        }

        // The map being played <-> Default
        private void TogglePlayingMap()
        {
            if (_cbMap == null || _playingMap == null) return;
            CommitMapChoice();
            _cbMap.Text = _editMap == _playingMap ? DefaultMapItem : _playingMap;
            CommitMapChoice();
        }

        // Switches the sliders to the map in the box (picked or typed)
        private void CommitMapChoice()
        {
            if (_cbMap == null || _loadingLook) return;
            string text = _cbMap.Text.Trim();
            string? map = text.Equals(DefaultMapItem, StringComparison.OrdinalIgnoreCase) ? null : Cs2GsiListener.NormalizeMapName(text);
            if (map != _editMap)
            {
                StoreLook();
                _editMap = map;
                ShowLook();
            }

            string shown = map ?? DefaultMapItem;
            if (map != null && !_cbMap.Items.Contains(map)) _cbMap.Items.Add(map);
            // The index too: typing leaves it on the previous item, and picking that one again would raise no event
            int index = _cbMap.FindStringExact(shown);
            if (_cbMap.Text != shown || _cbMap.SelectedIndex != index)
            {
                _loadingLook = true;
                try { _cbMap.SelectedIndex = index; _cbMap.Text = shown; }
                finally { _loadingLook = false; }
            }
        }

        // Enter in the map box takes the typed name instead of pressing Save
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Enter && _cbMap != null && _cbMap.Focused)
            {
                string typed = _cbMap.Text;
                if (!_cbMap.DroppedDown)
                {
                    CommitMapChoice();
                    return true;
                }
                // List open: a listed name is left to the box. A new one is put back after closing the list, which
                // would complete it to the first map that starts the same ("de_mir" -> "de_mirage").
                if (_cbMap.FindStringExact(typed) < 0)
                {
                    _loadingLook = true;
                    try
                    {
                        _cbMap.DroppedDown = false;
                        _cbMap.Text = typed;
                    }
                    finally { _loadingLook = false; }
                    CommitMapChoice();
                    return true;
                }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // The look the sliders edit; null while the selected map only follows the default
        private ColorLook? EditedLook =>
            _editMap == null ? _profile : _profile.Maps.TryGetValue(_editMap, out var look) ? look : null;

        private void StoreLook()
        {
            var look = EditedLook;
            if (look != null) ReadSliders(look);
        }

        private void ReadSliders(ColorLook look)
        {
            // No UI toggle exists for this, so the in-game Vibrance slider must always take effect
            look.VibranceEnabled = true;
            look.Vibrance = _tbVibrance.Value;
            look.GammaEnabled = _chkGamma.Checked;
            look.Gamma = Math.Round(_tbGamma.Value / 100.0, 2);
            look.BoostEnabled = _chkBoost.Checked;
            look.Boost = _tbBoost.Value;
            look.Temperature = _tbTemperature.Value;
            look.Tint = _tbTint.Value;
            look.PictureContrast = _tbPictureContrast.Value;
            look.SplitTone = _tbSplitTone.Value;
            look.Fade = _tbFade.Value;
            look.Highlights = _tbHighlights.Value;
            look.Shadows = _tbShadows.Value;
            look.Key = _tbKey.Value;
        }

        private void ShowLook()
        {
            ColorLook look = EditedLook ?? _profile;
            _loadingLook = true;
            try
            {
                _tbVibrance.Value = Math.Clamp(look.Vibrance, 0, 100);
                _lblVibranceVal.Text = $"{_tbVibrance.Value}%";

                _chkGamma.Checked = look.GammaEnabled;
                _tbGamma.Value = Math.Clamp((int)Math.Round(look.Gamma * 100.0), 140, 240);
                _lblGammaVal.Text = $"{(_tbGamma.Value / 100.0):0.00}";
                UpdateGammaControlsEnabled();

                _chkBoost.Checked = look.BoostEnabled;
                _tbBoost.Value = Math.Clamp(look.Boost, 0, 100);
                _lblBoostVal.Text = $"{_tbBoost.Value}%";
                UpdateBoostControlsEnabled();

                var tone = look.Tone;
                SetToneSliders(tone);
                _custom = null;
                _lastOwnPreset = "";
                _pickedVibrance = _tbVibrance.Value;
                SyncPreset();
                bool presetVibrance = _shownPreset < Presets.Length && Presets[_shownPreset].Vibrance != null;
                // Not over a level remembered from before a preset was picked, and not for a map that only follows Default
                if (!presetVibrance && EditedLook != null) _ownVibrance.TryAdd(_editMap ?? "", _tbVibrance.Value);

                if (_chkOwnLook != null)
                {
                    _chkOwnLook.Visible = _editMap != null;
                    _chkOwnLook.Checked = _editMap != null && EditedLook != null;
                }
                bool editable = EditedLook != null;
                if (_lnkDeleteMap != null) _lnkDeleteMap.Visible = _editMap != null && editable;
                _gbVib.Enabled = _gbGamma.Enabled = _gbBoost.Enabled = _gbColor.Enabled = editable;
            }
            finally
            {
                _loadingLook = false;
            }
            ApplyPreview();
            UpdateRevertLink();
        }

        private void UpdateGammaControlsEnabled()
        {
            bool enabled = _chkGamma.Checked;
            _tbGamma.Enabled = enabled;
            _lblGammaVal.ForeColor = enabled ? Color.Black : SystemColors.GrayText;
        }

        private void UpdateBoostControlsEnabled()
        {
            bool enabled = _chkBoost.Checked;
            _tbBoost.Enabled = enabled;
            _lblBoostVal.ForeColor = enabled ? Color.Black : SystemColors.GrayText;
        }

        private void UpdateAntiFlashControlsEnabled()
        {
            bool enabled = _chkAntiFlash?.Checked ?? false;
            if (_tbMaxDim != null) _tbMaxDim.Enabled = enabled;
            if (_lblMaxDimVal != null) _lblMaxDimVal.ForeColor = enabled ? Color.Black : SystemColors.GrayText;
        }

        private void LoadProfileData()
        {
            ShowLook();

            if (_chkAntiFlash != null) _chkAntiFlash.Checked = _profile.Cs2AntiFlashEnabled;
            if (_tbMaxDim != null)
            {
                int dim = Math.Clamp(_profile.Cs2AntiFlashMaxDim, 20, 100);
                _tbMaxDim.Value = dim;
                if (_lblMaxDimVal != null) _lblMaxDimVal.Text = $"{dim}%";
            }
            UpdateAntiFlashControlsEnabled();
        }

        private string? _cachedCs2CfgDir = null;
        private bool _hasCheckedCs2CfgDir = false;
        // Whether the installed GSI config is the current one (read once, cleared by Setup); null = not read yet
        private bool? _cachedCfgCurrent = null;

        // cs2.exe located via the Setup folder picker; only written to ResultProfile on Save
        private string? _setupCs2ExePath = null;

        private string CurrentProfilePath => _setupCs2ExePath ?? _profile.Path;

        private void UpdateCs2StatusUi()
        {
            if (this.IsDisposed) return;

            // Connection status (pure in-memory check, 0ms)
            bool isConn = _gsiListener?.IsCs2Connected ?? false;
            ShowPlayingMap(isConn ? _gsiListener?.CurrentMap : null);
            if (_lblGsiConnection != null)
            {
                if (isConn)
                {
                    _lblGsiConnection.Text = "CS2: Connected";
                    _lblGsiConnection.ForeColor = Color.FromArgb(22, 163, 74);
                }
                else
                {
                    _lblGsiConnection.Text = "CS2: Disconnected";
                    _lblGsiConnection.ForeColor = Color.FromArgb(120, 120, 120);
                }
            }

            // Setup / Registry status (cached directory path, zero disk I/O on tick)
            if (_lblSetupStatus != null)
            {
                if (!_hasCheckedCs2CfgDir)
                {
                    _cachedCs2CfgDir = Utils.Cs2Helper.FindCs2CfgDirectory(CurrentProfilePath);
                    _hasCheckedCs2CfgDir = true;
                }

                bool cfgOk = !string.IsNullOrEmpty(_cachedCs2CfgDir) && Utils.Cs2Helper.IsGsiConfigInstalled(_cachedCs2CfgDir);
                bool regOk = Utils.Cs2Helper.IsGdiIcmGammaRangeUnlocked();
                // Connected counts too: the file may be in a CS2 folder that was not found
                SetMapRowLocked(!cfgOk && !isConn);
                if (cfgOk && _cachedCfgCurrent == null)
                {
                    _cachedCfgCurrent = Utils.Cs2Helper.IsGsiConfigCurrent(_cachedCs2CfgDir!, _gsiListener?.Port ?? 23456);
                }

                if (cfgOk && _gsiListener?.IsPortUnavailable == true)
                {
                    _lblSetupStatus.Text = $"⚠ Port {_gsiListener.Port} is in use by another app, retrying";
                    _lblSetupStatus.ForeColor = Color.FromArgb(220, 38, 38);
                }
                else if (cfgOk && _cachedCfgCurrent == false)
                {
                    // Written by an older version (larger packets) or for another port
                    _lblSetupStatus.Text = "⚠ GSI config outdated (Click Setup to update)";
                    _lblSetupStatus.ForeColor = Color.FromArgb(180, 83, 9);
                }
                else if (cfgOk && regOk)
                {
                    _lblSetupStatus.Text = Utils.Cs2Helper.GammaRangeNeedsRestart
                        ? "✓ Ready (restart PC for 0% black)"
                        : "✓ Ready (0% Black Unlocked)";
                    _lblSetupStatus.ForeColor = Color.FromArgb(22, 163, 74);
                }
                else if (cfgOk && !regOk)
                {
                    _lblSetupStatus.Text = "⚠ Dims to 50% only (Click Setup for 0% black)";
                    _lblSetupStatus.ForeColor = Color.FromArgb(180, 83, 9);
                }
                else
                {
                    _lblSetupStatus.Text = "⚠ Not setup (Click Setup to install)";
                    _lblSetupStatus.ForeColor = Color.FromArgb(220, 38, 38);
                }
            }
        }

        // What Setup is about to do, asked before it changes anything. null = nothing new to agree to: both parts are
        // in place already and Setup only refreshes its own file.
        private static string? SetupExplanation(bool cfgInstalled, bool rangeUnlocked, bool folderFound)
        {
            if (cfgInstalled && rangeUnlocked) return null;

            string text = "Setup lets this app know when you are flashed and which map you are on. " +
                "Black Flash and per-map colors need it.\n\nIt will:\n\n";
            if (!cfgInstalled)
            {
                text += "• Add one small file to the CS2 cfg folder. It turns on Game State Integration, Valve's official " +
                    "feature for sharing game info with other apps. The info is sent only to this PC.\n\n";
            }
            if (!rangeUnlocked)
            {
                text += "• Change one Windows setting (GdiIcmGammaRange) so the screen can go fully black instead of 50%. " +
                    "Windows will ask for administrator permission, and a PC restart is needed. " +
                    "If you decline, everything still works, but dimming stops at 50%.\n\n";
            }
            text += "It does not modify the game's own files or read its memory.\n\n";
            if (!folderFound) text += "CS2 was not found automatically, so you will be asked for its folder next.\n\n";
            return text + "Continue?";
        }

        private void OnSetupClick()
        {
            string? cfgDir = Utils.Cs2Helper.FindCs2CfgDirectory(CurrentProfilePath);
            bool folderFound = !string.IsNullOrEmpty(cfgDir);
            string? explanation = SetupExplanation(
                folderFound && Utils.Cs2Helper.IsGsiConfigInstalled(cfgDir!),
                Utils.Cs2Helper.IsGdiIcmGammaRangeUnlocked(),
                folderFound);
            if (explanation != null &&
                MessageBox.Show(this, explanation, "CS2 Setup", MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK)
            {
                return;
            }

            if (string.IsNullOrEmpty(cfgDir))
            {
                using var fbd = new FolderBrowserDialog
                {
                    Description = "Select your CS2 game folder (e.g. Counter-Strike Global Offensive\\game)",
                    UseDescriptionForTitle = true
                };
                if (fbd.ShowDialog(this) != DialogResult.OK || string.IsNullOrEmpty(fbd.SelectedPath)) return;
                string p = fbd.SelectedPath;
                cfgDir = Utils.Cs2Helper.TryExtractCfgFromPath(p);
                _setupCs2ExePath = FindCs2ExeNear(p) ?? (cfgDir != null ? FindCs2ExeNear(cfgDir) : null) ?? _setupCs2ExePath;
            }

            if (string.IsNullOrEmpty(cfgDir))
            {
                MessageBox.Show(this, "Could not find Counter-Strike 2 (cs2.exe) there. Please make sure it is installed and pick its folder.", "Setup Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            // Must match the port the running listener uses (config "cs2_gsi_port")
            int gsiPort = _gsiListener?.Port ?? 23456;
            var (cfgSuccess, cfgPath, cfgMsg) = Utils.Cs2Helper.InstallGsiConfig(cfgDir, gsiPort);
            if (!cfgSuccess)
            {
                MessageBox.Show(this, "Failed to write GSI config: " + cfgMsg, "Setup Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            bool regUnlocked = Utils.Cs2Helper.IsGdiIcmGammaRangeUnlocked();
            if (!regUnlocked)
            {
                var (regSuccess, regMsg) = Utils.Cs2Helper.UnlockRegistryGdiRange();
                regUnlocked = regSuccess;
            }

            bool isCs2Running = false;
            try
            {
                var procs = Process.GetProcessesByName("cs2");
                isCs2Running = procs.Length > 0;
                foreach (var p in procs) { try { p.Dispose(); } catch { } }
            }
            catch { }

            _cachedCs2CfgDir = cfgDir;
            _hasCheckedCs2CfgDir = true;
            _cachedCfgCurrent = null;
            UpdateCs2StatusUi();

            string regInfo = regUnlocked
                ? "✓ 0% Pure Black: Unlocked!" + (Utils.Cs2Helper.GammaRangeNeedsRestart
                    ? " (Please RESTART your computer once for exclusive fullscreen 0% black to take effect; until then, hardware dimming operates at 50% clamp)."
                    : "")
                : "⚠ Registry: Skipped or not elevated.";

            string runningNotice = isCs2Running
                ? "\n\n⚠️ NOTE: CS2 is currently running. Please RESTART CS2 so it loads the new GSI config!"
                : "\n\nCS2 will now automatically connect to GUI Anti-Flashbang when launched.";

            if (_gsiListener?.IsPortUnavailable == true)
            {
                runningNotice += $"\n\n⚠ Port {gsiPort} is in use by another app. Black Flash and per-map colors start working once it is free.";
            }

            MessageBox.Show(this,
                $"GUI Anti-Flashbang Setup Complete!\n\n" +
                $"• GSI Config installed to:\n  {cfgPath}\n\n" +
                $"• {regInfo}" +
                runningNotice,
                "GUI Anti-Flashbang",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }

        private static string? FindCs2ExeNear(string folder)
        {
            try
            {
                string[] candidates =
                {
                    Path.Combine(folder, "cs2.exe"),
                    Path.Combine(folder, "bin", "win64", "cs2.exe"),
                    Path.Combine(folder, "game", "bin", "win64", "cs2.exe"),
                    Path.Combine(folder, "..", "..", "bin", "win64", "cs2.exe") // folder = game\csgo\cfg
                };
                foreach (var c in candidates)
                {
                    if (File.Exists(c)) return Path.GetFullPath(c);
                }
            }
            catch { }
            return null;
        }

        private void OnToggleTest()
        {
            if (!_isTesting)
            {
                _isTesting = true;
                if (_gammaEngine != null)
                {
                    _gammaEngine.SaveState(out _prevGammaState);
                    _prevTargetDisplay = _gammaEngine.TargetDisplay;
                }
                _btnTest.Text = "■ Stop Test";
                _btnTest.BackColor = Color.FromArgb(254, 226, 226);
                _btnTest.ForeColor = Color.FromArgb(185, 28, 28);
                ApplyPreview();
            }
            else
            {
                RevertPreview();
                _isTesting = false;
                _btnTest.Text = "Test Preview";
                _btnTest.BackColor = Color.White;
                _btnTest.ForeColor = SystemColors.ControlText;
            }
        }

        public void ApplyPreview()
        {
            if (!_isTesting || _loadingLook) return;
            // Sliders can also be moved with the wheel while the game keeps the focus
            if (ReapplyRunningGame?.Invoke() == true) return;

            string? target = _gameMonitorOnly()
                ? DisplayTopology.GetMonitorOfWindow(this.IsHandleCreated ? this.Handle : IntPtr.Zero) ?? DisplayTopology.GetPrimaryName()
                : null;

            if (_vibrance is UnifiedVibranceEngine unified)
            {
                unified.Apply(_tbVibrance.Value, target);
            }
            else if (_vibrance != null)
            {
                _vibrance.SetLevel(_tbVibrance.Value);
            }

            if (_gammaEngine != null)
            {
                _gammaEngine.SetTargetDisplay(target);
                var tone = SliderTone;
                if (_chkGamma.Checked || _chkBoost.Checked || !tone.IsNeutral)
                {
                    double g = _chkGamma.Checked ? (_tbGamma.Value / 100.0) : 2.20;
                    double b = _chkBoost.Checked ? (_tbBoost.Value / 100.0) : 0.0;
                    _gammaEngine.SetTone(tone);
                    _gammaEngine.ApplyCurve(g, b);
                }
                else
                {
                    _gammaEngine.Restore();
                }
            }
        }

        private void RevertPreview()
        {
            _btnTest.Text = "Test Preview";
            _btnTest.BackColor = Color.White;
            _btnTest.ForeColor = SystemColors.ControlText;

            _vibrance?.Restore();

            if (_gammaEngine != null)
            {
                // Reset the LUTs the preview wrote before switching back, so its monitor is not left tinted
                _gammaEngine.Restore();
                _gammaEngine.SetTargetDisplay(_prevTargetDisplay);
                _gammaEngine.RestoreState(in _prevGammaState);
            }
        }

        private void OnSave()
        {
            if (_isTesting)
            {
                RevertPreview();
                _isTesting = false;
            }

            StoreResult();
            this.DialogResult = DialogResult.OK;
            this.Close();
        }

        private async void OnApply()
        {
            StoreResult();
            bool saved = Applied?.Invoke() ?? true;
            if (saved)
            {
                _savedProfile = ResultProfile;
                MarkSaved();
            }
            _btnApply.Text = saved ? "✓ Applied" : "✗ Not saved";
            await Task.Delay(1200);
            if (!this.IsDisposed) _btnApply.Text = "Apply";
        }

        // Stays on the map being edited, and a running Test Preview shows the saved look right away
        private void OnRevert()
        {
            CommitMapChoice();
            _profile = _savedProfile.Clone();
            _removedLooks.Clear();
            _ownVibrance = new Dictionary<string, int>(_savedOwnVibrance, StringComparer.OrdinalIgnoreCase);
            // A map deleted from the list is back
            foreach (string map in _profile.Maps.Keys)
            {
                if (_cbMap != null && _cbMap.FindStringExact(map) < 0) _cbMap.Items.Add(map);
            }
            LoadProfileData();
            MarkSaved();
        }

        private void StoreResult()
        {
            CommitMapChoice();
            ResultProfile = CurrentProfile();
        }

        // The profile as the dialog shows it now. A copy: after Apply the dialog goes on editing _profile.
        private GameProfile CurrentProfile()
        {
            StoreLook();
            var profile = _profile.Clone();
            if (string.IsNullOrEmpty(profile.Name)) profile.Name = Path.GetFileNameWithoutExtension(_exeName);
            profile.Path = CurrentProfilePath;
            if (_chkAntiFlash != null) profile.Cs2AntiFlashEnabled = _chkAntiFlash.Checked;
            profile.Cs2AntiSmokeEnabled = false;
            if (_tbMaxDim != null) profile.Cs2AntiFlashMaxDim = _tbMaxDim.Value;
            return profile;
        }

        // Everything Revert can undo, as text to compare (the game path is not: Setup keeps the one it found)
        private string SettingsText()
        {
            var profile = CurrentProfile();
            profile.Path = "";
            var maps = profile.Maps.OrderBy(m => m.Key, StringComparer.OrdinalIgnoreCase).ToList();
            profile.Maps = new Dictionary<string, ColorLook>();
            return JsonSerializer.Serialize(profile) + JsonSerializer.Serialize(maps);
        }

        // Revert only shows while something differs from the last save
        private void UpdateRevertLink()
        {
            if (_loadingLook || _savedText == null) return;
            _lnkRevert.Visible = SettingsText() != _savedText;
        }

        private void MarkSaved()
        {
            _savedText = SettingsText();
            _savedOwnVibrance = new Dictionary<string, int>(_ownVibrance);
            _lnkRevert.Visible = false;
        }

        private void WatchForChanges(Control parent)
        {
            foreach (Control c in parent.Controls)
            {
                if (c is TrackBar track) track.ValueChanged += (s, e) => UpdateRevertLink();
                else if (c is CheckBox check) check.CheckedChanged += (s, e) => UpdateRevertLink();
                WatchForChanges(c);
            }
        }
    }
}
