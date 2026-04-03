using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace MuPuTTY
{
    public class MainForm : Form
    {
        private static readonly Color AppBackColor = Color.FromArgb(236, 240, 245);
        private static readonly Color SidebarBackColor = Color.FromArgb(248, 250, 252);
        private static readonly Color SidebarSectionColor = Color.FromArgb(226, 232, 240);
        private static readonly Color AccentColor = Color.FromArgb(37, 99, 235);
        private static readonly Color ContentBackColor = Color.FromArgb(15, 23, 42);

        private SplitContainer _splitContainer;
        private SplitContainer _leftSplitContainer;
        private TreeView _sessionTree;
        private FlowLayoutPanel _windowListPanel;
        private Label _windowListLabel;
        private Label _sessionListLabel;
        private ToolStrip _toolStrip;
        private Panel _contentPanel;
        private ContextMenuStrip _windowMenu;
        private ContextMenuStrip _sessionMenu;

        // All open sessions
        private readonly List<SessionTab> _tabs = new List<SessionTab>();
        private SessionTab _activeTab;
        private readonly InputLanguage _englishInputLanguage;

        private class SessionTab
        {
            public string SessionName;
            public string TabName;
            public Process Process;
            public IntPtr Hwnd;
            public PuTTYHostPanel HostPanel;
            public Button WindowButton;

            public override string ToString()
            {
                return TabName;
            }
        }

        private class PuTTYHostPanel : Panel
        {
            public IntPtr PuTTYHwnd;
            private const int WM_PARENTNOTIFY = 0x0210;
            private const int WM_LBUTTONDOWN = 0x0201;

            protected override void WndProc(ref Message m)
            {
                base.WndProc(ref m);
                if (m.Msg == WM_PARENTNOTIFY && (m.WParam.ToInt32() & 0xFFFF) == WM_LBUTTONDOWN)
                {
                    if (PuTTYHwnd != IntPtr.Zero)
                        NativeMethods.TryFocusWindow(PuTTYHwnd);
                }
            }
        }

        public MainForm()
        {
            Text = "MuPuTTY - Multi-Tab PuTTY";
            Size = new Size(1180, 760);
            MinimumSize = new Size(960, 620);
            StartPosition = FormStartPosition.CenterScreen;
            WindowState = FormWindowState.Maximized;
            Icon = SystemIcons.Application;
            BackColor = AppBackColor;
            _englishInputLanguage = FindEnglishInputLanguage();

            BuildUI();
            LoadSessionList();
            KeyPreview = true;
        }

        private void BuildUI()
        {
            // --- Toolbar ---
            _toolStrip = new ToolStrip
            {
                Dock = DockStyle.Top,
                GripStyle = ToolStripGripStyle.Hidden,
                BackColor = Color.White,
                Padding = new Padding(10, 6, 10, 6),
                RenderMode = ToolStripRenderMode.System
            };
            var btnRefresh = new ToolStripButton("Refresh Sessions") { DisplayStyle = ToolStripItemDisplayStyle.Text };
            var btnCloseCurrent = new ToolStripButton("Close Current") { DisplayStyle = ToolStripItemDisplayStyle.Text };
            var btnFileBrowser = new ToolStripButton("Open File Browser") { DisplayStyle = ToolStripItemDisplayStyle.Text };
            btnRefresh.Click += (s, e) => LoadSessionList();
            btnCloseCurrent.Click += (s, e) => CloseCurrentTab();
            btnFileBrowser.Click += OnOpenFileBrowser;
            var btnLocate = new ToolStripButton("Set PuTTY Path...") { DisplayStyle = ToolStripItemDisplayStyle.Text };
            btnLocate.Click += OnLocatePuTTY;
            btnRefresh.Font = new Font("Segoe UI Semibold", 9f);
            btnCloseCurrent.Font = new Font("Segoe UI Semibold", 9f);
            btnFileBrowser.Font = new Font("Segoe UI Semibold", 9f);
            btnLocate.Font = new Font("Segoe UI Semibold", 9f);
            _toolStrip.Items.Add(btnRefresh);
            _toolStrip.Items.Add(new ToolStripSeparator());
            _toolStrip.Items.Add(btnCloseCurrent);
            _toolStrip.Items.Add(new ToolStripSeparator());
            _toolStrip.Items.Add(btnFileBrowser);
            _toolStrip.Items.Add(new ToolStripSeparator());
            _toolStrip.Items.Add(btnLocate);
            Controls.Add(_toolStrip);

            _windowMenu = new ContextMenuStrip();
            _windowMenu.Items.Add("Close", null, OnCloseWindowMenuClick);
            _windowMenu.Items.Add("Close Others", null, OnCloseOtherWindowsMenuClick);
            _windowMenu.Items.Add("Close All", null, OnCloseAllWindowsMenuClick);

            _sessionMenu = new ContextMenuStrip();
            _sessionMenu.Items.Add("Open File Browser", null, OnOpenFileBrowser);

            // --- SplitContainer ---
            _splitContainer = new SplitContainer
            {
                Dock = DockStyle.Fill,
                SplitterDistance = 240,
                FixedPanel = FixedPanel.Panel1
            };

            _leftSplitContainer = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Horizontal,
                SplitterDistance = 360,
                FixedPanel = FixedPanel.None,
                BackColor = SidebarSectionColor,
                Panel1MinSize = 180,
                Panel2MinSize = 120
            };

            // Left top: session tree
            var sessionPanel = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = SidebarBackColor,
                Padding = new Padding(10, 10, 10, 10)
            };

            _sessionListLabel = new Label
            {
                Dock = DockStyle.Top,
                Height = 34,
                Text = "Sessions",
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(8, 0, 0, 0),
                Font = new Font("Segoe UI Semibold", 10f),
                ForeColor = Color.FromArgb(30, 41, 59),
                BackColor = SidebarSectionColor
            };

            _sessionTree = new TreeView
            {
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.None,
                BackColor = SidebarBackColor,
                ForeColor = Color.FromArgb(15, 23, 42),
                Font = new Font("Segoe UI", 9.5f),
                ShowLines = false,
                ShowPlusMinus = false,
                ShowRootLines = false,
                FullRowSelect = true,
                ShowNodeToolTips = true,
                HideSelection = false
            };
            _sessionTree.NodeMouseDoubleClick += OnSessionDoubleClick;
            _sessionTree.NodeMouseClick += OnSessionTreeMouseClick;
            sessionPanel.Controls.Add(_sessionTree);
            sessionPanel.Controls.Add(_sessionListLabel);
            _leftSplitContainer.Panel1.Controls.Add(sessionPanel);

            // Left bottom: open window list
            var windowPanel = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(10, 10, 10, 10),
                BackColor = SidebarBackColor
            };

            _windowListLabel = new Label
            {
                Dock = DockStyle.Top,
                Height = 34,
                Text = "Open Windows",
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(8, 0, 0, 0),
                Font = new Font("Segoe UI Semibold", 10f),
                ForeColor = Color.FromArgb(30, 41, 59),
                BackColor = SidebarSectionColor
            };

            _windowListPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                BackColor = Color.White,
                Padding = new Padding(0, 2, 0, 2)
            };

            windowPanel.Controls.Add(_windowListPanel);
            windowPanel.Controls.Add(_windowListLabel);
            _leftSplitContainer.Panel2.Controls.Add(windowPanel);
            _splitContainer.Panel1.Controls.Add(_leftSplitContainer);

            // Right: content only
            var panel2 = _splitContainer.Panel2;
            panel2.BackColor = ContentBackColor;
            panel2.Padding = new Padding(12);

            _contentPanel = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = ContentBackColor,
                Padding = new Padding(0)
            };

            panel2.Controls.Add(_contentPanel);

            Controls.Add(_splitContainer);
            Controls.SetChildIndex(_toolStrip, 0);
        }

        private void LoadSessionList()
        {
            _sessionTree.Nodes.Clear();
            var root = new TreeNode("Sessions")
            {
                NodeFont = new Font("Segoe UI Semibold", 9.5f, FontStyle.Bold)
            };

            var sessions = PuTTYSessionManager.LoadSessions();
            if (sessions.Count == 0)
            {
                root.Nodes.Add(new TreeNode("(No saved sessions found)") { ForeColor = Color.Gray });
            }
            else
            {
                foreach (var name in sessions)
                {
                    var node = new TreeNode(name);
                    string info = PuTTYSessionManager.GetSessionInfo(name);
                    if (!string.IsNullOrEmpty(info))
                        node.ToolTipText = info;
                    root.Nodes.Add(node);
                }
            }

            _sessionTree.Nodes.Add(root);
            root.Expand();
        }

        private void OnSessionDoubleClick(object sender, TreeNodeMouseClickEventArgs e)
        {
            var node = e.Node;
            if (node.Parent == null || node.ForeColor == Color.Gray)
                return;

            string sessionName = node.Text;
            string tabName = sessionName;

            // Count existing tabs with same session to generate unique name
            int count = 0;
            foreach (var t in _tabs)
            {
                if (t.SessionName == sessionName)
                    count++;
            }
            if (count > 0)
                tabName = sessionName + "(" + count + ")";

            OpenSession(sessionName, tabName);
        }

        private void OnSessionTreeMouseClick(object sender, TreeNodeMouseClickEventArgs e)
        {
            _sessionTree.SelectedNode = e.Node;
            if (e.Button != MouseButtons.Right)
                return;

            if (e.Node.Parent == null || e.Node.ForeColor == Color.Gray)
                return;

            _sessionMenu.Tag = e.Node.Text;
            _sessionMenu.Show(_sessionTree, e.Location);
        }

        private void OpenSession(string sessionName, string tabName)
        {
            try
            {
                Cursor = Cursors.WaitCursor;

                var process = PuTTYSessionManager.LaunchSession(sessionName);
                var hwnd = PuTTYSessionManager.WaitForMainWindow(process);

                if (hwnd == IntPtr.Zero)
                {
                    Cursor = Cursors.Default;
                    MessageBox.Show("Failed to get PuTTY window handle.",
                        "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    try { process.Kill(); } catch { }
                    return;
                }

                // Host panel for this session
                var hostPanel = new PuTTYHostPanel
                {
                    Dock = DockStyle.Fill,
                    BackColor = ContentBackColor,
                    Visible = false
                };
                _contentPanel.Controls.Add(hostPanel);

                // Embed PuTTY
                NativeMethods.EmbedWindow(hwnd, hostPanel);
                hostPanel.PuTTYHwnd = hwnd;

                // Create session tab record
                var tab = new SessionTab
                {
                    SessionName = sessionName,
                    TabName = tabName,
                    Process = process,
                    Hwnd = hwnd,
                    HostPanel = hostPanel
                };

                var windowButton = CreateWindowButton(tab);
                tab.WindowButton = windowButton;

                _tabs.Add(tab);
                _windowListPanel.Controls.Add(windowButton);

                // Handle resize
                hostPanel.Resize += (s, ev) => NativeMethods.FitToParent(tab.Hwnd, hostPanel);

                // Handle process exit
                process.EnableRaisingEvents = true;
                process.Exited += (s, ev) =>
                {
                    if (IsDisposed) return;
                    try { BeginInvoke(new Action(() => CloseTab(tab))); } catch { }
                };

                Cursor = Cursors.Default;
                SwitchTo(tab);
            }
            catch (Exception ex)
            {
                Cursor = Cursors.Default;
                MessageBox.Show("Failed to open session: " + ex.Message,
                    "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void SwitchTo(SessionTab tab)
        {
            if (!_tabs.Contains(tab)) return;

            _activeTab = tab;

            // Show only the active embedded PuTTY window.
            foreach (var t in _tabs)
            {
                bool active = (t == tab);
                t.HostPanel.Visible = active;
                NativeMethods.ShowWindow(t.Hwnd, active ? NativeMethods.SW_SHOW : NativeMethods.SW_HIDE);
                if (active)
                    t.HostPanel.BringToFront();
                UpdateWindowButtonStyle(t, active);
            }

            FocusActivePuTTY();
        }

        private void FocusActivePuTTY()
        {
            var tab = _activeTab;
            if (tab == null || tab.HostPanel == null || tab.HostPanel.IsDisposed)
                return;

            // Delay focus until the form/control activation and layout have settled.
            BeginInvoke(new Action(() =>
            {
                if (IsDisposed || !Visible)
                    return;

                if (!_tabs.Contains(tab) || tab.HostPanel.IsDisposed)
                    return;

                EnsureEnglishInputLanguage();
                NativeMethods.EmbedWindow(tab.Hwnd, tab.HostPanel);
                NativeMethods.FitToParent(tab.Hwnd, tab.HostPanel);
                NativeMethods.TryFocusWindow(tab.Hwnd);
            }));
        }

        private static InputLanguage FindEnglishInputLanguage()
        {
            foreach (InputLanguage language in InputLanguage.InstalledInputLanguages)
            {
                if (language.Culture.TwoLetterISOLanguageName == "en")
                    return language;
            }

            return null;
        }

        private void EnsureEnglishInputLanguage()
        {
            if (_englishInputLanguage == null)
                return;

            var current = InputLanguage.CurrentInputLanguage;
            if (current == null || !Equals(current.Culture, _englishInputLanguage.Culture))
                InputLanguage.CurrentInputLanguage = _englishInputLanguage;
        }

        private void CloseTab(SessionTab tab)
        {
            _tabs.Remove(tab);

            // Kill process
            try
            {
                if (!tab.Process.HasExited)
                    tab.Process.Kill();
            }
            catch { }
            tab.Process.Dispose();

            // Remove UI
            if (tab.WindowButton != null)
            {
                _windowListPanel.Controls.Remove(tab.WindowButton);
                tab.WindowButton.Dispose();
            }
            _contentPanel.Controls.Remove(tab.HostPanel);
            tab.HostPanel.Dispose();

            // Switch to another tab or clear
            if (_activeTab == tab)
            {
                _activeTab = null;
                if (_tabs.Count > 0)
                    SwitchTo(_tabs[_tabs.Count - 1]);
            }
        }

        private void CloseCurrentTab()
        {
            if (_activeTab != null)
                CloseTab(_activeTab);
        }

        private void CloseOtherTabs(SessionTab keepTab)
        {
            var toClose = new List<SessionTab>();
            foreach (var tab in _tabs)
            {
                if (tab != keepTab)
                    toClose.Add(tab);
            }

            foreach (var tab in toClose)
                CloseTab(tab);
        }

        private void CloseAllTabs()
        {
            var toClose = new List<SessionTab>(_tabs);
            foreach (var tab in toClose)
                CloseTab(tab);
        }

        private void OnLocatePuTTY(object sender, EventArgs e)
        {
            using (var dlg = new OpenFileDialog())
            {
                dlg.Title = "Locate putty.exe";
                dlg.Filter = "PuTTY|putty.exe|All Files|*.*";
                if (dlg.ShowDialog() == DialogResult.OK)
                {
                    PuTTYSessionManager.SetPuTTYPath(dlg.FileName);
                    MessageBox.Show("PuTTY path set to: " + dlg.FileName, "MuPuTTY",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
        }

        private void OnOpenFileBrowser(object sender, EventArgs e)
        {
            string sessionName = ResolveSessionNameForFileBrowser(sender);
            if (string.IsNullOrEmpty(sessionName))
            {
                MessageBox.Show("Select a saved session first, or open a PuTTY tab and try again.",
                    "MuPuTTY", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var session = PuTTYSessionManager.GetSessionDetails(sessionName);
            if (session == null || !string.Equals(session.Protocol, "ssh", StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show("The remote file browser requires an SSH-based PuTTY session.",
                    "MuPuTTY", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using (var browser = new RemoteFileBrowserForm(sessionName))
            {
                browser.ShowDialog(this);
            }
        }

        private string ResolveSessionNameForFileBrowser(object sender)
        {
            var menu = sender as ToolStripItem;
            if (menu != null && _sessionMenu.Tag is string)
                return _sessionMenu.Tag as string;

            TreeNode selectedNode = _sessionTree.SelectedNode;
            if (selectedNode != null && selectedNode.Parent != null && selectedNode.ForeColor != Color.Gray)
                return selectedNode.Text;

            return _activeTab != null ? _activeTab.SessionName : null;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            foreach (var tab in _tabs)
            {
                try
                {
                    if (!tab.Process.HasExited)
                        tab.Process.Kill();
                    tab.Process.Dispose();
                }
                catch { }
            }
            _tabs.Clear();
            base.OnFormClosing(e);
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            FocusActivePuTTY();
        }

        private Button CreateWindowButton(SessionTab tab)
        {
            var button = new Button
            {
                Width = 196,
                Height = 38,
                Text = tab.TabName,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(10, 0, 10, 0),
                Margin = new Padding(0, 0, 0, 8),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.White,
                ForeColor = Color.FromArgb(15, 23, 42),
                Font = new Font("Segoe UI", 9f),
                TabStop = false,
                Cursor = Cursors.Hand
            };

            button.FlatAppearance.BorderSize = 1;
            button.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
            button.Click += (s, e) => SwitchTo(tab);
            button.MouseUp += (s, e) =>
            {
                if (e.Button == MouseButtons.Right)
                {
                    _windowMenu.Tag = tab;
                    _windowMenu.Show(button, e.Location);
                }
            };
            return button;
        }

        private void UpdateWindowButtonStyle(SessionTab tab, bool active)
        {
            if (tab.WindowButton == null)
                return;

            tab.WindowButton.BackColor = active ? AccentColor : Color.White;
            tab.WindowButton.ForeColor = active ? Color.White : Color.FromArgb(15, 23, 42);
            tab.WindowButton.FlatAppearance.BorderColor = active
                ? AccentColor
                : Color.FromArgb(203, 213, 225);
        }

        private void OnCloseWindowMenuClick(object sender, EventArgs e)
        {
            var tab = _windowMenu.Tag as SessionTab;
            if (tab != null)
                CloseTab(tab);
        }

        private void OnCloseOtherWindowsMenuClick(object sender, EventArgs e)
        {
            var tab = _windowMenu.Tag as SessionTab;
            if (tab != null)
                CloseOtherTabs(tab);
        }

        private void OnCloseAllWindowsMenuClick(object sender, EventArgs e)
        {
            CloseAllTabs();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.W))
            {
                CloseCurrentTab();
                return true;
            }

            return base.ProcessCmdKey(ref msg, keyData);
        }
    }
}
