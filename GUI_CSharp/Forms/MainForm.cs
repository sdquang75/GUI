using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using GUI.Config;
using GUI.Engine;
using GUI.Utils;
using Microsoft.Win32;

namespace GUI.Forms
{
    public class MainForm : Form
    {
        [DllImport("user32.dll")]
        private static extern bool EnableWindow(IntPtr hWnd, bool bEnable);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool ChangeWindowMessageFilter(uint message, uint dwFlag);

        private const uint MSGFLT_ADD = 1;

        private AppConfig _config;
        private UnifiedVibranceEngine _vibrance;
        private GammaEngine _gammaEngine;
        private ActiveWindowObserver _observer;
        private Cs2GsiListener _gsiListener;
        private EventWaitHandle? _showWindowEvent;
        private RegisteredWaitHandle? _showWindowWaitHandle;

        // --- Left Panel: Vibrance & Games ---
        private CheckBox _chkAutostart;
        private CheckBox _chkGameMonitorOnly;
        private TrackBar _tbDesktopVib;
        private Label _lblDesktopVibVal;
        private Button _btnAdd;
        private Button _btnAddManual;
        private Button _btnRemove;
        private ListView _lvGames;
        private readonly List<Image> _currentTileIcons = new();
        private Label _lblObserverStatus;
        private NotifyIcon _notifyIcon;
        private System.Windows.Forms.Timer? _gammaEnforceTimer;
        private System.Windows.Forms.Timer? _saveConfigDebounceTimer;
        private readonly object _gamesLock = new();
        // Written on the UI thread only; volatile because the GSI threads read it on every packet
        private volatile string? _currentGameExe = null;
        private int _currentGamePid = 0;
        // Window the observer reported for the running game (UI thread only): tells which monitor it is on
        private IntPtr _currentGameHwnd = IntPtr.Zero;
        // Resets to the desktop the moment the current game's process exits (null: polled by _gammaEnforceTimer)
        private ProcessExitWatcher? _gameExitWatcher;
        // Profile in use, re-applied after a display topology change or a change of the monitor scope
        private GameProfile? _currentGameProfile = null;
        // Debounces WM_DISPLAYCHANGE bursts (HDMI plug/unplug, MUX switch) before re-enumerating displays
        private System.Windows.Forms.Timer? _displayChangeTimer;
        // Keeps the observer status line current; runs only while the window is visible (idle in the tray)
        private System.Windows.Forms.Timer? _statusLabelTimer;
        private bool _isExplicitExit = false;
        private bool _isCleanedUp = false;

        // --- Right Panel: Quick Resolutions ---
        private Label _lblCurrentRes;
        private Button _btnRefreshRes;
        private FlowLayoutPanel _pnlResGrid;
        private List<Button> _resButtons = new();
        private readonly Font _resBtnFontRegular = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
        private readonly Font _resBtnFontBold = new Font("Segoe UI", 9F, FontStyle.Bold, GraphicsUnit.Point);
        private Label _lblResStatus;

        private bool _startMinimized = false;

        public MainForm(bool startMinimized = false)
        {
            _startMinimized = startMinimized;
            _config = ConfigManager.Load();
            _vibrance = new UnifiedVibranceEngine();
            _gammaEngine = new GammaEngine();
            _observer = new ActiveWindowObserver();
            _gsiListener = new Cs2GsiListener(_config.Cs2GsiPort);
            _gsiListener.StateUpdated += OnCs2GsiStateUpdated;
            _gsiListener.MapChanged += OnCs2MapChanged;
            _gsiListener.Start();

            DisplayEngine.CaptureInitialResolution();
            _gammaEngine.ResetToIdentity();

            _saveConfigDebounceTimer = new System.Windows.Forms.Timer { Interval = 400 };
            _saveConfigDebounceTimer.Tick += (s, e) =>
            {
                _saveConfigDebounceTimer.Stop();
                SaveConfig();
            };

            _displayChangeTimer = new System.Windows.Forms.Timer { Interval = 500 };
            _displayChangeTimer.Tick += (s, e) =>
            {
                _displayChangeTimer.Stop();
                OnDisplayTopologyChanged();
            };

            _gammaEnforceTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            _gammaEnforceTimer.Tick += (s, e) =>
            {
                if (!_isCleanedUp && _currentGameExe != null)
                {
                    // The exit watcher reports the exit itself; polling the process is only the fallback without one
                    if (_gameExitWatcher == null && !IsCurrentGameRunning())
                    {
                        ForgetMapOfExitedGame();
                        ResetToDesktop();
                        return;
                    }

                    FollowGameWindow();
                    _gammaEngine.EnforceIfNeeded();
                }
            };

            _statusLabelTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            _statusLabelTimer.Tick += (s, e) => UpdateObserverStatus();
            this.VisibleChanged += (s, e) =>
            {
                if (_isCleanedUp) return;
                if (this.Visible)
                {
                    UpdateObserverStatus();
                    _statusLabelTimer.Start();
                }
                else
                {
                    _statusLabelTimer.Stop();
                }
            };

            this.Icon = IconHelper.GetAppIcon();

            InitializeComponent();
            LoadConfigToUi();
            InitSingleInstanceListener();

            SystemEvents.SessionEnded += OnSessionEnded;

            if (_startMinimized)
            {
                this.WindowState = FormWindowState.Minimized;
                this.ShowInTaskbar = false;
            }

            this.Load += (s, e) =>
            {
                Program.Log("MainForm.Load fired");
                InitObserver();
                RefreshCurrentResolution(rebuildButtons: true);
                NotifyConfigRecovery();
            };
            this.Shown += (s, e) =>
            {
                Program.Log("MainForm.Shown fired");
                if (_startMinimized)
                {
                    _startMinimized = false;
                    this.Hide();
                }
            };

            if (_config.Autostart)
            {
                AutostartHelper.SetAutostart(true);
            }

            _vibrance.DesktopLevel = _config.Desktop.Vibrance;
            _vibrance.SetLevel(_config.Desktop.Vibrance);
            Program.Log("MainForm constructor completed");
        }

        private void InitializeComponent()
        {
            this.Text = "GUI 1.3.0 - Vibrance & QuickRes";
            // Scales the hand-placed layout with the system DPI. Suspended until every control is added: a live form is
            // scaled the moment AutoScaleMode is set, and controls added after that would keep their 96-dpi pixels.
            this.SuspendLayout();
            this.AutoScaleDimensions = new SizeF(96F, 96F);
            this.AutoScaleMode = AutoScaleMode.Dpi;
            this.ClientSize = new Size(722, 500);
            this.FormBorderStyle = FormBorderStyle.FixedSingle;
            this.MaximizeBox = false;
            this.StartPosition = FormStartPosition.CenterScreen;
            this.BackColor = Color.FromArgb(240, 240, 240);
            this.Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);

            int pad = 10;
            int colW = 344;
            int rightX = pad + colW + 14;

            // ==========================================
            // 1. LEFT SIDE: Settings & Program Settings
            // ==========================================
            var gbSettings = new GroupBox
            {
                Text = "Settings",
                Location = new Point(pad, 8),
                Size = new Size(colW, 118)
            };

            _chkAutostart = new Utils.GreenCheckBox
            {
                Text = "Autostart GUI",
                Location = new Point(12, 20),
                AutoSize = true
            };
            _chkAutostart.CheckedChanged += (s, e) =>
            {
                if (_config.Autostart == _chkAutostart.Checked) return;
                _config.Autostart = _chkAutostart.Checked;
                SaveConfig();
                AutostartHelper.SetAutostart(_chkAutostart.Checked);
            };

            _chkGameMonitorOnly = new Utils.GreenCheckBox
            {
                Text = "Affect game monitor only",
                Location = new Point(150, 20),
                AutoSize = true
            };
            new ToolTip().SetToolTip(_chkGameMonitorOnly,
                "When checked, game vibrance, gamma / black boost and CS2 black flash only change the monitor the game window is on;\n" +
                "other screens keep the desktop look. (The Windows DWM fallback on Intel / AMD always covers every screen.)");
            _chkGameMonitorOnly.CheckedChanged += (s, e) =>
            {
                if (_config.AffectGameMonitorOnly == _chkGameMonitorOnly.Checked) return;
                _config.AffectGameMonitorOnly = _chkGameMonitorOnly.Checked;
                SaveConfig();
                // Move the running game's effect to the new scope right away
                var prof = _currentGameProfile;
                if (_currentGameExe != null && prof != null) ApplyGameProfile(_currentGameExe, prof);
                else _configDialog?.ApplyPreview();
            };

            var gbWinVib = new GroupBox
            {
                Text = "Windows Vibrance Level",
                Location = new Point(10, 46),
                Size = new Size(colW - 20, 62)
            };

            _lblDesktopVibVal = new Label
            {
                Text = "50 %",
                Location = new Point(gbWinVib.Width - 55, 26),
                Size = new Size(45, 20),
                TextAlign = ContentAlignment.MiddleRight
            };

            _tbDesktopVib = new Utils.StepTrackBar
            {
                Minimum = 0,
                Maximum = 100,
                Value = 50,
                TickFrequency = 10,
                Location = new Point(8, 20),
                Size = new Size(gbWinVib.Width - 70, 36)
            };
            _tbDesktopVib.ValueChanged += (s, e) =>
            {
                int val = _tbDesktopVib.Value;
                _lblDesktopVibVal.Text = $"{val} %";
                _config.Desktop.Vibrance = val;
                _vibrance.DesktopLevel = val;
                _saveConfigDebounceTimer?.Stop();
                _saveConfigDebounceTimer?.Start();

                // A running Test Preview keeps the screen; stopping it goes back to this level
                if (_currentGameExe == null && _configDialog?.PreviewLook == null)
                {
                    _vibrance.SetLevel(val);
                }
            };
            _tbDesktopVib.MouseUp += (s, e) =>
            {
                _saveConfigDebounceTimer?.Stop();
                SaveConfig();
            };

            gbWinVib.Controls.Add(_tbDesktopVib);
            gbWinVib.Controls.Add(_lblDesktopVibVal);
            gbSettings.Controls.Add(_chkAutostart);
            gbSettings.Controls.Add(_chkGameMonitorOnly);
            gbSettings.Controls.Add(gbWinVib);

            var gbProg = new GroupBox
            {
                Text = "Program Settings",
                Location = new Point(pad, 132),
                Size = new Size(colW, 324)
            };

            _btnAdd = new Utils.GreenButton
            {
                Text = "Add",
                Location = new Point(10, 20),
                Size = new Size(68, 26),
                BackColor = Color.White,
            };
            _btnAdd.Click += (s, e) => OnAddFromRunning();

            _btnAddManual = new Utils.GreenButton
            {
                Text = "Add manually",
                Location = new Point(84, 20),
                Size = new Size(95, 26),
                BackColor = Color.White,
            };
            _btnAddManual.Click += (s, e) => OnAddManually();

            _btnRemove = new Utils.GreenButton
            {
                Text = "Remove",
                Location = new Point(185, 20),
                Size = new Size(68, 26),
                BackColor = Color.White,
            };
            _btnRemove.Click += (s, e) => OnRemoveSelected();

            _lvGames = new Utils.GreenTileList
            {
                Location = new Point(10, 52),
                Size = new Size(colW - 20, 262),
                View = View.LargeIcon,
                MultiSelect = false,
                HideSelection = false,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Color.White,
                Font = new Font("Segoe UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point)
            };
            _lvGames.DoubleClick += (s, e) => OnEditSelected();
            _lvGames.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Delete) OnRemoveSelected();
            };

            gbProg.Controls.Add(_btnAdd);
            gbProg.Controls.Add(_btnAddManual);
            gbProg.Controls.Add(_btnRemove);
            gbProg.Controls.Add(_lvGames);

            var lblObserverPrompt = new Label
            {
                Text = "Observer status:",
                Location = new Point(pad, 466),
                AutoSize = true
            };

            _lblObserverStatus = new Label
            {
                Text = EngineStatusText(),
                Location = new Point(pad + 95, 466),
                // Ends at the window edge however long the map name is
                Size = new Size(rightX + colW - (pad + 95), 20),
                AutoEllipsis = true,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold, GraphicsUnit.Point),
                ForeColor = Color.FromArgb(22, 163, 74)
            };

            this.Controls.Add(gbSettings);
            this.Controls.Add(gbProg);
            this.Controls.Add(lblObserverPrompt);
            this.Controls.Add(_lblObserverStatus);

            // ==========================================
            // 2. RIGHT SIDE: Quick Resolutions
            // ==========================================
            var gbQuickRes = new GroupBox
            {
                Text = "Quick Resolutions",
                Location = new Point(rightX, 8),
                Size = new Size(colW, 448)
            };

            _lblCurrentRes = new Label
            {
                Text = "Detecting resolution...",
                Location = new Point(10, 20),
                Size = new Size(236, 24),
                Font = new Font("Segoe UI", 9F, FontStyle.Bold, GraphicsUnit.Point),
                ForeColor = Color.FromArgb(30, 41, 59)
            };

            _btnRefreshRes = new Utils.GreenButton
            {
                Text = "Refresh",
                Location = new Point(252, 17),
                Size = new Size(82, 26),
                BackColor = Color.White,
            };
            _btnRefreshRes.Click += (s, e) => RefreshCurrentResolution(rebuildButtons: true);

            gbQuickRes.Controls.Add(_lblCurrentRes);
            gbQuickRes.Controls.Add(_btnRefreshRes);

            // Dynamic Grid of Supported Resolution Buttons
            _pnlResGrid = new FlowLayoutPanel
            {
                Location = new Point(8, 48),
                Size = new Size(328, 344),
                AutoScroll = true,
                WrapContents = true,
                FlowDirection = FlowDirection.LeftToRight,
                Padding = new Padding(0),
                Margin = new Padding(0)
            };
            gbQuickRes.Controls.Add(_pnlResGrid);

            _lblResStatus = new Label
            {
                Text = "Click any resolution button to switch instantly.",
                Location = new Point(10, 398),
                Size = new Size(324, 42),
                Font = new Font("Segoe UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point),
                ForeColor = Color.FromArgb(71, 85, 105)
            };
            gbQuickRes.Controls.Add(_lblResStatus);

            this.Controls.Add(gbQuickRes);

            // ==========================================
            // System Tray
            // ==========================================
            var trayMenu = new ContextMenuStrip { Renderer = new ToolStripProfessionalRenderer(new Utils.GreenMenuColors()) };
            trayMenu.Items.Add("Open GUI 1.3.0", null, (s, e) => RestoreFromTray());
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add("Exit", null, (s, e) =>
            {
                _isExplicitExit = true;
                this.Close();
            });

            _notifyIcon = new NotifyIcon
            {
                Text = "GUI 1.3.0",
                Icon = this.Icon,
                ContextMenuStrip = trayMenu,
                Visible = true
            };
            _notifyIcon.DoubleClick += (s, e) => RestoreFromTray();
            _notifyIcon.MouseClick += (s, e) =>
            {
                if (e.Button == MouseButtons.Left)
                {
                    RestoreFromTray();
                }
            };

            this.FormClosing += OnFormClosing;
            this.FormClosed += (s, e) => CleanupAndRestoreDefaults();

            Utils.LayoutScaling.Finish(this);
            _fullSize = this.Size;
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            // Started minimized: no real size or position yet, RestoreFromTray does it
            if (this.WindowState != FormWindowState.Minimized) FitToScreen();
        }

        private Size _fullSize;

        private void FitToScreen() =>
            Utils.LayoutScaling.FitToScreen(this, this, _fullSize, Screen.FromControl(this).WorkingArea);

        // Tray balloon instead of a dialog: also shows when started minimized by autostart
        private void NotifyConfigRecovery()
        {
            string? text = null;
            if (ConfigManager.IsSaveBlocked)
            {
                text = "Your config.json could not be read or backed up. Defaults are used and changes will NOT be saved this session.";
            }
            else if (ConfigManager.RecoveredBackupPath != null)
            {
                text = $"Your config.json could not be read. Defaults are used; the old file was kept as {Path.GetFileName(ConfigManager.RecoveredBackupPath)}.";
            }
            if (text == null) return;

            try { _notifyIcon.ShowBalloonTip(10000, "GUI: settings reset", text, ToolTipIcon.Warning); } catch { }
        }

        private void InitSingleInstanceListener()
        {
            try
            {
                if (Program.WM_SHOW_EXISTING_INSTANCE != 0)
                {
                    ChangeWindowMessageFilter(Program.WM_SHOW_EXISTING_INSTANCE, MSGFLT_ADD);
                }

                _showWindowEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ShowWindowEventName);
                _showWindowWaitHandle = ThreadPool.RegisterWaitForSingleObject(
                    _showWindowEvent,
                    (state, timedOut) =>
                    {
                        if (!timedOut && !this.IsDisposed && !_isCleanedUp && this.IsHandleCreated)
                        {
                            try
                            {
                                this.BeginInvoke((MethodInvoker)RestoreFromTray);
                            }
                            catch { }
                        }
                    },
                    null,
                    -1,
                    false);
            }
            catch (Exception ex)
            {
                Program.Log($"InitSingleInstanceListener failed: {ex.Message}");
            }
        }

        private const int WM_SYSCOMMAND = 0x0112;
        private const int SC_CLOSE = 0xF060;
        private const int WM_DISPLAYCHANGE = 0x007E;

        protected override void WndProc(ref Message m)
        {
            if (Program.WM_SHOW_EXISTING_INSTANCE != 0 && m.Msg == Program.WM_SHOW_EXISTING_INSTANCE)
            {
                RestoreFromTray();
                return;
            }

            if (m.Msg == WM_DISPLAYCHANGE)
            {
                DisplayTopology.Invalidate();
                _displayChangeTimer?.Stop();
                _displayChangeTimer?.Start();
                if (this.Visible && !_startMinimized)
                {
                    try { RefreshCurrentResolution(); } catch { }
                }
            }

            if (m.Msg == WM_SYSCOMMAND && ((int)m.WParam & 0xFFF0) == SC_CLOSE && !_isExplicitExit)
            {
                if (!ConfigDialogInFront()) this.Hide();
                return;
            }

            base.WndProc(ref m);
        }

        private void PopulateSupportedResolutions()
        {
            _pnlResGrid.SuspendLayout();
            _pnlResGrid.Controls.Clear();
            foreach (var oldBtn in _resButtons)
            {
                try { oldBtn.Dispose(); } catch { }
            }
            _resButtons.Clear();

            var supported = DisplayEngine.GetSupportedResolutions();
            int btnWidth = supported.Count > 16 ? 149 : 158;
            int btnHeight = supported.Count > 16 ? 36 : 38;

            foreach (var (w, h) in supported)
            {
                int resW = w;
                int resH = h;
                var btn = new Utils.GreenButton
                {
                    Text = $"{resW} x {resH}",
                    // Created after the form was scaled, so scaled here
                    Size = LogicalToDeviceUnits(new Size(btnWidth, btnHeight)),
                    Margin = new Padding(LogicalToDeviceUnits(2)),
                    BackColor = Color.White,
                    Font = _resBtnFontRegular,
                    Tag = (resW, resH)
                };
                btn.Click += (s, e) => ApplyResolution(resW, resH);
                _resButtons.Add(btn);
                _pnlResGrid.Controls.Add(btn);
            }

            _pnlResGrid.ResumeLayout();
        }

        private void RefreshCurrentResolution(bool rebuildButtons = false)
        {
            if (rebuildButtons || _resButtons.Count == 0)
            {
                PopulateSupportedResolutions();
            }

            var cur = DisplayEngine.GetCurrentResolution();
            if (cur.HasValue)
            {
                string ratio = DisplayEngine.GetAspectRatioLabel(cur.Value.Width, cur.Value.Height);
                _lblCurrentRes.Text = $"{cur.Value.Width} x {cur.Value.Height} @ {cur.Value.Frequency}Hz ({ratio})";

                foreach (var btn in _resButtons)
                {
                    if (btn.Tag is ValueTuple<int, int> res)
                    {
                        if (res.Item1 == cur.Value.Width && res.Item2 == cur.Value.Height)
                        {
                            btn.Font = _resBtnFontBold;
                            btn.Text = $"✓ {res.Item1} x {res.Item2}";
                        }
                        else
                        {
                            btn.Font = _resBtnFontRegular;
                            btn.Text = $"{res.Item1} x {res.Item2}";
                        }
                    }
                }
            }
            else
            {
                _lblCurrentRes.Text = "Unknown resolution";
            }
        }

        private void ApplyResolution(int width, int height)
        {
            var (ok, msg) = DisplayEngine.SetResolution(width, height);
            _lblResStatus.Text = msg;
            _lblResStatus.ForeColor = ok ? Color.FromArgb(22, 163, 74) : Color.FromArgb(220, 38, 38);
            RefreshCurrentResolution();
        }

        private void LoadConfigToUi()
        {
            // A lost config must not show Autostart as off while Windows still starts the app
            _chkAutostart.Checked = _config.Autostart || AutostartHelper.IsAutostartEnabled();
            _chkGameMonitorOnly.Checked = _config.AffectGameMonitorOnly;

            int deskVib = Math.Clamp(_config.Desktop.Vibrance, 0, 100);
            _tbDesktopVib.Value = deskVib;
            _saveConfigDebounceTimer?.Stop(); // started by the line above, but nothing was changed
            _lblDesktopVibVal.Text = $"{deskVib} %";

            RefreshGameTiles();
        }

        private void RefreshGameTiles(string? selectedExe = null)
        {
            _lvGames.BeginUpdate();
            try
            {
                _lvGames.Items.Clear();

                int iconSize = LogicalToDeviceUnits(48);
                var newImageList = new ImageList
                {
                    ColorDepth = ColorDepth.Depth32Bit,
                    ImageSize = new Size(iconSize, iconSize)
                };

                var oldIcons = new List<Image>(_currentTileIcons);
                _currentTileIcons.Clear();

                var items = new List<ListViewItem>();
                int index = 0;
                List<KeyValuePair<string, GameProfile>> gamesSnapshot;
                lock (_gamesLock)
                {
                    gamesSnapshot = new List<KeyValuePair<string, GameProfile>>(_config.Games);
                }

                foreach (var kvp in gamesSnapshot)
                {
                    string exeKey = kvp.Key.ToLowerInvariant();
                    var prof = kvp.Value;

                    Image iconImg;
                    try
                    {
                        iconImg = IconHelper.GetGameIcon(exeKey, prof.Path, iconSize);
                    }
                    catch
                    {
                        iconImg = IconHelper.CreateBadge(exeKey, iconSize);
                    }

                    _currentTileIcons.Add(iconImg);
                    newImageList.Images.Add(exeKey, iconImg);

                    string label = string.IsNullOrEmpty(prof.Name) ? Path.GetFileNameWithoutExtension(exeKey) : prof.Name;
                    var item = new ListViewItem(label)
                    {
                        ImageIndex = index,
                        ImageKey = exeKey,
                        Tag = exeKey
                    };

                    if (!string.IsNullOrEmpty(selectedExe) && string.Equals(exeKey, selectedExe, StringComparison.OrdinalIgnoreCase))
                    {
                        item.Selected = true;
                        item.Focused = true;
                    }

                    items.Add(item);
                    index++;
                }

                var oldImageList = _lvGames.LargeImageList;
                _lvGames.LargeImageList = newImageList;
                _lvGames.Items.AddRange(items.ToArray());

                oldImageList?.Dispose();
                foreach (var oldImg in oldIcons)
                {
                    try { oldImg.Dispose(); } catch { }
                }
            }
            catch (Exception ex)
            {
                Program.Log($"RefreshGameTiles failed: {ex}");
            }
            finally
            {
                _lvGames.EndUpdate();
            }
        }

        private void OnAddFromRunning()
        {
            if (ConfigDialogInFront()) return;
            using var dlg = new ProcessSelectForm();
            if (dlg.ShowDialog(this) == DialogResult.OK && !string.IsNullOrEmpty(dlg.SelectedExe))
            {
                string exe = dlg.SelectedExe.ToLowerInvariant();
                GameProfile initialProfile;
                GameProfile? existing = null;
                lock (_gamesLock)
                {
                    _config.Games.TryGetValue(exe, out existing);
                }

                if (existing != null)
                {
                    initialProfile = existing.Clone();
                    if (!string.IsNullOrEmpty(dlg.SelectedPath)) initialProfile.Path = dlg.SelectedPath;
                }
                else
                {
                    initialProfile = new GameProfile
                    {
                        Name = Path.GetFileNameWithoutExtension(exe),
                        Path = dlg.SelectedPath ?? "",
                        VibranceEnabled = true,
                        Vibrance = 50,
                        GammaEnabled = false,
                        Gamma = 1.80,
                        BoostEnabled = false,
                        Boost = 0
                    };
                }

                EditProfile(exe, initialProfile);
            }
        }

        private void OnAddManually()
        {
            if (ConfigDialogInFront()) return;
            using var ofd = new OpenFileDialog
            {
                Title = "Select Game",
                Filter = "Executable Files (*.exe)|*.exe|All Files (*.*)|*.*",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)
            };

            if (ofd.ShowDialog(this) == DialogResult.OK)
            {
                string exe = Path.GetFileName(ofd.FileName).ToLowerInvariant();
                GameProfile initialProfile;
                GameProfile? existing = null;
                lock (_gamesLock)
                {
                    _config.Games.TryGetValue(exe, out existing);
                }

                if (existing != null)
                {
                    initialProfile = existing.Clone();
                    initialProfile.Path = ofd.FileName;
                }
                else
                {
                    initialProfile = new GameProfile
                    {
                        Name = Path.GetFileNameWithoutExtension(exe),
                        Path = ofd.FileName,
                        VibranceEnabled = true,
                        Vibrance = 50,
                        GammaEnabled = false,
                        Gamma = 1.80,
                        BoostEnabled = false,
                        Boost = 0
                    };
                }

                EditProfile(exe, initialProfile);
            }
        }

        private void OnEditSelected()
        {
            if (ConfigDialogInFront()) return;
            if (_lvGames.SelectedItems.Count > 0)
            {
                string? exe = _lvGames.SelectedItems[0].Tag as string;
                GameProfile? prof = null;
                if (!string.IsNullOrEmpty(exe))
                {
                    lock (_gamesLock)
                    {
                        _config.Games.TryGetValue(exe, out prof);
                    }
                }

                if (!string.IsNullOrEmpty(exe) && prof != null)
                {
                    EditProfile(exe, prof);
                }
            }
        }

        // Open profile dialog: while its Test Preview runs, that look stays on screen in the game and after Alt-Tab
        private GameConfigForm? _configDialog;

        private void EditProfile(string exe, GameProfile profile)
        {
            using var dlg = new GameConfigForm(exe, profile, _vibrance, _gammaEngine, _gsiListener, () => _config.AffectGameMonitorOnly,
                _config.ColorPresets, () => SaveConfig());
            dlg.Applied += () => SaveProfile(exe, dlg.ResultProfile, keepUnsaved: false);
            dlg.ReapplyRunningGame = () =>
            {
                var current = _currentGameProfile;
                if (_currentGameExe == null || current == null) return false;
                ApplyGameProfile(_currentGameExe, current);
                return true;
            };
            // ShowDialog disables this window, and a disabled window cannot be moved. What must wait for the dialog
            // checks ConfigDialogInFront instead.
            dlg.Shown += (s, e) => EnableWindow(this.Handle, true);
            _configDialog = dlg;
            try
            {
                if (dlg.ShowDialog(this) == DialogResult.OK) SaveProfile(exe, dlg.ResultProfile);
            }
            finally
            {
                _configDialog = null;
                // Closed without taking the focus from the game (X in the Alt-Tab view): the end of a Test Preview went
                // back to the desktop colors
                var current = _currentGameProfile;
                if (!_isCleanedUp && _currentGameExe != null && current != null) ApplyGameProfile(_currentGameExe, current);
            }
        }

        // The game list and closing to the tray wait until the open profile dialog is done
        private bool ConfigDialogInFront()
        {
            if (_configDialog == null) return false;
            _configDialog.Activate();
            return true;
        }

        // keepUnsaved: use the profile until the app closes even if it cannot be written. Apply does not: the dialog is
        // still open and its Revert and Cancel must stay true.
        private bool SaveProfile(string exe, GameProfile profile, bool keepUnsaved = true)
        {
            GameProfile? before;
            lock (_gamesLock)
            {
                _config.Games.TryGetValue(exe, out before);
                _config.Games[exe] = profile;
            }
            bool saved = SaveConfig(keepUnsaved);
            if (!saved && !keepUnsaved)
            {
                lock (_gamesLock)
                {
                    if (before != null) _config.Games[exe] = before;
                    else _config.Games.Remove(exe);
                }
                return false;
            }
            RefreshGameTiles(exe);

            if (string.Equals(_currentGameExe, exe, StringComparison.OrdinalIgnoreCase))
            {
                ApplyGameProfile(exe, profile);
            }
            return saved;
        }

        private bool SaveConfig(bool keepUnsaved = true)
        {
            bool saved = ConfigManager.Save(_config);
            if (!saved)
            {
                try { _notifyIcon.ShowBalloonTip(10000, "GUI: not saved", "config.json could not be written. " +
                    (keepUnsaved ? "The change only lasts until GUI is closed." : "The change was not applied."), ToolTipIcon.Warning); } catch { }
            }
            return saved;
        }

        private void OnRemoveSelected()
        {
            if (ConfigDialogInFront()) return;
            if (_lvGames.SelectedItems.Count > 0)
            {
                string? exe = _lvGames.SelectedItems[0].Tag as string;
                if (!string.IsNullOrEmpty(exe))
                {
                    bool removed = false;
                    lock (_gamesLock)
                    {
                        if (_config.Games.ContainsKey(exe))
                        {
                            _config.Games.Remove(exe);
                            removed = true;
                        }
                    }

                    if (removed)
                    {
                        SaveConfig();
                        RefreshGameTiles();

                        if (string.Equals(_currentGameExe, exe, StringComparison.OrdinalIgnoreCase))
                        {
                            ResetToDesktop();
                        }
                    }
                }
            }
        }

        private void InitObserver()
        {
            _observer.ForegroundAppChanged += OnForegroundAppChanged;
            _observer.Start();
        }

        private void OnForegroundAppChanged(string? exeName, int pid, IntPtr hwnd)
        {
            if (this.IsDisposed || _isCleanedUp || !this.IsHandleCreated) return;

            try
            {
                this.BeginInvoke((MethodInvoker)delegate
                {
                    if (this.IsDisposed || _isCleanedUp) return;
                    string? matchedExe = null;
                    GameProfile? matchedProf = null;
                    if (!string.IsNullOrEmpty(exeName))
                    {
                        lock (_gamesLock)
                        {
                            if (_config.Games.TryGetValue(exeName, out matchedProf))
                            {
                                matchedExe = exeName;
                            }
                        }
                    }

                    if (matchedExe != null && matchedProf != null)
                    {
                        ApplyGameProfile(matchedExe, matchedProf, pid, hwnd);
                    }
                    else
                    {
                        if (_currentGameExe != null)
                        {
                            ResetToDesktop();
                        }
                    }
                });
            }
            catch { }
        }

        // Look of the running game: with CS2, the one of the map being played when it has its own
        private ColorLook CurrentLook(string exe, GameProfile prof) =>
            string.Equals(exe, "cs2.exe", StringComparison.OrdinalIgnoreCase) ? prof.ResolveLook(_gsiListener.CurrentMap) : prof;

        // Look last put on screen (UI thread only), so a map change between two maps without their own look does nothing
        private ColorLook? _appliedLook;

        // GSI threads. CS2 not in focus: nothing to do, ApplyGameProfile picks the map's look on the way back.
        private void OnCs2MapChanged()
        {
            if (this.IsDisposed || _isCleanedUp || !this.IsHandleCreated) return;
            try
            {
                this.BeginInvoke((MethodInvoker)delegate
                {
                    if (this.IsDisposed || _isCleanedUp) return;
                    string? exe = _currentGameExe;
                    var prof = _currentGameProfile;
                    if (exe != null && prof != null && !ReferenceEquals(CurrentLook(exe, prof), _appliedLook))
                    {
                        ApplyGameProfile(exe, prof);
                    }
                    else
                    {
                        UpdateObserverStatus();
                    }
                });
            }
            catch { }
        }

        private void ApplyGameProfile(string exe, GameProfile prof, int pid = 0, IntPtr hwnd = default)
        {
            if (_isCleanedUp) return;
            _currentGameExe = exe;
            _currentGameProfile = prof;
            if (pid > 0)
            {
                _currentGamePid = pid;
            }
            if (hwnd != IntPtr.Zero)
            {
                _currentGameHwnd = hwnd;
            }
            WatchGameProcess(exe, _currentGamePid);

            // Pick the target first (the game's monitor or every monitor) so gamma, black flash (GSI ApplyContrast)
            // and vibrance all land on it
            string? target = EffectTarget(GameWindow());
            _gammaEngine.SetTargetDisplay(target);
            ColorLook look = _configDialog?.PreviewLook ?? CurrentLook(exe, prof);
            _appliedLook = look;
            _vibrance.Apply(look.VibranceEnabled ? look.Vibrance : _config.Desktop.Vibrance, target);

            double g = look.GammaEnabled ? look.Gamma : 2.20;
            double b = look.BoostEnabled ? (look.Boost / 100.0) : 0.0;
            _gammaEngine.SetTone(look.Tone);
            if (string.Equals(exe, "cs2.exe", StringComparison.OrdinalIgnoreCase))
            {
                // Re-applied mid-flash (focus / display change): keep the black flash dim instead of resetting it
                // (no flash: contrast is 1.0 and this equals ApplyCurve / Restore)
                _gammaEngine.ApplyCurveKeepingContrast(g, b);
            }
            else if (look.UsesRamp)
            {
                _gammaEngine.ApplyCurve(g, b);
            }
            else
            {
                _gammaEngine.Restore();
            }

            // Always start watchdog timer while game profile is active to enforce process liveness & gamma
            _gammaEnforceTimer?.Start();

            // Counteract DirectX / GPU driver swapchain reset when Alt-Tabbing back into exclusive fullscreen
            ScheduleReapply(exe, 150);
            ScheduleReapply(exe, 350);

            UpdateObserverStatus();
        }

        private bool IsCurrentGameRunning()
        {
            string? exe = _currentGameExe;
            if (exe == null) return false;

            if (_currentGamePid > 0)
            {
                try
                {
                    using var proc = Process.GetProcessById(_currentGamePid);
                    // ProcessName only drops .exe, not e.g. .bin
                    string expectedName = exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? exe[..^4] : exe;
                    // Not HasExited: it throws for games that refuse a process handle, the only ones polled here.
                    // GetProcessById already throws once the process is gone.
                    return string.Equals(proc.ProcessName, expectedName, StringComparison.OrdinalIgnoreCase);
                }
                catch
                {
                    return false;
                }
            }

            var procs = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe));
            bool running = procs.Length > 0;
            foreach (var p in procs) { try { p.Dispose(); } catch { } }
            return running;
        }

        // One watcher per game process: re-applying the same profile (focus / display change) keeps it
        private void WatchGameProcess(string exe, int pid)
        {
            if (_gameExitWatcher != null && _gameExitWatcher.Pid == pid) return;
            StopWatchingGameProcess();
            if (pid <= 0) return;

            _gameExitWatcher = ProcessExitWatcher.TryStart(pid, exe, () => OnGameProcessExited(pid));
            if (_gameExitWatcher == null)
            {
                Program.Log($"Game exit watcher unavailable for {exe} (PID {pid}) -> polling every second.");
            }
        }

        private void StopWatchingGameProcess()
        {
            _gameExitWatcher?.Dispose();
            _gameExitWatcher = null;
        }

        private void ForgetMapOfExitedGame()
        {
            if (string.Equals(_currentGameExe, "cs2.exe", StringComparison.OrdinalIgnoreCase)) _gsiListener.ClearMap();
        }

        // Thread pool callback of the exit watcher
        private void OnGameProcessExited(int pid)
        {
            if (this.IsDisposed || _isCleanedUp || !this.IsHandleCreated) return;
            try
            {
                this.BeginInvoke((MethodInvoker)delegate
                {
                    if (this.IsDisposed || _isCleanedUp) return;
                    // Another game (or the desktop) may have taken over meanwhile
                    if (_currentGameExe == null || _currentGamePid != pid) return;
                    Program.Log($"{_currentGameExe} (PID {pid}) exited -> desktop settings.");
                    ForgetMapOfExitedGame();
                    ResetToDesktop();
                });
            }
            catch { }
        }

        // Monitor the game effects go to: the one `gameWindow` is on with "Affect game monitor only" (primary when the
        // window is unknown), else every monitor (null)
        private string? EffectTarget(IntPtr gameWindow)
        {
            if (!_config.AffectGameMonitorOnly) return null;
            return DisplayTopology.GetMonitorOfWindow(gameWindow) ?? DisplayTopology.GetPrimaryName();
        }

        // The game window can move to another monitor, or follow a splash on another one, without any focus event
        private void FollowGameWindow()
        {
            var prof = _currentGameProfile;
            if (!_config.AffectGameMonitorOnly || _currentGameExe == null || prof == null) return;
            string? monitor = DisplayTopology.GetMonitorOfWindow(GameWindow());
            if (monitor != null && !string.Equals(monitor, _gammaEngine.TargetDisplay, StringComparison.OrdinalIgnoreCase))
            {
                ApplyGameProfile(_currentGameExe, prof);
            }
        }

        // Window of the running game: the foreground window when it belongs to the game (it follows a window the game
        // recreated, e.g. after a mode change), else the one the observer last reported
        private IntPtr GameWindow()
        {
            IntPtr fg = GetForegroundWindow();
            if (fg != IntPtr.Zero && _currentGamePid > 0)
            {
                GetWindowThreadProcessId(fg, out uint pid);
                if (pid == (uint)_currentGamePid) _currentGameHwnd = fg;
            }
            return _currentGameHwnd;
        }

        // "CS2 GSI Active" follows the live connection. It used to be set only when a profile was applied, which is
        // usually before CS2 sends its first packet, so it rarely showed. Refreshed by _statusLabelTimer while visible.
        // Vibrance and gamma pick their path separately (e.g. a laptop panel on the Intel iGPU: vibrance through DWM,
        // gamma / black flash through the Intel LUT), so both are shown
        private string EngineStatusText()
        {
            string gamma = _gammaEngine.ActiveMode == GammaPipelineMode.DwmCompositor ? "DWM" : "LUT";
            return $"Running! [Vibrance: {_vibrance.EngineName} | Gamma: {gamma}]";
        }

        private void UpdateObserverStatus()
        {
            if (this.IsDisposed || _isCleanedUp) return;
            string text = EngineStatusText();
            if (_gsiListener.IsCs2Connected)
            {
                string? map = _gsiListener.CurrentMap;
                text += map == null ? " • CS2 GSI Active" : $" • CS2: {map}";
            }
            // Only matters to someone who set CS2 up
            bool portProblem = _gsiListener.IsPortUnavailable && _config.Games.ContainsKey("cs2.exe");
            if (portProblem) text += $" • CS2: port {_gsiListener.Port} in use";
            if (_lblObserverStatus.Text != text) _lblObserverStatus.Text = text;
            _lblObserverStatus.ForeColor = portProblem ? Color.FromArgb(180, 83, 9) : Color.FromArgb(22, 163, 74);
        }

        private double _lastLoggedFlashedFraction = -1.0;

        private void OnCs2GsiStateUpdated(double flashed, double smoked, bool isPlayerActive, string? rawFlashed)
        {
            if (this.IsDisposed || _isCleanedUp) return;

            // Check if CS2 is active: either tracked as current game, or foreground window belongs to cs2.exe.
            // Runs on the GSI threads: only reads _currentGameExe (owned by the UI thread), never writes it, so a
            // packet racing an Alt-Tab cannot mark CS2 as the current game after ResetToDesktop and dim the desktop.
            bool isCs2Active = string.Equals(_currentGameExe, "cs2.exe", StringComparison.OrdinalIgnoreCase)
                || IsForegroundCs2();

            // Only apply anti-flash if CS2 is focused
            if (!isCs2Active)
            {
                LogGsiGate($"skipped: CS2 not active (current game '{_currentGameExe ?? "none"}', foreground is not cs2.exe)");
                // CRITICAL FAILSAFE: If screen was dimmed while in CS2, but user Alt-Tabbed out or CS2 closed/crashed,
                // restore contrast immediately so desktop / other apps are never stuck dimmed!
                if (_gammaEngine.CurrentContrast < 0.999)
                {
                    _gammaEngine.ApplyContrast(1.0);
                }
                return;
            }

            GameProfile? cs2Prof;
            lock (_gamesLock)
            {
                _config.Games.TryGetValue("cs2.exe", out cs2Prof);
            }

            if (cs2Prof == null || !cs2Prof.Cs2AntiFlashEnabled)
            {
                LogGsiGate("skipped: no cs2.exe profile, or anti-flash disabled in it");
                if (_gammaEngine.CurrentContrast < 0.999)
                {
                    _gammaEngine.ApplyContrast(1.0);
                }
                return;
            }

            // CS2 detected without its profile applied (GSI ahead of the focus event): with
            // "Affect game monitor only", dim the monitor of the focused CS2 window. An applied profile has set the target.
            if (_config.AffectGameMonitorOnly && _gammaEngine.TargetDisplay == null)
            {
                _gammaEngine.SetTargetDisplay(EffectTarget(GetForegroundWindow()));
            }

            double f = flashed;
            double contrast = (1.0 - f) / (1.0 + f);

            // Apply Max Dimming ratio
            double maxDim = Math.Clamp(cs2Prof.Cs2AntiFlashMaxDim, 20, 100) / 100.0;
            double effectiveContrast = 1.0 - (1.0 - contrast) * maxDim;

            // 1. CRITICAL PATH: Apply contrast immediately to GPU hardware (0.00ms delay!)
            bool applied = _gammaEngine.ApplyContrast(effectiveContrast);
            // The UI thread may have left CS2 between the check above and this write: do not leave the desktop dimmed
            if (effectiveContrast < 0.999 &&
                !string.Equals(_currentGameExe, "cs2.exe", StringComparison.OrdinalIgnoreCase) && !IsForegroundCs2())
            {
                _gammaEngine.ApplyContrast(1.0);
            }
            LogGsiGate("applying");

            // 2. NON-CRITICAL PATH: Log state changes asynchronously (only if debug logging is explicitly enabled)
            bool shouldLog = (f <= 0.01 && _lastLoggedFlashedFraction > 0.01) || Math.Abs(f - _lastLoggedFlashedFraction) > 0.05;
            if (Program.EnableLogging && shouldLog)
            {
                _lastLoggedFlashedFraction = f;
                string path = $"ok={applied}, mode={_gammaEngine.ActiveMode}, target={_gammaEngine.TargetDisplay ?? "all"}";
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    if (f > 0.02)
                    {
                        Program.Log($"[CS2 Flash] Flashed={f * 100:0.0}% (raw='{rawFlashed}') -> Dimming screen (contrast={effectiveContrast:0.00}, {path})");
                    }
                    else
                    {
                        Program.Log($"[CS2 Flash] Flash ended (raw='{rawFlashed}') -> Screen restored ({path}).");
                    }
                });
            }
        }

        // Why GSI packets are (not) acted on, logged when it changes: a skipped packet otherwise leaves no trace
        private string? _lastGsiGate;

        private void LogGsiGate(string gate)
        {
            if (!Program.EnableLogging || gate == _lastGsiGate) return;
            _lastGsiGate = gate;
            Program.Log($"[CS2 GSI] {gate}");
        }

        // Last foreground window checked by IsForegroundCs2, so packets while the same window stays focused skip the
        // process name lookup. Replaced as a whole (immutable), since the GSI apply and watchdog threads both read it.
        private sealed record ForegroundSample(IntPtr Hwnd, uint Pid, bool IsCs2);
        private volatile ForegroundSample? _lastForegroundSample;

        private bool IsForegroundCs2()
        {
            try
            {
                IntPtr fg = GetForegroundWindow();
                if (fg == IntPtr.Zero) return false;
                GetWindowThreadProcessId(fg, out uint pid);
                if (pid == 0) return false;

                var cached = _lastForegroundSample;
                if (cached != null && cached.Hwnd == fg && cached.Pid == pid) return cached.IsCs2;

                bool isCs2 = string.Equals(ProcessHelper.GetProcessExeName((int)pid), "cs2.exe", StringComparison.OrdinalIgnoreCase);
                _lastForegroundSample = new ForegroundSample(fg, pid, isCs2);
                return isCs2;
            }
            catch
            {
                return false;
            }
        }

        // Reads the look when it fires: the map (or the saved profile) may have changed since it was scheduled
        private void ScheduleReapply(string exe, int delayMs)
        {
            Task.Delay(delayMs).ContinueWith(_ =>
            {
                if (this.IsDisposed || _isCleanedUp || !this.IsHandleCreated) return;
                try
                {
                    this.BeginInvoke((MethodInvoker)delegate
                    {
                        if (this.IsDisposed || _isCleanedUp) return;
                        if (string.Equals(_currentGameExe, exe, StringComparison.OrdinalIgnoreCase))
                        {
                            var look = _appliedLook;
                            if (look == null) return;
                            if (look.VibranceEnabled)
                            {
                                _vibrance.Apply(look.Vibrance, _gammaEngine.TargetDisplay);
                            }
                            if (look.UsesRamp)
                            {
                                _gammaEngine.EnforceIfNeeded();
                            }
                        }
                    });
                }
                catch { }
            });
        }

        private void ResetToDesktop()
        {
            if (_isCleanedUp) return;
            _currentGameExe = null;
            _currentGamePid = 0;
            _currentGameHwnd = IntPtr.Zero;
            _currentGameProfile = null;
            _appliedLook = null;
            StopWatchingGameProcess();
            _gammaEnforceTimer?.Stop();
            RestoreDesktopColors();
            UpdateObserverStatus();
        }

        private void RestoreDesktopColors()
        {
            if (_configDialog?.PreviewLook != null)
            {
                _configDialog.ApplyPreview();
                return;
            }
            _vibrance.Restore();
            // Reset every LUT first, then drop the target, so the game curve never spreads to all monitors.
            // Also retries a monitor that refused an earlier reset (e.g. during a mode switch).
            _gammaEngine.Restore();
            _gammaEngine.SetTargetDisplay(null);
        }

        // HDMI plugged / unplugged, MUX or Advanced Optimus switch, resolution change...
        // NVIDIA handles go stale and a newly attached monitor starts with a default LUT, so re-enumerate and re-apply.
        private void OnDisplayTopologyChanged()
        {
            if (this.IsDisposed || _isCleanedUp) return;
            try
            {
                DisplayTopology.Invalidate();
                _vibrance.RefreshDisplays();

                var prof = _currentGameProfile;
                if (_currentGameExe != null && prof != null)
                {
                    ApplyGameProfile(_currentGameExe, prof);
                }
                else
                {
                    RestoreDesktopColors();
                    UpdateObserverStatus();
                }
            }
            catch (Exception ex)
            {
                Program.Log($"OnDisplayTopologyChanged failed: {ex.Message}");
            }

            _configDialog?.RefitToScreen();
            RefitToScreen();
        }

        // Too high for the screen now, or cut to a lower resolution before. Else it stays where the user put it.
        private void RefitToScreen()
        {
            if (this.IsDisposed || !this.Visible || this.WindowState == FormWindowState.Minimized) return;
            if (this.AutoScroll || this.Height > Screen.FromControl(this).WorkingArea.Height) FitToScreen();
        }

        private bool _wasMinimized;

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            bool minimized = this.WindowState == FormWindowState.Minimized;
            // The resolution may have changed meanwhile. Posted: the window is still being restored.
            if (_wasMinimized && !minimized && this.IsHandleCreated) this.BeginInvoke((MethodInvoker)RefitToScreen);
            _wasMinimized = minimized;
        }

        public void RestoreFromTray()
        {
            if (this.IsDisposed || _isCleanedUp) return;
            _startMinimized = false;
            if (!this.ShowInTaskbar)
            {
                this.ShowInTaskbar = true;
            }
            bool wasHidden = !this.Visible;
            if (wasHidden)
            {
                // The resolution or the primary monitor may have changed meanwhile
                try { RefreshCurrentResolution(rebuildButtons: true); } catch { }
            }
            this.Show();
            if (this.WindowState == FormWindowState.Minimized)
            {
                this.WindowState = FormWindowState.Normal;
            }
            if (wasHidden) FitToScreen();
            this.BringToFront();
            this.Activate();
            if (this.IsHandleCreated)
            {
                SetForegroundWindow(this.Handle);
            }
        }

        // SessionEnded (WM_ENDSESSION) only fires once logoff/shutdown is final.
        // SessionEnding (WM_QUERYENDSESSION) can still be cancelled, which would leave a dead app holding the mutex.
        private void OnSessionEnded(object sender, SessionEndedEventArgs e)
        {
            Program.Log($"SystemEvents.SessionEnded triggered ({e.Reason})");
            CleanupAndRestoreDefaults();
        }

        public void CleanupAndRestoreDefaults()
        {
            if (_isCleanedUp) return;
            _isCleanedUp = true;

            Program.Log("CleanupAndRestoreDefaults: Resetting all applied machine values to default...");

            try { SystemEvents.SessionEnded -= OnSessionEnded; } catch { }
            try { _showWindowWaitHandle?.Unregister(null); } catch { }
            try { _showWindowEvent?.Dispose(); } catch { }

            Action uiCleanup = () =>
            {
                try { _gammaEnforceTimer?.Stop(); } catch { }
                try { _gammaEnforceTimer?.Dispose(); } catch { }
                try { StopWatchingGameProcess(); } catch { }
                try { _observer.Stop(); } catch { }

                try
                {
                    if (_notifyIcon != null)
                    {
                        _notifyIcon.Visible = false;
                        _notifyIcon.Dispose();
                    }
                }
                catch { }

                try { _lvGames?.LargeImageList?.Dispose(); } catch { }
                try
                {
                    foreach (var img in _currentTileIcons)
                    {
                        try { img.Dispose(); } catch { }
                    }
                    _currentTileIcons.Clear();
                }
                catch { }
                try
                {
                    // Flush a debounced Desktop Vibrance change that has not been written yet
                    if (_saveConfigDebounceTimer != null && _saveConfigDebounceTimer.Enabled)
                    {
                        _saveConfigDebounceTimer.Stop();
                        ConfigManager.Save(_config);
                    }
                }
                catch { }
                try { _saveConfigDebounceTimer?.Stop(); } catch { }
                try { _saveConfigDebounceTimer?.Dispose(); } catch { }
                try { _displayChangeTimer?.Stop(); } catch { }
                try { _displayChangeTimer?.Dispose(); } catch { }
                try { _statusLabelTimer?.Stop(); } catch { }
                try { _statusLabelTimer?.Dispose(); } catch { }
                try
                {
                    _pnlResGrid?.Controls.Clear();
                    _resButtons.Clear();
                }
                catch { }
                try { _resBtnFontRegular?.Dispose(); } catch { }
                try { _resBtnFontBold?.Dispose(); } catch { }
            };

            if (!Environment.HasShutdownStarted && this.IsHandleCreated && !this.IsDisposed)
            {
                if (this.InvokeRequired)
                {
                    try
                    {
                        var asyncResult = this.BeginInvoke(uiCleanup);
                        if (!asyncResult.AsyncWaitHandle.WaitOne(300))
                        {
                            uiCleanup();
                        }
                    }
                    catch
                    {
                        uiCleanup();
                    }
                }
                else
                {
                    uiCleanup();
                }
            }
            else
            {
                uiCleanup();
            }

            _currentGameExe = null;
            _currentGamePid = 0;

            // 1. Reset Vibrance (NVIDIA DVC / Windows DWM) back to default (50%)
            try { _vibrance.ResetToDefault(); } catch { }
            try { _vibrance.Dispose(); } catch { }

            // 2. Reset Gamma & Black Boost back to linear identity default
            try { _gammaEngine.ResetToIdentity(); } catch { }
            try { _gammaEngine.Dispose(); } catch { }
            try { DwmShaderColorEngine.Uninitialize(); } catch { }

            // 3. Restore default screen resolution if changed during this session
            try { DisplayEngine.RestoreDefaultResolution(); } catch { }

            // 4. Stop CS2 GSI Listener
            try { _gsiListener.Dispose(); } catch { }
        }

        private void OnFormClosing(object? sender, FormClosingEventArgs e)
        {
            if (!_isExplicitExit && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                this.Hide();
                return;
            }

            if (e.CloseReason == CloseReason.WindowsShutDown)
            {
                // Raised on WM_QUERYENDSESSION: shutdown may still be cancelled, so keep running.
                // Cleanup happens in FormClosed / SessionEnded once the session really ends.
                Program.Log("MainForm.OnFormClosing: WindowsShutDown query, deferring cleanup until session ends");
                return;
            }

            Program.Log($"MainForm.OnFormClosing triggered: CloseReason = {e.CloseReason}, Cancel = {e.Cancel}");
            CleanupAndRestoreDefaults();
        }
    }
}
