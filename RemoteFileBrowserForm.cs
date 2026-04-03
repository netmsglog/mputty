using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.IO;

namespace MuPuTTY
{
    internal class RemoteFileBrowserForm : Form
    {
        private static readonly object DummyNodeTag = new object();

        private readonly string _sessionName;
        private readonly PuTTYSessionInfo _sessionInfo;
        private readonly Dictionary<string, List<RemoteFileEntry>> _directoryCache = new Dictionary<string, List<RemoteFileEntry>>(StringComparer.OrdinalIgnoreCase);

        private ToolStrip _toolStrip;
        private ToolStripButton _refreshButton;
        private ToolStripButton _openButton;
        private ToolStripLabel _pathLabel;
        private SplitContainer _splitContainer;
        private TreeView _directoryTree;
        private ListView _fileList;
        private Label _statusLabel;
        private ContextMenuStrip _entryMenu;
        private ImageList _entryImages;
        private bool _busy;

        public RemoteFileBrowserForm(string sessionName)
        {
            _sessionName = sessionName;
            _sessionInfo = PuTTYSessionManager.GetSessionDetails(sessionName);

            Text = "File Browser - " + sessionName;
            Size = new Size(1100, 720);
            MinimumSize = new Size(820, 520);
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Color.White;

            BuildUi();
            Load += (s, e) => _splitContainer.SplitterDistance = 240;
            Shown += async (s, e) => await SafeExecuteAsync(InitializeAsync);
        }

        private void BuildUi()
        {
            _toolStrip = new ToolStrip
            {
                Dock = DockStyle.Top,
                GripStyle = ToolStripGripStyle.Hidden,
                BackColor = Color.White,
                Padding = new Padding(10, 6, 10, 6),
                RenderMode = ToolStripRenderMode.System
            };

            _refreshButton = new ToolStripButton("Refresh") { DisplayStyle = ToolStripItemDisplayStyle.Text };
            _openButton = new ToolStripButton("Download && Open") { DisplayStyle = ToolStripItemDisplayStyle.Text };
            _pathLabel = new ToolStripLabel("Connecting...");

            _refreshButton.Click += async (s, e) => await SafeExecuteAsync(RefreshCurrentDirectoryAsync);
            _openButton.Click += async (s, e) => await SafeExecuteAsync(OpenSelectedEntryAsync);

            _toolStrip.Items.Add(_refreshButton);
            _toolStrip.Items.Add(new ToolStripSeparator());
            _toolStrip.Items.Add(_openButton);
            _toolStrip.Items.Add(new ToolStripSeparator());
            _toolStrip.Items.Add(_pathLabel);
            Controls.Add(_toolStrip);

            _splitContainer = new SplitContainer
            {
                Dock = DockStyle.Fill,
                SplitterDistance = 240,
                Panel1MinSize = 180,
                FixedPanel = FixedPanel.None
            };

            _directoryTree = new TreeView
            {
                Dock = DockStyle.Fill,
                HideSelection = false,
                FullRowSelect = true,
                BorderStyle = BorderStyle.None,
                Font = new Font("Segoe UI", 9.5f)
            };
            _directoryTree.BeforeExpand += async (s, e) => await SafeExecuteAsync(() => EnsureNodeLoadedAsync(e.Node));
            _directoryTree.AfterSelect += async (s, e) => await SafeExecuteAsync(() => LoadFilesForNodeAsync(e.Node));
            _splitContainer.Panel1.Padding = new Padding(10);
            _splitContainer.Panel1.Controls.Add(_directoryTree);

            _entryImages = new ImageList();
            _entryImages.ColorDepth = ColorDepth.Depth32Bit;
            _entryImages.ImageSize = new Size(16, 16);
            _entryImages.Images.Add("folder", CreateFolderIconBitmap());
            _entryImages.Images.Add("file", CreateFileIconBitmap());

            _fileList = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                HideSelection = false,
                MultiSelect = false,
                BorderStyle = BorderStyle.None,
                Font = new Font("Segoe UI", 9.5f),
                SmallImageList = _entryImages
            };
            _fileList.Columns.Add("Name", 320);
            _fileList.Columns.Add("Type", 100);
            _fileList.Columns.Add("Size", 110);
            _fileList.Columns.Add("Modified", 180);
            _fileList.DoubleClick += async (s, e) => await SafeExecuteAsync(HandleFileListDoubleClickAsync);
            _fileList.MouseUp += OnFileListMouseUp;
            _splitContainer.Panel2.Padding = new Padding(10);
            _splitContainer.Panel2.Controls.Add(_fileList);

            Controls.Add(_splitContainer);

            _entryMenu = new ContextMenuStrip();
            _entryMenu.Items.Add("Download", null, async (s, e) => await SafeExecuteAsync(DownloadSelectedEntryAsync));
            _entryMenu.Items.Add("Download and Open", null, async (s, e) => await SafeExecuteAsync(OpenSelectedEntryAsync));

            _statusLabel = new Label
            {
                Dock = DockStyle.Bottom,
                Height = 26,
                Padding = new Padding(12, 0, 12, 0),
                TextAlign = ContentAlignment.MiddleLeft,
                BackColor = Color.FromArgb(248, 250, 252),
                ForeColor = Color.FromArgb(51, 65, 85),
                Text = BuildConnectionSummary()
            };
            Controls.Add(_statusLabel);
        }

        private string BuildConnectionSummary()
        {
            if (_sessionInfo == null || string.IsNullOrEmpty(_sessionInfo.HostName))
                return "Session: " + _sessionName;

            return string.Format("Session: {0}    Host: {1}:{2}", _sessionName, _sessionInfo.HostName, _sessionInfo.Port);
        }

        private async Task InitializeAsync()
        {
            await RunBusyAsync("Connecting to remote session...", async () =>
            {
                string rootPath = await Task.Run(() => PuTTYSessionManager.GetRemoteWorkingDirectory(_sessionName));
                var rootNode = CreateDirectoryNode(rootPath, rootPath);

                _directoryTree.Nodes.Clear();
                _directoryTree.Nodes.Add(rootNode);
                _directoryTree.SelectedNode = rootNode;

                await EnsureNodeLoadedAsync(rootNode);
                rootNode.Expand();
                await LoadFilesForNodeAsync(rootNode);
            });
        }

        private async Task RefreshCurrentDirectoryAsync()
        {
            TreeNode node = _directoryTree.SelectedNode;
            if (node == null)
                return;

            string path = node.Tag as string;
            if (string.IsNullOrEmpty(path))
                return;

            InvalidateCache(path);
            await EnsureNodeLoadedAsync(node, true);
            await LoadFilesForNodeAsync(node, true);
        }

        private async Task EnsureNodeLoadedAsync(TreeNode node, bool force = false)
        {
            if (node == null)
                return;

            if (!force && !NodeNeedsLoading(node))
                return;

            string path = node.Tag as string;
            if (string.IsNullOrEmpty(path))
                return;

            var entries = await GetDirectoryEntriesAsync(path, force);
            node.Nodes.Clear();

            foreach (var entry in entries)
            {
                if (!entry.IsDirectory)
                    continue;

                node.Nodes.Add(CreateDirectoryNode(entry.Name, entry.FullPath));
            }
        }

        private async Task LoadFilesForNodeAsync(TreeNode node, bool force = false)
        {
            if (node == null)
                return;

            string path = node.Tag as string;
            if (string.IsNullOrEmpty(path))
                return;

            _pathLabel.Text = path;
            var entries = await GetDirectoryEntriesAsync(path, force);

            _fileList.BeginUpdate();
            try
            {
                _fileList.Items.Clear();
                string parentPath = GetParentDirectoryPath(path);
                if (parentPath != null)
                {
                    var upEntry = new RemoteFileEntry
                    {
                        Name = "..",
                        FullPath = parentPath,
                        IsDirectory = true,
                        IsParentLink = true
                    };

                    var upItem = new ListViewItem(upEntry.Name);
                    upItem.ImageKey = "folder";
                    upItem.SubItems.Add("Parent");
                    upItem.SubItems.Add("");
                    upItem.SubItems.Add("");
                    upItem.Tag = upEntry;
                    _fileList.Items.Add(upItem);
                }

                foreach (var entry in entries)
                {
                    var item = new ListViewItem(entry.Name);
                    item.ImageKey = entry.IsDirectory ? "folder" : "file";
                    item.SubItems.Add(entry.IsDirectory ? "Folder" : "File");
                    item.SubItems.Add(entry.IsDirectory ? "" : FormatSize(entry.Size));
                    item.SubItems.Add(entry.Modified ?? "");
                    item.Tag = entry;
                    _fileList.Items.Add(item);
                }
            }
            finally
            {
                _fileList.EndUpdate();
            }

            _statusLabel.Text = string.Format("{0} item(s) in {1}", entries.Count, path);
        }

        private async Task<List<RemoteFileEntry>> GetDirectoryEntriesAsync(string path, bool force = false)
        {
            List<RemoteFileEntry> cached;
            if (!force && _directoryCache.TryGetValue(path, out cached))
                return cached;

            return await RunBusyAsync("Loading " + path + "...", async () =>
            {
                var entries = await Task.Run(() => PuTTYSessionManager.ListRemoteDirectory(_sessionName, path));
                _directoryCache[path] = entries;
                return entries;
            });
        }

        private async Task HandleFileListDoubleClickAsync()
        {
            var entry = GetSelectedEntry();
            if (entry == null)
                return;

            if (entry.IsParentLink)
            {
                await NavigateToPathAsync(entry.FullPath);
                return;
            }

            if (entry.IsDirectory)
            {
                await NavigateToDirectoryAsync(entry);
                return;
            }

            await OpenSelectedEntryAsync();
        }

        private async Task NavigateToDirectoryAsync(RemoteFileEntry directoryEntry)
        {
            await NavigateToPathAsync(directoryEntry.FullPath);
        }

        private async Task NavigateToPathAsync(string targetPath)
        {
            TreeNode currentNode = _directoryTree.SelectedNode;
            if (currentNode == null)
                return;

            await EnsureNodeLoadedAsync(currentNode);

            foreach (TreeNode child in currentNode.Nodes)
            {
                if (string.Equals(child.Tag as string, targetPath, StringComparison.OrdinalIgnoreCase))
                {
                    _directoryTree.SelectedNode = child;
                    child.EnsureVisible();
                    return;
                }
            }

            TreeNode parentNode = currentNode.Parent;
            if (parentNode != null && string.Equals(parentNode.Tag as string, targetPath, StringComparison.OrdinalIgnoreCase))
            {
                _directoryTree.SelectedNode = parentNode;
                parentNode.EnsureVisible();
            }
        }

        private async Task OpenSelectedEntryAsync()
        {
            var entry = GetSelectedEntry();
            if (entry == null)
                return;

            if (entry.IsParentLink)
            {
                await NavigateToPathAsync(entry.FullPath);
                return;
            }

            string localPath = await DownloadEntryAsync(entry);
            ShowDownloadedLocation(localPath);

            Process.Start(new ProcessStartInfo
            {
                FileName = localPath,
                UseShellExecute = true
            });

            _statusLabel.Text = "Opened " + localPath;
        }

        private async Task DownloadSelectedEntryAsync()
        {
            var entry = GetSelectedEntry();
            if (entry == null)
                return;

            if (entry.IsParentLink)
                return;

            string localPath = await DownloadEntryAsync(entry);
            ShowDownloadedLocation(localPath);
        }

        private async Task<string> DownloadEntryAsync(RemoteFileEntry entry)
        {
            string action = entry.IsDirectory ? "Downloading folder " : "Downloading ";
            return await RunBusyAsync(action + entry.Name + "...", async () =>
            {
                return await Task.Run(() => PuTTYSessionManager.DownloadRemoteEntry(_sessionName, entry));
            });
        }

        private void ShowDownloadedLocation(string localPath)
        {
            if (string.IsNullOrEmpty(localPath))
            {
                _statusLabel.Text = "Download completed";
                return;
            }

            OpenInExplorer(localPath);
            _statusLabel.Text = "Downloaded to " + localPath;
        }

        private RemoteFileEntry GetSelectedEntry()
        {
            if (_fileList.SelectedItems.Count == 0)
                return null;

            return _fileList.SelectedItems[0].Tag as RemoteFileEntry;
        }

        private void OnFileListMouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Right)
                return;

            var item = _fileList.GetItemAt(e.X, e.Y);
            if (item == null)
                return;

            item.Selected = true;

            var entry = item.Tag as RemoteFileEntry;
            bool isDirectory = entry != null && entry.IsDirectory;
            bool isParentLink = entry != null && entry.IsParentLink;
            _entryMenu.Items[0].Enabled = !isParentLink;
            _entryMenu.Items[1].Enabled = !isDirectory && !isParentLink;
            _entryMenu.Show(_fileList, e.Location);
        }

        private TreeNode CreateDirectoryNode(string text, string fullPath)
        {
            var node = new TreeNode(text) { Tag = fullPath };
            node.Nodes.Add(new TreeNode("(loading)") { Tag = DummyNodeTag });
            return node;
        }

        private static bool NodeNeedsLoading(TreeNode node)
        {
            return node.Nodes.Count == 1 && ReferenceEquals(node.Nodes[0].Tag, DummyNodeTag);
        }

        private void InvalidateCache(string path)
        {
            var toRemove = new List<string>();
            foreach (var key in _directoryCache.Keys)
            {
                if (string.Equals(key, path, StringComparison.OrdinalIgnoreCase) ||
                    key.StartsWith(path.TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase))
                {
                    toRemove.Add(key);
                }
            }

            foreach (var key in toRemove)
                _directoryCache.Remove(key);
        }

        private async Task RunBusyAsync(string message, Func<Task> action)
        {
            await RunBusyAsync<object>(message, async () =>
            {
                await action();
                return null;
            });
        }

        private async Task<T> RunBusyAsync<T>(string message, Func<Task<T>> action)
        {
            if (_busy)
                return await action();

            _busy = true;
            Cursor = Cursors.WaitCursor;
            UseWaitCursor = true;
            _refreshButton.Enabled = false;
            _openButton.Enabled = false;
            _directoryTree.Enabled = false;
            _fileList.Enabled = false;
            _statusLabel.Text = message;

            try
            {
                return await action();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Remote File Browser", MessageBoxButtons.OK, MessageBoxIcon.Error);
                _statusLabel.Text = "Operation failed";
                throw;
            }
            finally
            {
                _busy = false;
                Cursor = Cursors.Default;
                UseWaitCursor = false;
                _refreshButton.Enabled = true;
                _openButton.Enabled = true;
                _directoryTree.Enabled = true;
                _fileList.Enabled = true;
            }
        }

        private static async Task SafeExecuteAsync(Func<Task> action)
        {
            try
            {
                await action();
            }
            catch
            {
            }
        }

        private static string FormatSize(long? size)
        {
            if (!size.HasValue)
                return "";

            long value = size.Value;
            if (value < 1024)
                return value + " B";
            if (value < 1024 * 1024)
                return (value / 1024d).ToString("0.0") + " KB";
            if (value < 1024 * 1024 * 1024)
                return (value / (1024d * 1024d)).ToString("0.0") + " MB";

            return (value / (1024d * 1024d * 1024d)).ToString("0.0") + " GB";
        }

        private static string GetParentDirectoryPath(string path)
        {
            if (string.IsNullOrEmpty(path) || path == "/")
                return null;

            string normalized = path.TrimEnd('/');
            int slashIndex = normalized.LastIndexOf('/');
            if (slashIndex <= 0)
                return "/";

            return normalized.Substring(0, slashIndex);
        }

        private static void OpenInExplorer(string localPath)
        {
            if (string.IsNullOrEmpty(localPath))
                return;

            string arguments;
            if (File.Exists(localPath) || Directory.Exists(localPath))
                arguments = "/select,\"" + localPath + "\"";
            else
                arguments = "\"" + localPath + "\"";

            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = arguments,
                UseShellExecute = true
            });
        }

        private static Bitmap CreateFolderIconBitmap()
        {
            var bitmap = new Bitmap(16, 16);
            using (var g = Graphics.FromImage(bitmap))
            using (var bodyBrush = new SolidBrush(Color.FromArgb(240, 182, 59)))
            using (var tabBrush = new SolidBrush(Color.FromArgb(247, 208, 106)))
            using (var borderPen = new Pen(Color.FromArgb(173, 125, 32)))
            {
                g.Clear(Color.Transparent);
                g.FillRectangle(tabBrush, 2, 3, 6, 3);
                g.FillRectangle(bodyBrush, 1, 5, 14, 9);
                g.DrawRectangle(borderPen, 1, 5, 13, 8);
                g.DrawLine(borderPen, 2, 3, 8, 3);
            }
            return bitmap;
        }

        private static Bitmap CreateFileIconBitmap()
        {
            var bitmap = new Bitmap(16, 16);
            using (var g = Graphics.FromImage(bitmap))
            using (var pageBrush = new SolidBrush(Color.White))
            using (var accentBrush = new SolidBrush(Color.FromArgb(59, 130, 246)))
            using (var borderPen = new Pen(Color.FromArgb(148, 163, 184)))
            {
                g.Clear(Color.Transparent);
                g.FillRectangle(pageBrush, 3, 1, 9, 13);
                g.DrawRectangle(borderPen, 3, 1, 8, 12);
                g.FillPolygon(accentBrush, new[]
                {
                    new Point(9, 1),
                    new Point(12, 4),
                    new Point(9, 4)
                });
                g.DrawLine(borderPen, 9, 1, 12, 4);
                g.DrawLine(borderPen, 9, 4, 12, 4);
                g.DrawLine(borderPen, 9, 1, 9, 4);
            }
            return bitmap;
        }
    }
}
