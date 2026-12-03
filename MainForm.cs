using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace TyperHyper
{
    public class MainForm : Form
    {
        private const int WM_HOTKEY = 0x0312;
        private const int HOTKEY_ID = 1001;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        private AppConfig _config;
        private KeyboardTriggerHook _keyboardHook;
        private CancellationTokenSource _cts;
        private CancellationTokenSource _typingCts;
        private NotifyIcon _trayIcon;
        private ContextMenuStrip _trayMenu;

        private bool _isProcessing;
        private bool _hasAnswer;
        private bool _isDelivering;
        private bool _hookInstalled;
        private bool _hotkeyRegistered;
        private int _currentPercent;
        private int _lastClipboardPercent = -1;
        private DateTime _lastClipboardWrite = DateTime.MinValue;
        private string _lastAnswer = "";
        private bool _allowCloseExit;
        private bool _shownTrayHint;
        private Color _lastTrayColor = Color.Empty;

        // UI Controls
        private Label _lblStatusBadge;
        private Label _lblStatusDetail;
        private ProgressBar _progressBar;
        private Button _btnCapture;
        private Button _btnCancel;
        private Button _btnCopyAnswer;
        private TextBox _txtOutput;
        private PictureBox _picPreview;
        private Label _lblPreviewInfo;
        private Label _lblHookStatus;

        // Settings Controls
        private TextBox _txtApiKey;
        private CheckBox _chkShowKey;
        private ComboBox _cmbModel;
        private Button _btnRefreshModels;
        private ComboBox _cmbHotkey;
        private TextBox _txtTrigger;
        private ComboBox _cmbDeliveryMode;
        private NumericUpDown _numTypingDelayMs;
        private CheckBox _chkCancelOnEsc;
        private TextBox _txtSystemPrompt;
        private CheckBox _chkStripFences;
        private CheckBox _chkHideOnCapture;
        private CheckBox _chkAllMonitors;
        private CheckBox _chkAutoOcr;
        private Button _btnSaveSettings;

        private readonly Color _bgDark = Color.FromArgb(18, 22, 31);
        private readonly Color _bgCard = Color.FromArgb(28, 34, 48);
        private readonly Color _bgInput = Color.FromArgb(20, 25, 36);
        private readonly Color _fgText = Color.FromArgb(236, 240, 248);
        private readonly Color _fgMuted = Color.FromArgb(156, 168, 190);
        private readonly Color _accentBlue = Color.FromArgb(45, 127, 249);
        private readonly Color _accentGreen = Color.FromArgb(16, 185, 129);
        private readonly Color _accentAmber = Color.FromArgb(245, 158, 11);
        private readonly Color _accentRed = Color.FromArgb(239, 68, 68);

        public MainForm()
        {
            _config = AppConfig.Load();
            InitializeUi();
            InitializeTray();
            LoadConfigIntoUi();
            InstallKeyboardHook();
            RefreshVisionModelsAsync(false);
        }

        private void InitializeUi()
        {
            this.Text = "TyperHyper — Screen AI & /go Auto-Paster";
            this.Size = new Size(920, 680);
            this.MinimumSize = new Size(780, 560);
            this.StartPosition = FormStartPosition.CenterScreen;
            this.BackColor = _bgDark;
            this.ForeColor = _fgText;
            this.Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
            this.Icon = CreateAppIcon(_accentBlue);

            // Top status bar panel
            Panel topPanel = new Panel();
            topPanel.Dock = DockStyle.Top;
            topPanel.Height = 112;
            topPanel.Padding = new Padding(16, 12, 16, 10);
            topPanel.BackColor = _bgCard;

            _lblStatusBadge = new Label();
            _lblStatusBadge.Text = "IDLE";
            _lblStatusBadge.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            _lblStatusBadge.ForeColor = Color.White;
            _lblStatusBadge.BackColor = _accentBlue;
            _lblStatusBadge.AutoSize = false;
            _lblStatusBadge.Size = new Size(110, 24);
            _lblStatusBadge.TextAlign = ContentAlignment.MiddleCenter;
            _lblStatusBadge.Location = new Point(16, 14);

            _lblStatusDetail = new Label();
            _lblStatusDetail.Text = "Press " + _config.CaptureHotkey + " or click Capture & Process to process screen content.";
            _lblStatusDetail.Font = new Font("Segoe UI", 10f, FontStyle.Regular);
            _lblStatusDetail.ForeColor = _fgText;
            _lblStatusDetail.AutoEllipsis = true;
            _lblStatusDetail.Location = new Point(136, 15);
            _lblStatusDetail.Size = new Size(740, 24);
            _lblStatusDetail.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

            _progressBar = new ProgressBar();
            _progressBar.Location = new Point(16, 46);
            _progressBar.Size = new Size(872, 12);
            _progressBar.Minimum = 0;
            _progressBar.Maximum = 100;
            _progressBar.Value = 0;
            _progressBar.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

            _btnCapture = MakeButton("Capture Screen (" + _config.CaptureHotkey + ")", _accentBlue, new Point(16, 68), new Size(270, 32));
            _btnCapture.Click += delegate { StartCaptureAndProcess(); };

            _btnCancel = MakeButton("Cancel", Color.FromArgb(65, 75, 95), new Point(295, 68), new Size(90, 32));
            _btnCancel.Enabled = false;
            _btnCancel.Click += delegate { CancelProcessing(); };

            _btnCopyAnswer = MakeButton("Copy Answer", Color.FromArgb(50, 62, 82), new Point(394, 68), new Size(125, 32));
            _btnCopyAnswer.Enabled = false;
            _btnCopyAnswer.Click += delegate { CopyAnswerManually(); };

            _lblHookStatus = new Label();
            _lblHookStatus.Text = "Initializing hooks...";
            _lblHookStatus.ForeColor = _fgMuted;
            _lblHookStatus.Font = new Font("Segoe UI", 8.5f);
            _lblHookStatus.Location = new Point(528, 75);
            _lblHookStatus.Size = new Size(360, 20);
            _lblHookStatus.TextAlign = ContentAlignment.MiddleRight;
            _lblHookStatus.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

            topPanel.Controls.Add(_lblStatusBadge);
            topPanel.Controls.Add(_lblStatusDetail);
            topPanel.Controls.Add(_progressBar);
            topPanel.Controls.Add(_btnCapture);
            topPanel.Controls.Add(_btnCancel);
            topPanel.Controls.Add(_btnCopyAnswer);
            topPanel.Controls.Add(_lblHookStatus);

            // Tab control
            TabControl tabs = new TabControl();
            tabs.Dock = DockStyle.Fill;
            tabs.Padding = new Point(12, 6);

            TabPage tabOutput = new TabPage("Output & Screen Preview");
            tabOutput.BackColor = _bgDark;
            tabOutput.Padding = new Padding(12);
            BuildOutputTab(tabOutput);

            TabPage tabSettings = new TabPage("OpenRouter & Trigger Settings");
            tabSettings.BackColor = _bgDark;
            tabSettings.Padding = new Padding(14);
            BuildSettingsTab(tabSettings);

            tabs.TabPages.Add(tabOutput);
            tabs.TabPages.Add(tabSettings);

            this.Controls.Add(tabs);
            this.Controls.Add(topPanel);
        }

        private void BuildOutputTab(TabPage page)
        {
            SplitContainer split = new SplitContainer();
            split.Dock = DockStyle.Fill;
            split.Orientation = Orientation.Vertical;
            split.SplitterDistance = 560;
            split.BackColor = _bgDark;

            // Left: Answer output
            Panel leftPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 0, 8, 0) };
            Label lblOut = new Label
            {
                Text = "Processed Answer (triggered when you type /go):",
                Dock = DockStyle.Top,
                Height = 24,
                ForeColor = _fgMuted
            };
            _txtOutput = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ScrollBars = ScrollBars.Both,
                WordWrap = false,
                ReadOnly = true,
                BackColor = _bgInput,
                ForeColor = Color.FromArgb(220, 232, 245),
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Consolas", 10f),
                Text = "No screen processed yet.\r\n\r\nWorkflow:\r\n1. Set your OpenRouter API key in the Settings tab.\r\n2. Press " + _config.CaptureHotkey + " (or click Capture & Process) to capture the whole screen.\r\n3. While processing, pasting (Ctrl+V) outputs: \"still loading XX%\"\r\n4. When finished, pasting (Ctrl+V) outputs: \"100 completed answer ready\"\r\n5. Type " + _config.TriggerKeyword + " in any text field to automatically erase " + _config.TriggerKeyword + " and paste the full processed answer!"
            };
            leftPanel.Controls.Add(_txtOutput);
            leftPanel.Controls.Add(lblOut);

            // Right: Screenshot preview
            Panel rightPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8, 0, 0, 0) };
            _lblPreviewInfo = new Label
            {
                Text = "Last Captured Screen:",
                Dock = DockStyle.Top,
                Height = 24,
                ForeColor = _fgMuted
            };
            _picPreview = new PictureBox
            {
                Dock = DockStyle.Fill,
                BackColor = _bgInput,
                BorderStyle = BorderStyle.FixedSingle,
                SizeMode = PictureBoxSizeMode.Zoom
            };
            rightPanel.Controls.Add(_picPreview);
            rightPanel.Controls.Add(_lblPreviewInfo);

            split.Panel1.Controls.Add(leftPanel);
            split.Panel2.Controls.Add(rightPanel);
            page.Controls.Add(split);
        }

        private void BuildSettingsTab(TabPage page)
        {
            Panel container = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = _bgDark };
            int y = 10;

            // API Key
            container.Controls.Add(MakeLabel("OpenRouter API Key:", 12, y));
            _txtApiKey = new TextBox
            {
                Location = new Point(190, y - 3),
                Size = new Size(460, 26),
                BackColor = _bgInput,
                ForeColor = _fgText,
                BorderStyle = BorderStyle.FixedSingle,
                UseSystemPasswordChar = true
            };
            _chkShowKey = new CheckBox
            {
                Text = "Show",
                Location = new Point(660, y - 1),
                AutoSize = true,
                ForeColor = _fgMuted
            };
            _chkShowKey.CheckedChanged += delegate { _txtApiKey.UseSystemPasswordChar = !_chkShowKey.Checked; };
            container.Controls.Add(_txtApiKey);
            container.Controls.Add(_chkShowKey);
            y += 38;

            // Model
            container.Controls.Add(MakeLabel("OpenRouter Vision Model:", 12, y));
            _cmbModel = new ComboBox
            {
                Location = new Point(190, y - 3),
                Size = new Size(460, 26),
                BackColor = _bgInput,
                ForeColor = _fgText,
                DropDownStyle = ComboBoxStyle.DropDown
            };
            _cmbModel.Items.AddRange(new object[]
            {
                "nvidia/nemotron-3.5-super-vl:free",
                "google/gemma-4-31b-it:free",
                "google/gemma-4-26b-a4b-it:free",
                "nvidia/nemotron-3-nano-omni-30b-a3b-reasoning:free",
                "particle-ai/particle-1:free",
                "google/gemini-2.5-flash",
                "google/gemini-2.5-pro",
                "openai/gpt-4o-mini",
                "openai/gpt-4o",
                "anthropic/claude-3.5-sonnet",
                "qwen/qwen2.5-vl-72b-instruct"
            });
            _btnRefreshModels = MakeButton("Refresh Vision Models", Color.FromArgb(55, 68, 92), new Point(660, y - 4), new Size(165, 28));
            _btnRefreshModels.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            _btnRefreshModels.Click += delegate { RefreshVisionModelsAsync(true); };
            container.Controls.Add(_cmbModel);
            container.Controls.Add(_btnRefreshModels);
            y += 38;

            // Capture Hotkey
            container.Controls.Add(MakeLabel("Capture Hotkey:", 12, y));
            _cmbHotkey = new ComboBox
            {
                Location = new Point(190, y - 3),
                Size = new Size(220, 26),
                BackColor = _bgInput,
                ForeColor = _fgText,
                DropDownStyle = ComboBoxStyle.DropDown
            };
            _cmbHotkey.Items.AddRange(new object[]
            {
                "Ctrl+Shift+S",
                "Ctrl+Alt+S",
                "Ctrl+Shift+Space",
                "Ctrl+Alt+G",
                "F9",
                "F10"
            });
            container.Controls.Add(_cmbHotkey);

            // Trigger Keyword
            container.Controls.Add(MakeLabel("Paste Trigger:", 435, y));
            _txtTrigger = new TextBox
            {
                Location = new Point(540, y - 3),
                Size = new Size(110, 26),
                BackColor = _bgInput,
                ForeColor = _fgText,
                BorderStyle = BorderStyle.FixedSingle
            };
            container.Controls.Add(_txtTrigger);
            y += 38;

            // Delivery Mode
            container.Controls.Add(MakeLabel("Trigger Delivery Mode:", 12, y));
            _cmbDeliveryMode = new ComboBox
            {
                Location = new Point(190, y - 3),
                Size = new Size(460, 26),
                BackColor = _bgInput,
                ForeColor = _fgText,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            _cmbDeliveryMode.Items.Add("Human Typer (Built-in human-speed typing — Recommended)");
            _cmbDeliveryMode.Items.Add("Instant Paste via Clipboard (Ctrl+V)");
            container.Controls.Add(_cmbDeliveryMode);
            y += 38;

            // Human Typing Speed
            container.Controls.Add(MakeLabel("Typing Delay (ms/char):", 12, y));
            _numTypingDelayMs = new NumericUpDown
            {
                Location = new Point(190, y - 3),
                Size = new Size(90, 26),
                Minimum = 1,
                Maximum = 250,
                Value = 12,
                BackColor = _bgInput,
                ForeColor = _fgText
            };
            container.Controls.Add(_numTypingDelayMs);
            Label lblSpeedHint = new Label
            {
                Text = "Lower = faster (12 ms ≈ human speed, 1-3 ms = hyper fast)",
                Location = new Point(290, y),
                AutoSize = true,
                ForeColor = _fgMuted
            };
            container.Controls.Add(lblSpeedHint);
            y += 36;

            _chkCancelOnEsc = new CheckBox
            {
                Text = "Press Esc anytime to immediately stop human typing",
                Location = new Point(190, y),
                AutoSize = true,
                ForeColor = _fgText
            };
            container.Controls.Add(_chkCancelOnEsc);
            y += 28;

            // Checkboxes
            _chkStripFences = new CheckBox
            {
                Text = "Strip markdown code fences (```cpp ... ```) from output",
                Location = new Point(190, y),
                AutoSize = true,
                ForeColor = _fgText
            };
            container.Controls.Add(_chkStripFences);
            y += 28;

            _chkHideOnCapture = new CheckBox
            {
                Text = "Hide TyperHyper window briefly while taking screenshot",
                Location = new Point(190, y),
                AutoSize = true,
                ForeColor = _fgText
            };
            container.Controls.Add(_chkHideOnCapture);
            y += 28;

            _chkAllMonitors = new CheckBox
            {
                Text = "Capture entire virtual screen across all monitors",
                Location = new Point(190, y),
                AutoSize = true,
                ForeColor = _fgText
            };
            container.Controls.Add(_chkAllMonitors);
            y += 28;

            _chkAutoOcr = new CheckBox
            {
                Text = "Auto-OCR fallback (Tesseract) if a text-only chat model is selected",
                Location = new Point(190, y),
                AutoSize = true,
                ForeColor = _fgText
            };
            container.Controls.Add(_chkAutoOcr);
            y += 36;

            // System Prompt
            container.Controls.Add(MakeLabel("System Prompt:", 12, y));
            _txtSystemPrompt = new TextBox
            {
                Location = new Point(190, y - 3),
                Size = new Size(560, 110),
                Multiline = true,
                ScrollBars = ScrollBars.Vertical,
                BackColor = _bgInput,
                ForeColor = _fgText,
                BorderStyle = BorderStyle.FixedSingle
            };
            container.Controls.Add(_txtSystemPrompt);
            y += 124;

            _btnSaveSettings = MakeButton("Save & Apply Settings", _accentGreen, new Point(190, y), new Size(210, 34));
            _btnSaveSettings.Click += delegate { SaveSettingsFromUi(); };
            container.Controls.Add(_btnSaveSettings);

            page.Controls.Add(container);
        }

        private Label MakeLabel(string text, int x, int y)
        {
            return new Label
            {
                Text = text,
                Location = new Point(x, y),
                Size = new Size(172, 22),
                ForeColor = _fgMuted
            };
        }

        private Button MakeButton(string text, Color backColor, Point loc, Size size)
        {
            Button btn = new Button();
            btn.Text = text;
            btn.Location = loc;
            btn.Size = size;
            btn.FlatStyle = FlatStyle.Flat;
            btn.FlatAppearance.BorderSize = 0;
            btn.BackColor = backColor;
            btn.ForeColor = Color.White;
            btn.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            btn.Cursor = Cursors.Hand;
            return btn;
        }

        private void InitializeTray()
        {
            _trayMenu = new ContextMenuStrip();
            _trayMenu.Items.Add("Capture & Process Screen", null, delegate { StartCaptureAndProcess(); });
            _trayMenu.Items.Add("Copy Processed Answer", null, delegate { CopyAnswerManually(); });
            _trayMenu.Items.Add(new ToolStripSeparator());
            _trayMenu.Items.Add("Show TyperHyper", null, delegate { ShowMainWindow(); });
            _trayMenu.Items.Add("Exit", null, delegate { ExitApplication(); });

            _trayIcon = new NotifyIcon();
            _trayIcon.Text = "TyperHyper — Idle";
            _trayIcon.Icon = CreateAppIcon(_accentBlue);
            _trayIcon.ContextMenuStrip = _trayMenu;
            _trayIcon.Visible = true;
            _trayIcon.DoubleClick += delegate { ShowMainWindow(); };
        }

        private void LoadConfigIntoUi()
        {
            _txtApiKey.Text = _config.ApiKey ?? "";
            _cmbModel.Text = _config.Model;
            _cmbHotkey.Text = _config.CaptureHotkey;
            _txtTrigger.Text = _config.TriggerKeyword;
            _cmbDeliveryMode.SelectedIndex = (_config.DeliveryModeIndex == (int)DeliveryMode.InstantPaste) ? 1 : 0;
            int delay = _config.TypingDelayMs;
            if (delay < 1) delay = 12;
            if (delay > 250) delay = 250;
            _numTypingDelayMs.Value = delay;
            _chkCancelOnEsc.Checked = _config.CancelTypingOnEscape;
            _chkStripFences.Checked = _config.StripMarkdownFences;
            _chkHideOnCapture.Checked = _config.HideWindowDuringCapture;
            _chkAllMonitors.Checked = _config.CaptureAllMonitors;
            _chkAutoOcr.Checked = _config.AutoOcrFallback;
            _txtSystemPrompt.Text = _config.SystemPrompt;
            _btnCapture.Text = "Capture Screen (" + _config.CaptureHotkey + ")";
        }

        private void SaveSettingsFromUi()
        {
            _config.ApiKey = _txtApiKey.Text.Trim();
            _config.Model = string.IsNullOrWhiteSpace(_cmbModel.Text) ? "google/gemini-2.5-flash" : _cmbModel.Text.Trim();
            _config.CaptureHotkey = string.IsNullOrWhiteSpace(_cmbHotkey.Text) ? "Ctrl+Shift+S" : _cmbHotkey.Text.Trim();
            _config.TriggerKeyword = string.IsNullOrWhiteSpace(_txtTrigger.Text) ? "/go" : _txtTrigger.Text.Trim();
            _config.DeliveryModeIndex = (_cmbDeliveryMode.SelectedIndex == 1) ? (int)DeliveryMode.InstantPaste : (int)DeliveryMode.HumanTyper;
            _config.TypingDelayMs = (int)_numTypingDelayMs.Value;
            _config.CancelTypingOnEscape = _chkCancelOnEsc.Checked;
            _config.StripMarkdownFences = _chkStripFences.Checked;
            _config.HideWindowDuringCapture = _chkHideOnCapture.Checked;
            _config.CaptureAllMonitors = _chkAllMonitors.Checked;
            _config.AutoOcrFallback = _chkAutoOcr.Checked;
            _config.SystemPrompt = _txtSystemPrompt.Text;

            _config.Save();
            _btnCapture.Text = "Capture Screen (" + _config.CaptureHotkey + ")";

            if (_keyboardHook != null)
            {
                _keyboardHook.TriggerKeyword = _config.TriggerKeyword;
            }

            RegisterConfiguredHotkey();
            MessageBox.Show(this, "Settings saved and applied.", "TyperHyper", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void RefreshVisionModelsAsync(bool interactive)
        {
            if (_btnRefreshModels != null)
            {
                _btnRefreshModels.Enabled = false;
                _btnRefreshModels.Text = "Loading...";
            }

            Thread t = new Thread(new ThreadStart(delegate
            {
                try
                {
                    List<string> models = OpenRouterClient.FetchVisionModels();
                    if (!this.IsDisposed)
                    {
                        this.BeginInvoke(new Action(delegate
                        {
                            string current = _cmbModel.Text;
                            if (models != null && models.Count > 0)
                            {
                                _cmbModel.Items.Clear();
                                for (int i = 0; i < models.Count; i++)
                                {
                                    _cmbModel.Items.Add(models[i]);
                                }
                                _cmbModel.Text = current;
                            }
                            if (_btnRefreshModels != null)
                            {
                                _btnRefreshModels.Enabled = true;
                                _btnRefreshModels.Text = "Refresh Vision Models";
                            }
                            if (interactive)
                            {
                                MessageBox.Show(
                                    this,
                                    "Loaded " + (models != null ? models.Count : 0) + " vision-capable OpenRouter models (free vision models listed first).",
                                    "TyperHyper",
                                    MessageBoxButtons.OK,
                                    MessageBoxIcon.Information);
                            }
                        }));
                    }
                }
                catch (Exception ex)
                {
                    if (!this.IsDisposed)
                    {
                        this.BeginInvoke(new Action(delegate
                        {
                            if (_btnRefreshModels != null)
                            {
                                _btnRefreshModels.Enabled = true;
                                _btnRefreshModels.Text = "Refresh Vision Models";
                            }
                            if (interactive)
                            {
                                MessageBox.Show(this, "Failed to fetch models: " + ex.Message, "TyperHyper", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            }
                        }));
                    }
                }
            }));
            t.IsBackground = true;
            t.Start();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            RegisterConfiguredHotkey();
        }

        private void RegisterConfiguredHotkey()
        {
            if (!this.IsHandleCreated) return;
            UnregisterHotKey(this.Handle, HOTKEY_ID);

            uint mods;
            Keys key;
            bool ok = false;
            if (HotkeyParser.TryParse(_config.CaptureHotkey, out mods, out key))
            {
                ok = RegisterHotKey(this.Handle, HOTKEY_ID, mods | HotkeyParser.MOD_NOREPEAT, (uint)key);
            }

            _hotkeyRegistered = ok;
            UpdateHookStatusLabel();
        }

        private void InstallKeyboardHook()
        {
            _keyboardHook = new KeyboardTriggerHook();
            _keyboardHook.TriggerKeyword = _config.TriggerKeyword;
            _keyboardHook.TriggerDetected += OnTriggerDetected;
            _keyboardHook.EscapePressed += OnEscapePressed;
            _hookInstalled = _keyboardHook.Install();
            UpdateHookStatusLabel();
        }

        private void OnEscapePressed()
        {
            if (_config.CancelTypingOnEscape && _isDelivering && _typingCts != null)
            {
                try { _typingCts.Cancel(); } catch { }
            }
        }

        private void UpdateHookStatusLabel()
        {
            if (_lblHookStatus == null) return;
            string hk = _hotkeyRegistered ? ("Hotkey " + _config.CaptureHotkey + " OK") : ("Hotkey " + _config.CaptureHotkey + " busy");
            string hookStr = _hookInstalled ? "Trigger " + _config.TriggerKeyword + " active" : "Trigger hook failed";
            _lblHookStatus.Text = hk + " | " + hookStr;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY && m.WParam.ToInt32() == HOTKEY_ID)
            {
                StartCaptureAndProcess();
                return;
            }
            base.WndProc(ref m);
        }

        private void StartCaptureAndProcess()
        {
            if (_isProcessing)
            {
                return;
            }

            // Sync unsaved UI key/model if user edited without clicking Save yet
            if (!string.IsNullOrWhiteSpace(_txtApiKey.Text))
            {
                _config.ApiKey = _txtApiKey.Text.Trim();
            }
            if (!string.IsNullOrWhiteSpace(_cmbModel.Text))
            {
                _config.Model = _cmbModel.Text.Trim();
            }

            if (string.IsNullOrWhiteSpace(_config.ApiKey))
            {
                ShowMainWindow();
                SetStatus("NO API KEY", _accentRed, "Enter your OpenRouter API key in the Settings tab first.", 0);
                MessageBox.Show(this, "Please enter your OpenRouter API key in the Settings tab first.", "TyperHyper", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _isProcessing = true;
            _hasAnswer = false;
            _lastAnswer = "";
            _currentPercent = 0;
            _lastClipboardPercent = -1;
            _lastClipboardWrite = DateTime.MinValue;

            _btnCapture.Enabled = false;
            _btnCancel.Enabled = true;
            _btnCopyAnswer.Enabled = false;
            _txtOutput.Text = "Capturing screen and sending to OpenRouter...";

            UpdateLoadingProgress(0, "Capturing screen...");
            ForceUpdateClipboard("still loading 0%");

            _cts = new CancellationTokenSource();
            CancellationToken token = _cts.Token;
            AppConfig snapshot = AppConfig.Load();
            snapshot.ApiKey = _config.ApiKey;
            snapshot.Model = _config.Model;
            snapshot.SystemPrompt = _config.SystemPrompt;
            snapshot.StripMarkdownFences = _config.StripMarkdownFences;
            snapshot.HideWindowDuringCapture = _config.HideWindowDuringCapture;
            snapshot.CaptureAllMonitors = _config.CaptureAllMonitors;
            snapshot.AutoOcrFallback = _config.AutoOcrFallback;

            // Hide briefly via Opacity=0 if visible so screenshot doesn't capture TyperHyper itself
            double prevOpacity = this.Opacity;
            bool hidWindow = false;
            if (snapshot.HideWindowDuringCapture && this.Visible && this.WindowState != FormWindowState.Minimized)
            {
                this.Opacity = 0;
                Application.DoEvents();
                Thread.Sleep(120);
                hidWindow = true;
            }

            CapturedScreen screen = null;
            try
            {
                screen = ScreenCapture.Capture(snapshot.CaptureAllMonitors, snapshot.MaxImageWidth, snapshot.JpegQuality);
            }
            catch (Exception ex)
            {
                if (hidWindow) this.Opacity = prevOpacity;
                FinishWithError("Screen capture failed: " + ex.Message);
                return;
            }

            if (hidWindow)
            {
                this.Opacity = prevOpacity;
            }

            if (_picPreview.Image != null)
            {
                _picPreview.Image.Dispose();
            }
            _picPreview.Image = new Bitmap(screen.PreviewBitmap);
            _lblPreviewInfo.Text = string.Format(
                "Last Captured Screen ({0}x{1} -> {2}x{3}, {4} KB):",
                screen.OriginalWidth,
                screen.OriginalHeight,
                screen.EncodedWidth,
                screen.EncodedHeight,
                Math.Max(1, screen.PayloadBytes / 1024));

            string imageDataUri = screen.DataUri;
            byte[] imageBytes = screen.ImageBytes;
            screen.Dispose();

            UpdateLoadingProgress(8, "Screen captured, uploading to OpenRouter...");

            Thread worker = new Thread(new ThreadStart(delegate
            {
                try
                {
                    string answer = OpenRouterClient.ProcessScreen(
                        snapshot,
                        imageDataUri,
                        imageBytes,
                        delegate(int pct, string msg)
                        {
                            if (!this.IsDisposed)
                            {
                                try
                                {
                                    this.BeginInvoke(new Action(delegate
                                    {
                                        if (_isProcessing)
                                        {
                                            UpdateLoadingProgress(pct, msg);
                                        }
                                    }));
                                }
                                catch { }
                            }
                        },
                        token);

                    if (!this.IsDisposed)
                    {
                        this.BeginInvoke(new Action(delegate { FinishWithSuccess(answer); }));
                    }
                }
                catch (OperationCanceledException)
                {
                    if (!this.IsDisposed)
                    {
                        this.BeginInvoke(new Action(delegate { FinishCancelled(); }));
                    }
                }
                catch (Exception ex)
                {
                    if (!this.IsDisposed)
                    {
                        this.BeginInvoke(new Action(delegate { FinishWithError(ex.Message); }));
                    }
                }
            }));
            worker.IsBackground = true;
            worker.Start();
        }

        private void UpdateLoadingProgress(int percent, string message)
        {
            if (percent < 0) percent = 0;
            if (percent > 99) percent = 99;
            if (percent < _currentPercent) percent = _currentPercent;
            _currentPercent = percent;

            SetStatus("LOADING " + percent + "%", _accentAmber, "still loading " + percent + "% — " + message, percent);
            _trayIcon.Text = "TyperHyper — still loading " + percent + "%";
            UpdateTrayIcon(_accentAmber);

            DateTime now = DateTime.UtcNow;
            if (percent != _lastClipboardPercent && (now - _lastClipboardWrite).TotalMilliseconds >= 350)
            {
                _lastClipboardPercent = percent;
                _lastClipboardWrite = now;
                SafeClipboard.SetText("still loading " + percent + "%");
            }
        }

        private void ForceUpdateClipboard(string text)
        {
            _lastClipboardWrite = DateTime.UtcNow;
            SafeClipboard.SetText(text);
        }

        private void FinishWithSuccess(string answer)
        {
            _isProcessing = false;
            _hasAnswer = true;
            _lastAnswer = answer ?? "";
            _currentPercent = 100;

            _btnCapture.Enabled = true;
            _btnCancel.Enabled = false;
            _btnCopyAnswer.Enabled = !string.IsNullOrEmpty(_lastAnswer);

            _txtOutput.WordWrap = false;
            _txtOutput.ScrollBars = ScrollBars.Both;
            _txtOutput.Text = _lastAnswer;
            ForceUpdateClipboard("100 completed answer ready");

            SetStatus("READY 100%", _accentGreen, "100 completed answer ready — type " + _config.TriggerKeyword + " in any text field to paste.", 100);
            _trayIcon.Text = "TyperHyper — 100 completed answer ready";
            UpdateTrayIcon(_accentGreen);
            _trayIcon.ShowBalloonTip(2000, "TyperHyper Ready", "100 completed answer ready. Type " + _config.TriggerKeyword + " to paste.", ToolTipIcon.Info);
        }

        private void FinishWithError(string errorMessage)
        {
            _isProcessing = false;
            _hasAnswer = false;
            _currentPercent = 0;

            _btnCapture.Enabled = true;
            _btnCancel.Enabled = false;
            _btnCopyAnswer.Enabled = false;

            _txtOutput.WordWrap = true;
            _txtOutput.ScrollBars = ScrollBars.Vertical;
            _txtOutput.Text = "ERROR:\r\n" + errorMessage;
            SetStatus("ERROR", _accentRed, errorMessage, 0);
            _trayIcon.Text = "TyperHyper — Error";
            UpdateTrayIcon(_accentRed);
            ForceUpdateClipboard("error: " + errorMessage);
        }

        private void FinishCancelled()
        {
            _isProcessing = false;
            _currentPercent = 0;

            _btnCapture.Enabled = true;
            _btnCancel.Enabled = false;
            _btnCopyAnswer.Enabled = !string.IsNullOrEmpty(_lastAnswer);

            SetStatus("CANCELLED", _accentBlue, "Processing cancelled.", 0);
            _trayIcon.Text = "TyperHyper — Idle";
            UpdateTrayIcon(_accentBlue);
        }

        private void CancelProcessing()
        {
            if (_cts != null)
            {
                try { _cts.Cancel(); } catch { }
            }
            if (_typingCts != null)
            {
                try { _typingCts.Cancel(); } catch { }
            }
        }

        private void CopyAnswerManually()
        {
            if (!string.IsNullOrEmpty(_lastAnswer))
            {
                SafeClipboard.SetText(_lastAnswer);
                SetStatus("COPIED", _accentGreen, "Processed answer copied directly to clipboard.", 100);
            }
        }

        private void OnTriggerDetected()
        {
            // Must return immediately from WH_KEYBOARD_LL hook; dispatch onto UI thread -> background worker
            if (this.IsDisposed) return;
            try
            {
                this.BeginInvoke(new Action(HandleTriggerOnUiThread));
            }
            catch { }
        }

        private void HandleTriggerOnUiThread()
        {
            if (_isDelivering)
            {
                return;
            }

            string payloadToDeliver = null;
            DeliveryMode mode = _config.GetDeliveryMode();
            int triggerLen = (_config.TriggerKeyword ?? "/go").Length;
            int typingDelayMs = _config.TypingDelayMs;
            int typingJitterMs = _config.TypingJitterMs;
            bool isFinalAnswer = false;

            if (_isProcessing)
            {
                payloadToDeliver = "still loading " + _currentPercent + "%";
                if (mode == DeliveryMode.HumanTyper)
                {
                    typingDelayMs = Math.Min(typingDelayMs, 8);
                    typingJitterMs = Math.Min(typingJitterMs, 3);
                }
            }
            else if (_hasAnswer && !string.IsNullOrEmpty(_lastAnswer))
            {
                payloadToDeliver = _lastAnswer;
                isFinalAnswer = true;
            }
            else
            {
                _trayIcon.ShowBalloonTip(1500, "TyperHyper", "No answer ready yet. Press " + _config.CaptureHotkey + " to capture screen.", ToolTipIcon.Warning);
                return;
            }

            _isDelivering = true;
            _typingCts = new CancellationTokenSource();
            CancellationToken typingToken = _typingCts.Token;

            if (isFinalAnswer && mode == DeliveryMode.HumanTyper)
            {
                _btnCancel.Enabled = true;
                SetStatus("TYPING...", _accentAmber, "Human-typing answer (press Esc to stop)...", 0);
                _trayIcon.Text = "TyperHyper — Typing answer...";
                UpdateTrayIcon(_accentAmber);
            }

            // Wait ~35ms off the hook callback so the target app completes processing the final trigger key ('o')
            ThreadPool.QueueUserWorkItem(delegate
            {
                bool cancelled = false;
                try
                {
                    Thread.Sleep(35);
                    Action<string> staClipboardSetter = delegate(string text)
                    {
                        try
                        {
                            this.Invoke(new Action(delegate { SafeClipboard.SetText(text); }));
                        }
                        catch { }
                    };

                    Action<int, int> onTypingProgress = delegate(int typed, int total)
                    {
                        if (!this.IsDisposed && isFinalAnswer && mode == DeliveryMode.HumanTyper)
                        {
                            int pct = total > 0 ? Math.Min(100, (int)Math.Round(100.0 * typed / total)) : 100;
                            try
                            {
                                this.BeginInvoke(new Action(delegate
                                {
                                    if (_isDelivering)
                                    {
                                        SetStatus("TYPING " + pct + "%", _accentAmber, string.Format("Typing character {0}/{1} (Esc to stop)...", typed, total), pct);
                                    }
                                }));
                            }
                            catch { }
                        }
                    };

                    TextInjector.EraseTriggerAndDeliver(
                        triggerLen,
                        payloadToDeliver,
                        mode,
                        typingDelayMs,
                        typingJitterMs,
                        staClipboardSetter,
                        onTypingProgress,
                        typingToken);
                }
                catch (OperationCanceledException)
                {
                    cancelled = true;
                }
                catch (Exception ex)
                {
                    AppLog.Error("DeliverTrigger", ex);
                    if (!this.IsDisposed)
                    {
                        this.BeginInvoke(new Action(delegate
                        {
                            SetStatus("ERROR", _accentRed, ex.Message, 100);
                            _trayIcon.ShowBalloonTip(2500, "TyperHyper Delivery Error", ex.Message, ToolTipIcon.Error);
                        }));
                    }
                    return;
                }
                finally
                {
                    _isDelivering = false;
                    if (_typingCts != null)
                    {
                        _typingCts.Dispose();
                        _typingCts = null;
                    }
                    if (_keyboardHook != null)
                    {
                        _keyboardHook.ClearBuffer();
                    }
                }

                if (isFinalAnswer && !this.IsDisposed)
                {
                    this.BeginInvoke(new Action(delegate
                    {
                        if (!_isProcessing)
                        {
                            _btnCancel.Enabled = false;
                        }
                        if (cancelled)
                        {
                            SetStatus("STOPPED", _accentBlue, "Typing stopped by user. Type " + _config.TriggerKeyword + " to retry or " + _config.CaptureHotkey + " for new capture.", 100);
                            _trayIcon.Text = "TyperHyper — 100 completed answer ready";
                            UpdateTrayIcon(_accentGreen);
                        }
                        else if (mode == DeliveryMode.HumanTyper)
                        {
                            SetStatus("READY 100%", _accentGreen, "Done typing. Press " + _config.CaptureHotkey + " for next capture or " + _config.TriggerKeyword + " again.", 100);
                            _trayIcon.Text = "TyperHyper — 100 completed answer ready";
                            UpdateTrayIcon(_accentGreen);
                        }
                    }));
                }
            });
        }

        private void SetStatus(string badgeText, Color badgeColor, string detail, int progress)
        {
            _lblStatusBadge.Text = badgeText;
            _lblStatusBadge.BackColor = badgeColor;
            _lblStatusDetail.Text = detail;
            if (progress < 0) progress = 0;
            if (progress > 100) progress = 100;
            _progressBar.Value = progress;
        }

        private void ShowMainWindow()
        {
            this.Show();
            if (this.WindowState == FormWindowState.Minimized)
            {
                this.WindowState = FormWindowState.Normal;
            }
            this.Activate();
        }

        private void ExitApplication()
        {
            _allowCloseExit = true;
            this.Close();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_allowCloseExit && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                this.Hide();
                if (!_shownTrayHint)
                {
                    _shownTrayHint = true;
                    _trayIcon.ShowBalloonTip(2000, "TyperHyper Running in Background",
                        "Hotkey " + _config.CaptureHotkey + " and trigger " + _config.TriggerKeyword + " remain active.",
                        ToolTipIcon.Info);
                }
                return;
            }

            CancelProcessing();
            if (this.IsHandleCreated)
            {
                UnregisterHotKey(this.Handle, HOTKEY_ID);
            }
            if (_keyboardHook != null)
            {
                _keyboardHook.Dispose();
                _keyboardHook = null;
            }
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
                _trayIcon = null;
            }
            base.OnFormClosing(e);
        }

        private void UpdateTrayIcon(Color color)
        {
            if (_trayIcon == null || _lastTrayColor == color) return;
            _lastTrayColor = color;
            Icon old = _trayIcon.Icon;
            _trayIcon.Icon = CreateAppIcon(color);
            if (old != null) old.Dispose();
        }

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool DestroyIcon(IntPtr handle);

        private static Icon CreateAppIcon(Color accent)
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (SolidBrush bg = new SolidBrush(Color.FromArgb(20, 26, 38)))
                {
                    g.FillEllipse(bg, 1, 1, 30, 30);
                }
                using (Pen ring = new Pen(accent, 3f))
                {
                    g.DrawEllipse(ring, 2, 2, 28, 28);
                }
                using (Font f = new Font("Segoe UI", 12f, FontStyle.Bold))
                using (SolidBrush txt = new SolidBrush(Color.White))
                {
                    StringFormat sf = new StringFormat
                    {
                        Alignment = StringAlignment.Center,
                        LineAlignment = StringAlignment.Center
                    };
                    g.DrawString("T", f, txt, new RectangleF(0, 1, 32, 31), sf);
                }

                IntPtr hIcon = bmp.GetHicon();
                Icon icon = (Icon)Icon.FromHandle(hIcon).Clone();
                DestroyIcon(hIcon);
                return icon;
            }
        }
    }
}
