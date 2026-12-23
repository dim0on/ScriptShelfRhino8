using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Eto.Drawing;
using Eto.Forms;
using Rhino;
using Rhino.UI;
using ScriptShelfRhino8.Commands;
using ScriptShelfRhino8.Services;

namespace ScriptShelfRhino8.UI
{
    [System.Runtime.InteropServices.Guid("B9ED2EAC-8CC8-4C5A-9E2B-92AFD55E82E8")]
    public sealed class ScriptShelfPanel : Panel
    {
        private readonly TextBox _folderBox;
        private readonly TextBox _searchBox;
        private readonly TextBox _parentLayerBox;
        private readonly Label _statusLabel;
        private readonly Scrollable _scrollable;
        private readonly StackLayout _offsetRowsLayout;
        private readonly List<OffsetStepInput> _offsetStepInputs = new List<OffsetStepInput>();

        private readonly Button _rhinoCamSelectLayersButton;
        private readonly Label _rhinoCamLayerSelectionLabel;
        private readonly CheckBox _rhinoCamIncludeChildrenCheckBox;
        private readonly Label _rhinoCamStatusLabel;
        private readonly TextArea _rhinoCamReportArea;
        private readonly List<RhinoCamLayerListItem> _rhinoCamLayerRows =
            new List<RhinoCamLayerListItem>();
        private readonly HashSet<int> _rhinoCamSelectedLayerIndices =
            new HashSet<int>();
        private Size _rhinoCamLayerDialogClientSize = new Size(900, 620);

        private FileSystemWatcher _watcher;
        private System.Threading.Timer _refreshTimer;
        private List<ScriptEntry> _scripts = new List<ScriptEntry>();
        private string _currentFolder = string.Empty;

        public ScriptShelfPanel()
        {
            _folderBox = new TextBox();
            _searchBox = new TextBox { PlaceholderText = "Поиск по названию, описанию или категории…" };
            _statusLabel = new Label { Text = "Выберите папку со скриптами." };
            _scrollable = new Scrollable
            {
                ExpandContentHeight = false,
                ExpandContentWidth = true
            };
            _offsetRowsLayout = new StackLayout
            {
                Orientation = Orientation.Vertical,
                Spacing = 4,
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };

            _rhinoCamSelectLayersButton = new Button { Text = "Выбрать слои…" };
            _rhinoCamSelectLayersButton.Click += (s, e) => ShowRhinoCamLayerSelector();
            _rhinoCamLayerSelectionLabel = new Label { Text = "Выбрано слоёв: 0" };

            _rhinoCamIncludeChildrenCheckBox = new CheckBox
            {
                Text = "Для каждого слоя включать все дочерние слои",
                Checked = true
            };
            _rhinoCamStatusLabel = new Label
            {
                Text = "Предварительная проверка не изменяет CAM-проект и выделение Rhino."
            };
            _rhinoCamReportArea = new TextArea
            {
                ReadOnly = true,
                Height = 220
            };

            string parentLayer;
            string[] distances;
            string[] layerNames;
            System.Drawing.Color[] layerColors;
            ScriptShelfSettings.LoadOffsetSettings(out parentLayer, out distances, out layerNames, out layerColors);

            _parentLayerBox = new TextBox { Text = parentLayer ?? string.Empty };
            _parentLayerBox.TextChanged += (s, e) => SaveOffsetSettings();

            int rowCount = Math.Min(
                Math.Min(
                    distances != null ? distances.Length : 0,
                    layerNames != null ? layerNames.Length : 0),
                layerColors != null ? layerColors.Length : 0);

            for (int i = 0; i < rowCount; i++)
                _offsetStepInputs.Add(CreateOffsetStep(distances[i], layerNames[i], layerColors[i]));

            if (_offsetStepInputs.Count == 0)
                _offsetStepInputs.Add(CreateOffsetStep("1.0", "Offset_1"));

            BuildUi();

            _refreshTimer = new System.Threading.Timer(
                _ => DispatchRefresh(),
                null,
                System.Threading.Timeout.Infinite,
                System.Threading.Timeout.Infinite);

            _currentFolder = ScriptShelfSettings.LoadFolder();
            _folderBox.Text = _currentFolder;
            ApplyFolder(_currentFolder, false);

            _searchBox.TextChanged += (s, e) => RenderScriptButtons();
        }

        private void BuildUi()
        {
            var scriptsLayout = new DynamicLayout
            {
                Padding = new Padding(8),
                Spacing = new Size(5, 5)
            };

            var browseButton = new Button { Text = "Обзор…" };
            var applyButton = new Button { Text = "Подключить папку" };
            var refreshButton = new Button { Text = "Обновить" };
            var openFolderButton = new Button { Text = "Открыть папку" };
            var isolateBoundaryButton = new Button
            {
                Text = "Изолировать по контуру",
                ToolTip = "Оставить видимыми выбранный замкнутый контур и объекты внутри его проекции или касающиеся границы."
            };

            browseButton.Click += OnBrowseFolder;
            applyButton.Click += (s, e) => ApplyFolder(_folderBox.Text, true);
            refreshButton.Click += (s, e) => RefreshCatalog();
            openFolderButton.Click += (s, e) => OpenCurrentFolder();
            isolateBoundaryButton.Click += (s, e) => RhinoApp.RunScript("_ScriptShelfIsolate", false);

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

            scriptsLayout.AddRow(new Label { Text = "Папка скриптов" });
            scriptsLayout.AddRow(_folderBox);
            scriptsLayout.AddRow(folderButtons);
            scriptsLayout.AddRow(actionButtons);
            scriptsLayout.AddRow(isolateBoundaryButton);
            scriptsLayout.AddRow(new Label { Text = "Фильтр" });
            scriptsLayout.AddRow(_searchBox);
            scriptsLayout.AddRow(_statusLabel);
            scriptsLayout.Add(_scrollable, true, true);

            var tabs = new TabControl();
            tabs.Pages.Add(new TabPage
            {
                Text = "Скрипты",
                Content = scriptsLayout
            });
            tabs.Pages.Add(new TabPage
            {
                Text = "Оффсет",
                Content = BuildOffsetTab()
            });
            tabs.Pages.Add(new TabPage
            {
                Text = "RhinoCAM",
                Content = BuildRhinoCamTab()
            });

            Content = tabs;
        }

        private Control BuildRhinoCamTab()
        {
            var refreshLayersButton = new Button { Text = "Обновить список слоёв" };
            var previewButton = new Button { Text = "Проверить геометрию" };

            refreshLayersButton.Click += (s, e) => RefreshRhinoCamLayerList();
            previewButton.Click += (s, e) => PreviewRhinoCamLayerGeometry();

            var buttons = new StackLayout
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                Items =
                {
                    new StackLayoutItem(refreshLayersButton, true),
                    new StackLayoutItem(previewButton, true)
                }
            };

            var layout = new DynamicLayout
            {
                Padding = new Padding(8),
                Spacing = new Size(5, 5)
            };

#if NET10_0
            layout.AddRow(new Label
            {
                Text = "Сборка Rhino 9 (.NET 10). Автоматизация CAM рассчитана на RhinoCAM 2026 и требует загруженного API."
            });
            var diagnoseCamApiButton = new Button
            {
                Text = "Загрузить и проверить RhinoCAM API",
                ToolTip = "Найти MecSoftCAMNet.dll рядом с загруженным RhinoCAM .rhp, загрузить в .NET-контекст Rhino и проверить методы API без запуска CAM-операций."
            };
            diagnoseCamApiButton.Click += (s, e) =>
                RhinoApp.RunScript("_ScriptShelfRhinoCamDiagnose", false);
            layout.AddRow(diagnoseCamApiButton);

            var lifecycleTestButton = new Button
            {
                Text = "Тест Initialize / Uninitialize",
                ToolTip = "Явно вызвать MecSoftCAM.API.Initialize(), а при успехе гарантированно вызвать Uninitialize(). Нужен открытый Machining Job; операции, геометрия, регенерация и постпроцессинг не затрагиваются."
            };
            lifecycleTestButton.Click += (s, e) =>
                RhinoApp.RunScript("_ScriptShelfRhinoCamApiLifecycleTest", false);
            layout.AddRow(lifecycleTestButton);
#else
            layout.AddRow(new Label
            {
                Text = "Сборка Rhino 8: доступен только анализ геометрии по слоям. Автоматизация через новые методы RhinoCAM API не поддерживается."
            });
#endif

            layout.AddRow(new Label
            {
                Text = "Поиск объектов Rhino по полному пути слоя"
            });
            layout.AddRow(_rhinoCamSelectLayersButton);
            layout.AddRow(_rhinoCamLayerSelectionLabel);
            layout.AddRow(_rhinoCamIncludeChildrenCheckBox);
            layout.AddRow(buttons);
            layout.AddRow(_rhinoCamStatusLabel);
            layout.AddRow(_rhinoCamReportArea);

            RefreshRhinoCamLayerList();

            return new Scrollable
            {
                ExpandContentHeight = false,
                ExpandContentWidth = true,
                Content = layout
            };
        }

        private void RefreshRhinoCamLayerList()
        {
            _rhinoCamLayerRows.Clear();

            RhinoDoc doc = RhinoDoc.ActiveDoc;
            if (doc == null)
            {
                _rhinoCamSelectedLayerIndices.Clear();
                UpdateRhinoCamLayerSelectionLabel();
                _rhinoCamStatusLabel.Text = "Нет активного документа Rhino.";
                _rhinoCamReportArea.Text = string.Empty;
                return;
            }

            // Walk the layer table by index. Count includes deleted/purged slots;
            // Layer.Index == requested index rejects empty stand-in entries.
            var layers = new List<Rhino.DocObjects.Layer>();
            for (int i = 0; i < doc.Layers.Count; i++)
            {
                Rhino.DocObjects.Layer layer = doc.Layers[i];
                if (layer == null || layer.Index != i || layer.IsDeleted)
                    continue;

                if (!string.IsNullOrWhiteSpace(layer.FullPath))
                    layers.Add(layer);
            }

            layers = layers
                .OrderBy(layer => layer.FullPath, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(layer => layer.Index)
                .ToList();

            var duplicatePathCounts = layers
                .GroupBy(layer => layer.FullPath, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);

            foreach (Rhino.DocObjects.Layer layer in layers)
            {
                string displayName = layer.FullPath;
                int duplicateCount;
                if (duplicatePathCounts.TryGetValue(layer.FullPath, out duplicateCount) && duplicateCount > 1)
                    displayName += "  [индекс " + layer.Index.ToString(CultureInfo.InvariantCulture) + "]";

                if (layer.IsReferenceParentLayer)
                    displayName = "[Корень ссылки] " + displayName;
                else if (layer.IsReference)
                    displayName = "[Ссылка] " + displayName;

                if (!IsLayerVisibleInUserInterface(layer))
                    displayName = "[Скрыт в списке слоёв Rhino] " + displayName;

                _rhinoCamLayerRows.Add(new RhinoCamLayerListItem
                {
                    LayerIndex = layer.Index,
                    FullPath = layer.FullPath,
                    DisplayName = displayName
                });
            }

            _rhinoCamSelectedLayerIndices.IntersectWith(
                _rhinoCamLayerRows.Select(layer => layer.LayerIndex));
            UpdateRhinoCamLayerSelectionLabel();

            int referenceCount = layers.Count(layer => layer.IsReference || layer.IsReferenceParentLayer);
            int activeCount = doc.Layers.ActiveCount;
            int tableSlotCount = doc.Layers.Count;
            string countWarning = layers.Count == activeCount
                ? string.Empty
                : string.Format(
                    " ВНИМАНИЕ: обход вернул {0}, ActiveCount сообщает {1}.",
                    layers.Count,
                    activeCount);

            _rhinoCamStatusLabel.Text = string.Format(
                "Документ: {0}. Слоёв найдено: {1}; активных в таблице: {2}; слотов таблицы: {3}; ссылочных: {4}.{5}",
                doc.Name,
                layers.Count,
                activeCount,
                tableSlotCount,
                referenceCount,
                countWarning);

            _rhinoCamReportArea.Text =
                "Список построен прямым обходом LayerTable по индексам. " +
                "Пустые слоты и удалённые записи пропускаются; повторяющиеся FullPath не удаляются.\n" +
                "Метки [Ссылка] и [Корень ссылки] относятся к reference/worksession слоям. " +
                "Метка [Скрыт в списке слоёв Rhino] означает IsVisibleInUserInterface=false.\n\n" +
                "Если количество найденных слоёв отличается от ActiveCount, сообщите оба числа.";
        }

        private void UpdateRhinoCamLayerSelectionLabel()
        {
            _rhinoCamLayerSelectionLabel.Text = string.Format(
                "Выбрано слоёв: {0} из {1}",
                _rhinoCamSelectedLayerIndices.Count.ToString(CultureInfo.InvariantCulture),
                _rhinoCamLayerRows.Count.ToString(CultureInfo.InvariantCulture));
        }

        private void ShowRhinoCamLayerSelector()
        {
            if (_rhinoCamLayerRows.Count == 0)
            {
                _rhinoCamStatusLabel.Text = "В документе не найдено слоёв для выбора.";
                return;
            }

            var grid = new GridView
            {
                AllowMultipleSelection = true,
                AllowEmptySelection = true,
                ShowHeader = false
            };
            grid.Columns.Add(new GridColumn
            {
                DataCell = new TextBoxCell("DisplayName"),
                HeaderText = "Слои",
                Expand = true,
                Resizable = true
            });
            grid.DataStore = _rhinoCamLayerRows.ToList();

            grid.SelectedRows = _rhinoCamLayerRows
                .Select((layer, rowIndex) => new { layer, rowIndex })
                .Where(item => _rhinoCamSelectedLayerIndices.Contains(item.layer.LayerIndex))
                .Select(item => item.rowIndex)
                .ToArray();

            var selectionInfo = new Label();
            Action updateSelectionInfo = () =>
            {
                selectionInfo.Text = "Отмечено слоёв: " +
                    grid.SelectedRows.Count().ToString(CultureInfo.InvariantCulture);
            };
            grid.SelectionChanged += (s, e) => updateSelectionInfo();
            updateSelectionInfo();

            var selectAllButton = new Button { Text = "Выбрать все" };
            var clearSelectionButton = new Button { Text = "Снять выбор" };
            var applyButton = new Button { Text = "Применить" };
            var cancelButton = new Button { Text = "Отмена" };

            selectAllButton.Click += (s, e) =>
            {
                grid.SelectAll();
                updateSelectionInfo();
            };
            clearSelectionButton.Click += (s, e) =>
            {
                grid.UnselectAll();
                updateSelectionInfo();
            };

            bool accepted = false;
            HashSet<int> newSelection = null;

            var dialog = new Dialog
            {
                Title = "Выбор слоёв Rhino для RhinoCAM",
                Resizable = true,
                ClientSize = _rhinoCamLayerDialogClientSize
            };

            applyButton.Click += (s, e) =>
            {
                newSelection = new HashSet<int>(
                    grid.SelectedItems
                        .OfType<RhinoCamLayerListItem>()
                        .Select(layer => layer.LayerIndex));
                accepted = true;
                dialog.Close();
            };
            cancelButton.Click += (s, e) => dialog.Close();

            var selectionButtons = new StackLayout
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                Items =
                {
                    new StackLayoutItem(selectAllButton, false),
                    new StackLayoutItem(clearSelectionButton, false),
                    new StackLayoutItem(selectionInfo, true)
                }
            };
            var dialogButtons = new StackLayout
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                Items =
                {
                    new StackLayoutItem(applyButton, true),
                    new StackLayoutItem(cancelButton, true)
                }
            };

            var dialogLayout = new DynamicLayout
            {
                Padding = new Padding(10),
                Spacing = new Size(5, 5)
            };
            dialogLayout.AddRow(new Label
            {
                Text = "Ctrl+клик — добавить или убрать слой; Shift+клик — выбрать диапазон. " +
                       "Окно можно растягивать за края."
            });
            dialogLayout.Add(grid, true, true);
            dialogLayout.AddRow(selectionButtons);
            dialogLayout.AddRow(dialogButtons);

            dialog.Content = dialogLayout;
            dialog.DefaultButton = applyButton;
            dialog.AbortButton = cancelButton;
            dialog.ShowModal(RhinoEtoApp.MainWindow);
            _rhinoCamLayerDialogClientSize = dialog.ClientSize;

            if (accepted)
            {
                _rhinoCamSelectedLayerIndices.Clear();
                if (newSelection != null)
                    _rhinoCamSelectedLayerIndices.UnionWith(newSelection);

                UpdateRhinoCamLayerSelectionLabel();
            }
        }

        private static bool IsLayerVisibleInUserInterface(Rhino.DocObjects.Layer layer)
        {
            if (layer == null)
                return false;

            // This runtime-only property was added after the earliest Rhino 8 releases.
            // Reflection keeps the plug-in loadable in earlier Rhino 8 builds.
            try
            {
                var property = layer.GetType().GetProperty("IsVisibleInUserInterface");
                if (property == null || property.PropertyType != typeof(bool))
                    return true;

                return (bool)property.GetValue(layer, null);
            }
            catch
            {
                return true;
            }
        }

        private void PreviewRhinoCamLayerGeometry()
        {
            RhinoDoc doc = RhinoDoc.ActiveDoc;
            if (doc == null)
            {
                _rhinoCamStatusLabel.Text = "Нет активного документа Rhino.";
                return;
            }

            List<int> selectedLayerIndices = _rhinoCamSelectedLayerIndices.ToList();

            if (selectedLayerIndices.Count == 0)
            {
                _rhinoCamStatusLabel.Text = "Выберите один или несколько слоёв.";
                return;
            }

            bool includeChildren = _rhinoCamIncludeChildrenCheckBox.Checked == true;

            RhinoCamLayerPreviewResult result =
                RhinoCamLayerGeometryFinder.Preview(doc, selectedLayerIndices, includeChildren);

            if (!result.Success)
            {
                _rhinoCamStatusLabel.Text = "Проверка не выполнена.";
                _rhinoCamReportArea.Text = result.Error ?? "Неизвестная ошибка.";
                return;
            }

            var report = new StringBuilder();
            report.AppendLine("Предварительный просмотр геометрии");
            report.AppendLine("Выбрано исходных слоёв: " + result.RequestedLayerFullPaths.Count);
            report.AppendLine("Исходные слои:");
            foreach (string path in result.RequestedLayerFullPaths)
                report.AppendLine("  " + path);
            report.AppendLine("Режим: " + (includeChildren
                ? "каждый выбранный слой и его дочерние слои"
                : "только выбранные слои"));
            report.AppendLine("Слотов таблицы: " + result.LayerTableSlotCount);
            report.AppendLine("Активных слоёв по таблице: " + result.LayerTableActiveCount);
            report.AppendLine("Слоёв найдено обходом: " + result.EnumeratedLayerCount);
            report.AppendLine("Найдено слоёв в ветке: " + result.MatchingLayerCount);
            report.AppendLine("Найдено объектов: " + result.ObjectCount);
            report.AppendLine("Обычные и потенциально выбираемые: " + result.SelectableObjectCount);
            report.AppendLine("Скрытые или невидимые: " + result.HiddenOrInvisibleObjectCount);
            report.AppendLine("Заблокированные: " + result.LockedObjectCount);
            report.AppendLine();
            report.AppendLine("Совпавшие пути слоёв:");
            foreach (string path in result.MatchingLayerPaths)
                report.AppendLine("  " + path);

            if (result.ObjectSamples.Count > 0)
            {
                report.AppendLine();
                report.AppendLine("Примеры объектов (имя/ID | тип | слой):");
                foreach (string sample in result.ObjectSamples)
                    report.AppendLine("  " + sample);

                if (result.ObjectCount > result.ObjectSamples.Count)
                    report.AppendLine("  … и ещё " + (result.ObjectCount - result.ObjectSamples.Count) + " объектов.");
            }

            report.AppendLine();
            report.AppendLine("Проверка только читает документ Rhino. CAM-операции и текущее выделение не изменялись.");

            _rhinoCamStatusLabel.Text = string.Format(
                "Слоёв выбрано: {0}; слоёв в выборке: {1}; объектов найдено: {2}.",
                result.RequestedLayerFullPaths.Count,
                result.MatchingLayerCount,
                result.ObjectCount);
            _rhinoCamReportArea.Text = report.ToString();
        }

        private Control BuildOffsetTab()
        {
            var offsetInButton = new Button { Text = "Внутрь контура" };
            var offsetOutButton = new Button { Text = "Наружу контура" };
            var addStepButton = new Button { Text = "Добавить шаг" };
            var importButton = new Button { Text = "Вставить из Excel…" };

            offsetInButton.Click += (s, e) => RunOffset(true);
            offsetOutButton.Click += (s, e) => RunOffset(false);
            addStepButton.Click += (s, e) => AddOffsetStep();
            importButton.Click += (s, e) => ImportOffsetSteps();

            var offsetButtons = new StackLayout
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                Items =
                {
                    new StackLayoutItem(offsetInButton, true),
                    new StackLayoutItem(offsetOutButton, true)
                }
            };

            var stepButtons = new StackLayout
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                Items =
                {
                    new StackLayoutItem(addStepButton, true),
                    new StackLayoutItem(importButton, true)
                }
            };

            RenderOffsetRows();

            var layout = new DynamicLayout
            {
                Padding = new Padding(8),
                Spacing = new Size(5, 5)
            };

            layout.AddRow(new Label { Text = "Стандартные оффсеты" });
            layout.AddRow(new Label
            {
                Text = "+ — наружу контура; − — внутрь контура. Направление обхода кривой учитывается автоматически."
            });

            var standardOffsetRow1 = new StackLayout
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Items =
                {
                    new StackLayoutItem(CreateStandardOffsetButton(0.7), true),
                    new StackLayoutItem(CreateStandardOffsetButton(-0.7), true),
                    new StackLayoutItem(CreateStandardOffsetButton(2.75), true)
                }
            };
            var standardOffsetRow2 = new StackLayout
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Items =
                {
                    new StackLayoutItem(CreateStandardOffsetButton(3.75), true),
                    new StackLayoutItem(CreateStandardOffsetButton(11.0), true),
                    new StackLayoutItem(CreateStandardOffsetButton(15.0), true)
                }
            };

            layout.AddRow(standardOffsetRow1);
            layout.AddRow(standardOffsetRow2);
            layout.AddRow(new Label { Text = "Последовательный оффсет замкнутых плоских кривых" });
            layout.AddRow(new Label { Text = "Родительский слой (необязательно; пусто — корень)" });
            layout.AddRow(_parentLayerBox);
            layout.AddRow(new Label { Text = "Шаги оффсета — расстояние и слой для каждого шага" });
            layout.AddRow(_offsetRowsLayout);
            layout.AddRow(stepButtons);
            layout.AddRow(new Label
            {
                Text = "Порядок строк задаёт последовательность построения. Следующий шаг строится от результата предыдущего."
            });
            layout.AddRow(offsetButtons);

            return new Scrollable
            {
                ExpandContentHeight = false,
                ExpandContentWidth = true,
                Content = layout
            };
        }

        private void RenderOffsetRows()
        {
            _offsetRowsLayout.Items.Clear();
            var header = new StackLayout
            {
                Orientation = Orientation.Horizontal,
                Spacing = 4,
                Items =
                {
                    new StackLayoutItem(new Label { Text = "Расстояние", Width = 100 }, false),
                    new StackLayoutItem(new Label { Text = "Имя слоя" }, true),
                    new StackLayoutItem(new Label { Text = "Цвет", Width = 42 }, false),
                    new StackLayoutItem(new Label { Text = "Порядок", Width = 96 }, false)
                }
            };
            _offsetRowsLayout.Items.Add(new StackLayoutItem(header, false));

            for (int i = 0; i < _offsetStepInputs.Count; i++)
            {
                int rowIndex = i;
                OffsetStepInput step = _offsetStepInputs[i];

                // Recreate visual controls from the row model to avoid re-parenting Eto controls.
                var distanceBox = new TextBox
                {
                    Text = step.Distance ?? string.Empty,
                    Width = 100,
                    PlaceholderText = "1.0"
                };
                var layerBox = new TextBox
                {
                    Text = step.LayerName ?? string.Empty,
                    PlaceholderText = "Offset_1"
                };
                distanceBox.TextChanged += (s, e) =>
                {
                    step.Distance = distanceBox.Text;
                    SaveOffsetSettings();
                };
                layerBox.TextChanged += (s, e) =>
                {
                    step.LayerName = layerBox.Text;
                    SaveOffsetSettings();
                };

                var colorButton = new Button
                {
                    Text = "■",
                    Width = 42,
                    BackgroundColor = ToEtoColor(step.LayerColor),
                    ToolTip = "Цвет слоя: " + GetLayerColorText(step.LayerColor)
                };
                colorButton.Click += (s, e) =>
                {
                    System.Drawing.Color selectedColor = step.LayerColor;
                    try
                    {
                        if (TryChooseRhinoLayerColor(ref selectedColor))
                        {
                            step.LayerColor = selectedColor;
                            colorButton.BackgroundColor = ToEtoColor(step.LayerColor);
                            colorButton.ToolTip = "Цвет слоя: " + GetLayerColorText(step.LayerColor);
                            SaveOffsetSettings();
                        }
                    }
                    catch (Exception ex)
                    {
                        RhinoApp.WriteLine("Script Shelf: не удалось открыть выбор цвета слоя: {0}", ex.Message);
                        MessageBox.Show(
                            "Не удалось открыть штатный выбор цвета Rhino.\n" + ex.Message,
                            "Script Shelf — цвет слоя",
                            MessageBoxType.Warning);
                    }
                };

                var upButton = new Button
                {
                    Text = "↑",
                    Width = 28,
                    Enabled = rowIndex > 0,
                    ToolTip = "Переместить шаг вверх"
                };
                var downButton = new Button
                {
                    Text = "↓",
                    Width = 28,
                    Enabled = rowIndex < _offsetStepInputs.Count - 1,
                    ToolTip = "Переместить шаг вниз"
                };
                var removeButton = new Button
                {
                    Text = "×",
                    Width = 28,
                    Enabled = _offsetStepInputs.Count > 1,
                    ToolTip = "Удалить шаг"
                };

                OffsetStepInput capturedStep = step;
                upButton.Click += (s, e) => MoveOffsetStep(capturedStep, -1);
                downButton.Click += (s, e) => MoveOffsetStep(capturedStep, 1);
                removeButton.Click += (s, e) => RemoveOffsetStep(capturedStep);

                var controls = new StackLayout
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 3,
                    Items =
                    {
                        new StackLayoutItem(upButton, false),
                        new StackLayoutItem(downButton, false),
                        new StackLayoutItem(removeButton, false)
                    }
                };
                var row = new StackLayout
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 4,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Items =
                    {
                        new StackLayoutItem(distanceBox, false),
                        new StackLayoutItem(layerBox, true),
                        new StackLayoutItem(colorButton, false),
                        new StackLayoutItem(controls, false)
                    }
                };
                _offsetRowsLayout.Items.Add(new StackLayoutItem(row, false));
            }
        }

        private bool TryChooseRhinoLayerColor(ref System.Drawing.Color selectedColor)
        {
            // Call Rhino's native Color4f picker without binding the Dialogs class at
            // compile time: its obsolete overload set references WinForms IWin32Window.
            Type dialogsType = typeof(RhinoApp).Assembly.GetType("Rhino.UI.Dialogs", false);
            if (dialogsType == null)
                throw new InvalidOperationException("Не найден класс Rhino.UI.Dialogs в RhinoCommon.");

            Type colorType = typeof(Rhino.Display.Color4f);
            Type[] signature =
            {
                typeof(object),
                colorType.MakeByRefType(),
                typeof(bool)
            };

            System.Reflection.MethodInfo picker = dialogsType.GetMethod(
                "ShowColorDialog",
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static,
                null,
                signature,
                null);

            if (picker == null)
                throw new MissingMethodException(
                    "В RhinoCommon не найдена перегрузка ShowColorDialog(object, ref Color4f, bool).");

            object[] arguments =
            {
                this,
                new Rhino.Display.Color4f(selectedColor),
                false
            };

            bool accepted = (bool)picker.Invoke(null, arguments);
            if (accepted)
                selectedColor = ((Rhino.Display.Color4f)arguments[1]).AsSystemColor();

            return accepted;
        }

        private static Eto.Drawing.Color ToEtoColor(System.Drawing.Color color)
        {
            return new Eto.Drawing.Color(
                color.R / 255.0f,
                color.G / 255.0f,
                color.B / 255.0f);
        }

        private static string GetLayerColorText(System.Drawing.Color color)
        {
            return string.Format("#{0:X2}{1:X2}{2:X2}", color.R, color.G, color.B);
        }

        private OffsetStepInput CreateOffsetStep(string distance, string layerName)
        {
            return CreateOffsetStep(distance, layerName, System.Drawing.Color.White);
        }

        private OffsetStepInput CreateOffsetStep(
            string distance,
            string layerName,
            System.Drawing.Color layerColor)
        {
            return new OffsetStepInput
            {
                Distance = distance ?? string.Empty,
                LayerName = layerName ?? string.Empty,
                LayerColor = layerColor
            };
        }

        private void AddOffsetStep()
        {
            int suffix = 1;
            string layerName;
            do
            {
                layerName = "Offset_" + suffix.ToString(CultureInfo.InvariantCulture);
                suffix++;
            }
            while (_offsetStepInputs.Any(x =>
                string.Equals((x.LayerName ?? string.Empty).Trim(), layerName, StringComparison.CurrentCultureIgnoreCase)));

            _offsetStepInputs.Add(CreateOffsetStep("1.0", layerName));
            RenderOffsetRows();
            SaveOffsetSettings();
        }

        private void RemoveOffsetStep(OffsetStepInput step)
        {
            if (_offsetStepInputs.Count <= 1)
                return;

            if (_offsetStepInputs.Remove(step))
            {
                RenderOffsetRows();
                SaveOffsetSettings();
            }
        }

        private void MoveOffsetStep(OffsetStepInput step, int direction)
        {
            int currentIndex = _offsetStepInputs.IndexOf(step);
            int targetIndex = currentIndex + direction;

            if (currentIndex < 0 || targetIndex < 0 || targetIndex >= _offsetStepInputs.Count)
                return;

            _offsetStepInputs.RemoveAt(currentIndex);
            _offsetStepInputs.Insert(targetIndex, step);

            RenderOffsetRows();
            SaveOffsetSettings();
        }

        private void SaveOffsetSettings()
        {
            try
            {
                ScriptShelfSettings.SaveOffsetSettings(
                    _parentLayerBox.Text,
                    _offsetStepInputs.Select(x => x.Distance).ToArray(),
                    _offsetStepInputs.Select(x => x.LayerName).ToArray(),
                    _offsetStepInputs.Select(x => x.LayerColor).ToArray());
            }
            catch (Exception ex)
            {
                RhinoApp.WriteLine("Script Shelf: не удалось сохранить настройки оффсета: {0}", ex.Message);
            }
        }

        private void ImportOffsetSteps()
        {
            var textArea = new TextArea
            {
                Height = 240,
                Text = string.Empty
            };

            var dialog = new Dialog
            {
                Title = "Импорт шагов оффсета из Excel",
                Resizable = true,
                Size = new Size(560, 390)
            };

            bool accepted = false;
            var importButton = new Button { Text = "Импортировать и заменить шаги" };
            var cancelButton = new Button { Text = "Отмена" };

            importButton.Click += (s, e) =>
            {
                accepted = true;
                dialog.Close();
            };
            cancelButton.Click += (s, e) => dialog.Close();

            var buttons = new StackLayout
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                Items =
                {
                    new StackLayoutItem(importButton, true),
                    new StackLayoutItem(cancelButton, true)
                }
            };

            var dialogLayout = new DynamicLayout
            {
                Padding = new Padding(10),
                Spacing = new Size(5, 5)
            };
            dialogLayout.AddRow(new Label
            {
                Text = "Скопируйте из Excel два столбца: расстояние и имя слоя. " +
                       "Вставьте их ниже. Строка заголовков «Расстояние / Слой» допускается."
            });
            dialogLayout.AddRow(textArea);
            dialogLayout.AddRow(buttons);

            dialog.Content = dialogLayout;
            dialog.DefaultButton = importButton;
            dialog.AbortButton = cancelButton;
            dialog.ShowModal(RhinoEtoApp.MainWindow);

            if (!accepted)
                return;

            List<Tuple<string, string>> importedRows;
            string error;
            if (!TryParseExcelRows(textArea.Text, out importedRows, out error))
            {
                MessageBox.Show(
                    error,
                    "Script Shelf — импорт Excel",
                    MessageBoxType.Warning);
                return;
            }

            _offsetStepInputs.Clear();
            foreach (Tuple<string, string> row in importedRows)
                _offsetStepInputs.Add(CreateOffsetStep(row.Item1, row.Item2));

            RenderOffsetRows();
            SaveOffsetSettings();
        }

        private static bool TryParseExcelRows(
            string text,
            out List<Tuple<string, string>> rows,
            out string error)
        {
            rows = new List<Tuple<string, string>>();
            error = string.Empty;

            string normalized = (text ?? string.Empty)
                .Replace("\r\n", "\n")
                .Replace('\r', '\n');

            string[] lines = normalized.Split('\n');
            bool firstNonEmptyLine = true;
            int lineNumber = 0;

            foreach (string line in lines)
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                lineNumber++;
                string[] cells = line.Split('\t');

                if (firstNonEmptyLine)
                {
                    firstNonEmptyLine = false;
                    if (cells.Length >= 2 && IsDistanceHeader(cells[0]) && IsLayerHeader(cells[1]))
                        continue;
                }

                if (cells.Length < 2)
                {
                    error = string.Format(
                        "Строка {0}: не найдены два столбца. Скопируйте из Excel одновременно расстояние и имя слоя.",
                        lineNumber);
                    return false;
                }

                if (cells.Skip(2).Any(x => !string.IsNullOrWhiteSpace(x)))
                {
                    error = string.Format(
                        "Строка {0}: обнаружено больше двух заполненных столбцов. Нужны только расстояние и имя слоя.",
                        lineNumber);
                    return false;
                }

                string distanceText = cells[0].Trim();
                string layerName = cells[1].Trim();

                if (distanceText.Length == 0 || layerName.Length == 0)
                {
                    error = string.Format(
                        "Строка {0}: расстояние и имя слоя должны быть заполнены.",
                        lineNumber);
                    return false;
                }

                double distance;
                if (!TryParseDistance(distanceText, out distance) || distance <= 0.0)
                {
                    error = string.Format(
                        "Строка {0}: некорректное положительное расстояние «{1}».",
                        lineNumber,
                        distanceText);
                    return false;
                }

                rows.Add(Tuple.Create(distanceText, layerName));
            }

            if (rows.Count == 0)
            {
                error = "Не найдено ни одной строки для импорта.";
                return false;
            }

            return true;
        }

        private static bool IsDistanceHeader(string value)
        {
            string text = (value ?? string.Empty).Trim();
            return text.Equals("расстояние", StringComparison.CurrentCultureIgnoreCase) ||
                   text.Equals("distance", StringComparison.CurrentCultureIgnoreCase) ||
                   text.Equals("dist", StringComparison.CurrentCultureIgnoreCase);
        }

        private static bool IsLayerHeader(string value)
        {
            string text = (value ?? string.Empty).Trim();
            return text.Equals("слой", StringComparison.CurrentCultureIgnoreCase) ||
                   text.Equals("имя слоя", StringComparison.CurrentCultureIgnoreCase) ||
                   text.Equals("layer", StringComparison.CurrentCultureIgnoreCase) ||
                   text.Equals("layer name", StringComparison.CurrentCultureIgnoreCase);
        }

        private Button CreateStandardOffsetButton(double signedDistance)
        {
            string sign = signedDistance >= 0.0 ? "+" : "-";
            string value = Math.Abs(signedDistance).ToString("0.##", CultureInfo.InvariantCulture);
            string caption = sign + value;

            var button = new Button
            {
                Text = caption,
                ToolTip = (signedDistance >= 0.0 ? "Наружу контура" : "Внутрь контура") +
                          ". Расстояние: " + value
            };
            button.Click += (s, e) => RunPresetOffset(signedDistance);
            return button;
        }

        private void RunPresetOffset(double signedDistance)
        {
            if (double.IsNaN(signedDistance) || double.IsInfinity(signedDistance) ||
                Math.Abs(signedDistance) <= 0.0)
            {
                RhinoApp.WriteLine("Script Shelf: некорректное стандартное расстояние оффсета.");
                return;
            }

            string parentLayer = (_parentLayerBox.Text ?? string.Empty).Trim();
            if (parentLayer.Contains(";"))
            {
                MessageBox.Show(
                    "В поле родительского слоя укажите один путь. Для вложенности используйте разделитель «::».",
                    "Script Shelf — Offset",
                    MessageBoxType.Warning);
                return;
            }

            bool inward = signedDistance < 0.0;
            double distance = Math.Abs(signedDistance);
            string sign = inward ? "-" : "+";
            string distanceText = distance.ToString("0.##", CultureInfo.InvariantCulture);
            string layerName = "Offset_" + sign + distanceText;

            // Preset actions use a single step and leave the user's editable
            // sequential-offset rows and saved settings unchanged.
            ScriptShelfOffsetCommand.SetPendingOffset(
                new[] { distance },
                inward,
                parentLayer,
                new[] { layerName },
                new[] { System.Drawing.Color.White });

            RhinoApp.RunScript("_ScriptShelfOffset", false);
        }

        private void RunOffset(bool inward)
        {
            if (_offsetStepInputs.Count == 0)
            {
                MessageBox.Show(
                    "Добавьте хотя бы один шаг оффсета.",
                    "Script Shelf — Offset",
                    MessageBoxType.Warning);
                return;
            }

            var distances = new List<double>();
            var layerNames = new List<string>();
            var layerColors = new List<System.Drawing.Color>();

            for (int i = 0; i < _offsetStepInputs.Count; i++)
            {
                OffsetStepInput step = _offsetStepInputs[i];
                string distanceText = (step.Distance ?? string.Empty).Trim();
                double distance;

                if (!TryParseDistance(distanceText, out distance) || distance <= 0.0)
                {
                    MessageBox.Show(
                        string.Format(
                            "Некорректное расстояние в строке {0}: «{1}».\nВведите положительное число.",
                            i + 1,
                            distanceText),
                        "Script Shelf — Offset",
                        MessageBoxType.Warning);
                    return;
                }

                string layerName = (step.LayerName ?? string.Empty).Trim();
                if (layerName.Length == 0)
                {
                    MessageBox.Show(
                        string.Format("Укажите имя слоя для шага {0}.", i + 1),
                        "Script Shelf — Offset",
                        MessageBoxType.Warning);
                    return;
                }

                if (layerName.Contains("::"))
                {
                    MessageBox.Show(
                        string.Format(
                            "В имени слоя шага {0} нельзя использовать разделитель «::».\nДля вложенности используйте поле родительского слоя.",
                            i + 1),
                        "Script Shelf — Offset",
                        MessageBoxType.Warning);
                    return;
                }

                distances.Add(distance);
                layerNames.Add(layerName);
                layerColors.Add(step.LayerColor);
            }

            string parentLayer = (_parentLayerBox.Text ?? string.Empty).Trim();
            if (parentLayer.Contains(";"))
            {
                MessageBox.Show(
                    "В поле родительского слоя укажите один путь. Для вложенности используйте разделитель «::».",
                    "Script Shelf — Offset",
                    MessageBoxType.Warning);
                return;
            }

            SaveOffsetSettings();

            ScriptShelfOffsetCommand.SetPendingOffset(
                distances.ToArray(),
                inward,
                parentLayer,
                layerNames.ToArray(),
                layerColors.ToArray());

            RhinoApp.RunScript("_ScriptShelfOffset", false);
        }

        private static bool TryParseDistance(string text, out double distance)
        {
            bool parsed =
                double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out distance) ||
                double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out distance);

            return parsed &&
                   !double.IsNaN(distance) &&
                   !double.IsInfinity(distance);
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
            var list = new StackLayout
            {
                Orientation = Orientation.Vertical,
                Spacing = 6,
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            string query = (_searchBox.Text ?? string.Empty).Trim();
            IEnumerable<ScriptEntry> visible = _scripts;

            if (query.Length > 0)
                visible = visible.Where(x => Contains(x.Title, query) || Contains(x.Description, query) || Contains(x.Category, query));

            var groups = visible.GroupBy(x => x.Category)
                .OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase)
                .ToList();

            if (groups.Count == 0)
            {
                list.Items.Add(new StackLayoutItem(new Label
                {
                    Text = _scripts.Count == 0
                        ? "В этой папке пока нет Python-скриптов (.py)."
                        : "По запросу ничего не найдено."
                }, false));
            }

            foreach (var group in groups)
            {
                list.Items.Add(new StackLayoutItem(new Label { Text = group.Key }, false));

                List<ScriptEntry> groupScripts = group.ToList();
                for (int i = 0; i < groupScripts.Count; i += 2)
                {
                    var row = new StackLayout
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 5,
                        HorizontalContentAlignment = HorizontalAlignment.Stretch
                    };

                    row.Items.Add(new StackLayoutItem(CreateScriptButton(groupScripts[i]), true));

                    if (i + 1 < groupScripts.Count)
                        row.Items.Add(new StackLayoutItem(CreateScriptButton(groupScripts[i + 1]), true));
                    else
                        row.Items.Add(new StackLayoutItem(new Panel(), true));

                    list.Items.Add(new StackLayoutItem(row, false));
                }
            }

            _scrollable.Content = list;
        }

        private Button CreateScriptButton(ScriptEntry script)
        {
            var runButton = new Button
            {
                Text = script.Title,
                Enabled = script.IsRunnable,
                ToolTip = script.Description + Environment.NewLine + script.Status
            };
            runButton.Click += (s, e) => RunScript(script);
            return runButton;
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

        private sealed class RhinoCamLayerListItem
        {
            public int LayerIndex { get; set; }
            public string FullPath { get; set; }
            public string DisplayName { get; set; }
        }

        private sealed class OffsetStepInput
        {
            public string Distance { get; set; }
            public string LayerName { get; set; }
            public System.Drawing.Color LayerColor { get; set; }
        }
    }
}
