using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Eto.Drawing;
using Eto.Forms;
using Rhino;
using Rhino.UI;
using ScriptShelfRhino8.Services;

namespace ScriptShelfRhino8.UI
{
    [System.Runtime.InteropServices.Guid("B9ED2EAC-8CC8-4C5A-9E2B-92AFD55E82E8")]
    public sealed class ScriptShelfPanel : Panel
    {
        private readonly TextBox _folderBox;
        private readonly TextBox _searchBox;
        private readonly Label _statusLabel;
        private readonly Scrollable _scrollable;
        private FileSystemWatcher _watcher;
        private System.Threading.Timer _refreshTimer;
        private List<ScriptEntry> _scripts = new List<ScriptEntry>();
        private string _currentFolder = string.Empty;

        public ScriptShelfPanel()
        {
            _folderBox = new TextBox();
            _searchBox = new TextBox { PlaceholderText = "Поиск по названию, описанию или категории…" };
            _statusLabel = new Label { Text = "Выберите папку со скриптами." };
            _scrollable = new Scrollable();

            BuildUi();
            _refreshTimer = new System.Threading.Timer(_ => DispatchRefresh(), null, System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite);

            _currentFolder = ScriptShelfSettings.LoadFolder();
            _folderBox.Text = _currentFolder;
            ApplyFolder(_currentFolder, false);

            _searchBox.TextChanged += (s, e) => RenderScriptButtons();
        }

        private void BuildUi()
        {
            var browseButton = new Button { Text = "Обзор…" };
            var applyButton = new Button { Text = "Подключить папку" };
            var refreshButton = new Button { Text = "Обновить" };
            var openFolderButton = new Button { Text = "Открыть папку" };

            browseButton.Click += OnBrowseFolder;
            applyButton.Click += (s, e) => ApplyFolder(_folderBox.Text, true);
            refreshButton.Click += (s, e) => RefreshCatalog();
            openFolderButton.Click += (s, e) => OpenCurrentFolder();

            var folderButtons = new StackLayout
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                Items =
                {
                    new StackLayoutItem(browseButton, true),
                    new StackLayoutItem(applyButton, true)
                }
            };

            var actionButtons = new StackLayout
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                Items =
                {
                    new StackLayoutItem(refreshButton, true),
                    new StackLayoutItem(openFolderButton, true)
                }
            };

            var layout = new DynamicLayout
            {
                Padding = new Padding(8),
                Spacing = new Size(5, 5)
            };
            layout.AddRow(new Label { Text = "Папка скриптов" });
            layout.AddRow(_folderBox);
            layout.AddRow(folderButtons);
            layout.AddRow(actionButtons);
            layout.AddRow(new Label { Text = "Фильтр" });
            layout.AddRow(_searchBox);
            layout.AddRow(_statusLabel);
            layout.Add(_scrollable, true, true);
            Content = layout;
        }

        private void OnBrowseFolder(object sender, EventArgs e)
        {
            using (var dialog = new SelectFolderDialog { Title = "Выберите папку со скриптами" })
            {
                if (Directory.Exists(_folderBox.Text))
                    dialog.Directory = _folderBox.Text;

                if (dialog.ShowDialog(RhinoEtoApp.MainWindow) == DialogResult.Ok)
                    _folderBox.Text = dialog.Directory;
            }
        }

        private void ApplyFolder(string folder, bool persist)
        {
            string normalized = string.IsNullOrWhiteSpace(folder) ? string.Empty : folder.Trim().Trim('"');
            if (normalized.Length > 0 && !Directory.Exists(normalized))
            {
                MessageBox.Show("Указанная папка не существует:\n" + normalized, "Script Shelf", MessageBoxType.Warning);
                return;
            }

            _currentFolder = normalized;
            _folderBox.Text = normalized;

            if (persist)
            {
                try { ScriptShelfSettings.SaveFolder(normalized); }
                catch (Exception ex) { RhinoApp.WriteLine("Script Shelf: не удалось сохранить настройки: {0}", ex.Message); }
            }

            ConfigureWatcher();
            RefreshCatalog();
        }

        private void ConfigureWatcher()
        {
            try
            {
                if (_watcher != null)
                {
                    _watcher.EnableRaisingEvents = false;
                    _watcher.Dispose();
                    _watcher = null;
                }

                if (string.IsNullOrWhiteSpace(_currentFolder) || !Directory.Exists(_currentFolder))
                    return;

                _watcher = new FileSystemWatcher(_currentFolder)
                {
                    IncludeSubdirectories = true,
                    Filter = "*",
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size
                };
                _watcher.Created += OnWatchedChange;
                _watcher.Changed += OnWatchedChange;
                _watcher.Deleted += OnWatchedChange;
                _watcher.Renamed += OnWatchedRename;
                _watcher.Error += OnWatcherError;
                _watcher.EnableRaisingEvents = true;
            }
            catch (Exception ex)
            {
                _statusLabel.Text = "Автообновление недоступно: " + ex.Message;
            }
        }

        private void OnWatchedChange(object sender, FileSystemEventArgs e) => ScheduleRefresh();
        private void OnWatchedRename(object sender, RenamedEventArgs e) => ScheduleRefresh();
        private void OnWatcherError(object sender, ErrorEventArgs e) => ScheduleRefresh();

        private void ScheduleRefresh()
        {
            try { _refreshTimer?.Change(500, System.Threading.Timeout.Infinite); }
            catch { }
        }

        private void DispatchRefresh()
        {
            try
            {
                Application.Instance.AsyncInvoke(() =>
                {
                    if (!string.IsNullOrWhiteSpace(_currentFolder))
                        RefreshCatalog();
                });
            }
            catch { }
        }

        private void RefreshCatalog()
        {
            _scripts = ScriptCatalog.Scan(_currentFolder);
            int runnable = _scripts.Count(x => x.IsRunnable);
            int disabled = _scripts.Count - runnable;

            if (string.IsNullOrWhiteSpace(_currentFolder))
                _statusLabel.Text = "Папка не выбрана.";
            else if (!Directory.Exists(_currentFolder))
                _statusLabel.Text = "Папка недоступна.";
            else
                _statusLabel.Text = string.Format("Найдено: {0} · Доступно: {1} · Отключено: {2}", _scripts.Count, runnable, disabled);

            RenderScriptButtons();
        }

        private void RenderScriptButtons()
        {
            var list = new DynamicLayout { Spacing = new Size(3, 3) };
            string query = (_searchBox.Text ?? string.Empty).Trim();
            IEnumerable<ScriptEntry> visible = _scripts;

            if (query.Length > 0)
                visible = visible.Where(x => Contains(x.Title, query) || Contains(x.Description, query) || Contains(x.Category, query));

            var groups = visible.GroupBy(x => x.Category)
                .OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase)
                .ToList();

            if (groups.Count == 0)
            {
                list.AddRow(new Label
                {
                    Text = _scripts.Count == 0
                        ? "В этой папке пока нет Python-скриптов (.py)."
                        : "По запросу ничего не найдено."
                });
            }

            foreach (var group in groups)
            {
                list.AddRow(new Label { Text = group.Key });
                foreach (ScriptEntry script in group)
                {
                    var runButton = new Button
                    {
                        Text = script.Title,
                        Enabled = script.IsRunnable,
                        ToolTip = script.Description + Environment.NewLine + script.Status
                    };
                    runButton.Click += (s, e) => RunScript(script);
                    list.AddRow(runButton);
                }
            }

            _scrollable.Content = list;
        }

        private static bool Contains(string source, string value)
        {
            return !string.IsNullOrEmpty(source) &&
                   source.IndexOf(value, StringComparison.CurrentCultureIgnoreCase) >= 0;
        }

        private void RunScript(ScriptEntry script)
        {
            if (!script.IsRunnable)
            {
                MessageBox.Show(script.Status, "Script Shelf", MessageBoxType.Warning);
                return;
            }

            if (!File.Exists(script.FullPath))
            {
                RefreshCatalog();
                return;
            }

            // Files are never executed during scan; only an explicit button click runs the selected script.
            ScriptShelfPlugin.SetPendingScript(script.FullPath);
            RhinoApp.RunScript("_ScriptShelfRun", false);
        }

        private void OpenCurrentFolder()
        {
            if (!Directory.Exists(_currentFolder))
                return;

            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = _currentFolder,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Script Shelf", MessageBoxType.Error);
            }
        }
    }
}
