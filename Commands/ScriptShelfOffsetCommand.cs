using System;
using System.Collections.Generic;
using System.Linq;
using Eto.Forms;
using Rhino;
using Rhino.Commands;
using Rhino.DocObjects;
using Rhino.Geometry;
using Rhino.Input;
using Rhino.Input.Custom;

namespace ScriptShelfRhino8.Commands
{
    [CommandStyle(Style.ScriptRunner | Style.Hidden)]
    public sealed class ScriptShelfOffsetCommand : Rhino.Commands.Command
    {
        private static readonly object PendingLock = new object();
        private static bool _hasPendingOffset;
        private static double[] _pendingDistances;
        private static bool _pendingInward;
        private static string _pendingParentLayerName;
        private static string[] _pendingLayerNames;
        private static System.Drawing.Color[] _pendingLayerColors;

        public override string EnglishName => "ScriptShelfOffset";

        public static void SetPendingOffset(
            double[] distances,
            bool inward,
            string parentLayerName,
            string[] layerNames,
            System.Drawing.Color[] layerColors)
        {
            lock (PendingLock)
            {
                _pendingDistances = distances != null ? (double[])distances.Clone() : new double[0];
                _pendingInward = inward;
                _pendingParentLayerName = parentLayerName ?? string.Empty;
                _pendingLayerNames = layerNames != null ? (string[])layerNames.Clone() : new string[0];
                _pendingLayerColors = layerColors != null
                    ? (System.Drawing.Color[])layerColors.Clone()
                    : new System.Drawing.Color[0];
                _hasPendingOffset = true;
            }
        }

        private static bool TryTakePendingOffset(
            out double[] distances,
            out bool inward,
            out string parentLayerName,
            out string[] layerNames,
            out System.Drawing.Color[] layerColors)
        {
            lock (PendingLock)
            {
                distances = _pendingDistances != null ? (double[])_pendingDistances.Clone() : new double[0];
                inward = _pendingInward;
                parentLayerName = _pendingParentLayerName ?? string.Empty;
                layerNames = _pendingLayerNames != null ? (string[])_pendingLayerNames.Clone() : new string[0];
                layerColors = _pendingLayerColors != null
                    ? (System.Drawing.Color[])_pendingLayerColors.Clone()
                    : new System.Drawing.Color[0];

                bool available = _hasPendingOffset;
                _hasPendingOffset = false;
                _pendingDistances = null;
                _pendingParentLayerName = null;
                _pendingLayerNames = null;
                _pendingLayerColors = null;
                return available;
            }
        }

        protected override Result RunCommand(RhinoDoc doc, RunMode mode)
        {
            double[] distances;
            bool inward;
            string parentLayerName;
            string[] layerNames;
            System.Drawing.Color[] layerColors;

            if (!TryTakePendingOffset(out distances, out inward, out parentLayerName, out layerNames, out layerColors))
            {
                RhinoApp.WriteLine("Script Shelf: запускайте оффсет кнопками панели Script Shelf.");
                return Result.Failure;
            }

            if (distances == null || distances.Length == 0 ||
                layerNames == null || layerNames.Length != distances.Length ||
                layerColors == null || layerColors.Length != distances.Length)
            {
                MessageBox.Show(
                    "Для каждого шага должны быть указаны расстояние, имя и цвет слоя.",
                    "Script Shelf — Offset",
                    MessageBoxType.Warning);
                return Result.Failure;
            }

            double tolerance = doc.ModelAbsoluteTolerance;
            for (int i = 0; i < distances.Length; i++)
            {
                if (double.IsNaN(distances[i]) || double.IsInfinity(distances[i]) ||
                    distances[i] <= tolerance)
                {
                    MessageBox.Show(
                        string.Format(
                            "Расстояние шага {0} должно быть больше допуска модели ({1}).",
                            i + 1,
                            tolerance),
                        "Script Shelf — Offset",
                        MessageBoxType.Warning);
                    return Result.Failure;
                }

                if (string.IsNullOrWhiteSpace(layerNames[i]) || layerNames[i].Contains("::"))
                {
                    MessageBox.Show(
                        string.Format("Имя слоя для шага {0} пустое или содержит недопустимый разделитель ::.", i + 1),
                        "Script Shelf — Offset",
                        MessageBoxType.Warning);
                    return Result.Failure;
                }
            }

            parentLayerName = (parentLayerName ?? string.Empty).Trim();
            if (parentLayerName.Contains(";"))
            {
                MessageBox.Show(
                    "В поле родительского слоя укажите один путь слоя. Для вложенных слоёв используйте разделитель ::.",
                    "Script Shelf — Offset",
                    MessageBoxType.Warning);
                return Result.Failure;
            }

            var getObject = new GetObject();
            getObject.SetCommandPrompt("Выберите объекты для последовательного оффсета; поддерживаются замкнутые плоские кривые");
            getObject.GeometryFilter = ObjectType.AnyObject;
            getObject.GroupSelect = true;
            getObject.SubObjectSelect = false;
            getObject.EnableClearObjectsOnEntry(false);
            getObject.EnablePreSelect(true, true);
            getObject.EnablePostSelect(true);
            getObject.EnableUnselectObjectsOnExit(false);
            getObject.DeselectAllBeforePostSelect = false;

            GetResult selectionResult = getObject.GetMultiple(1, 0);
            if (selectionResult != GetResult.Object)
                return getObject.CommandResult();

            // Create the optional parent path once. AddPath reuses existing layers and creates missing ancestors.
            if (parentLayerName.Length > 0)
            {
                int parentIndex = doc.Layers.AddPath(parentLayerName);
                if (parentIndex < 0)
                {
                    MessageBox.Show(
                        "Не удалось создать или найти родительский слой:\n" + parentLayerName,
                        "Script Shelf — Offset",
                        MessageBoxType.Warning);
                    return Result.Failure;
                }
            }

            int sourceCount = getObject.ObjectCount;
            int createdCount = 0;
            var createdIds = new List<Guid>();
            var warnings = new List<string>();
            int[] layerIndices = Enumerable.Repeat(-1, distances.Length).ToArray();

            for (int i = 0; i < sourceCount; i++)
            {
                ObjRef objectRef = getObject.Object(i);
                RhinoObject sourceObject = objectRef != null ? objectRef.Object() : null;
                string label = GetObjectLabel(sourceObject);

                if (sourceObject == null)
                {
                    warnings.Add(label + ": не удалось получить объект.");
                    continue;
                }

                Curve sourceCurve = objectRef.Curve();
                if (sourceCurve == null)
                {
                    warnings.Add(label + ": объект не является кривой.");
                    continue;
                }

                if (!sourceCurve.IsValid)
                {
                    warnings.Add(label + ": кривая некорректна.");
                    continue;
                }

                if (!sourceCurve.IsClosed)
                {
                    warnings.Add(label + ": контур не замкнут.");
                    continue;
                }

                // Every next step offsets the result(s) of the previous step, not the original source.
                var currentCurves = new List<Curve> { sourceCurve.DuplicateCurve() };

                for (int step = 0; step < distances.Length; step++)
                {
                    var nextCurves = new List<Curve>();

                    foreach (Curve inputCurve in currentCurves)
                    {
                        if (inputCurve == null || !inputCurve.IsValid || !inputCurve.IsClosed)
                        {
                            warnings.Add(label + ", шаг " + (step + 1) + ": входной контур некорректен или разомкнут; ветка пропущена.");
                            continue;
                        }

                        Plane plane;
                        if (!inputCurve.TryGetPlane(out plane, tolerance))
                        {
                            warnings.Add(label + ", шаг " + (step + 1) + ": контур перестал быть плоским; ветка пропущена.");
                            continue;
                        }

                        CurveOrientation orientation = inputCurve.ClosedCurveOrientation(plane);
                        if (orientation == CurveOrientation.Undefined)
                        {
                            warnings.Add(label + ", шаг " + (step + 1) + ": невозможно определить внутреннюю сторону; ветка пропущена.");
                            continue;
                        }

                        // Keep the corrected RhinoCommon sign convention: inward/outward must match the button label.
                        bool counterClockwise = orientation == CurveOrientation.CounterClockwise;
                        double signedDistance = inward
                            ? (counterClockwise ? -distances[step] : distances[step])
                            : (counterClockwise ? distances[step] : -distances[step]);

                        Curve[] rawOffsets;
                        try
                        {
                            rawOffsets = inputCurve.Offset(
                                plane,
                                signedDistance,
                                tolerance,
                                CurveOffsetCornerStyle.Sharp);
                        }
                        catch (Exception ex)
                        {
                            warnings.Add(label + ", шаг " + (step + 1) + ": ошибка построения оффсета — " + ex.Message);
                            continue;
                        }

                        if (rawOffsets == null || rawOffsets.Length == 0)
                        {
                            warnings.Add(label + ", шаг " + (step + 1) + ": оффсет на этом расстоянии построить невозможно.");
                            continue;
                        }

                        Curve[] joinedOffsets = Curve.JoinCurves(rawOffsets, tolerance);
                        Curve[] candidates = joinedOffsets != null && joinedOffsets.Length > 0
                            ? joinedOffsets
                            : rawOffsets;

                        if (candidates.Any(c => c == null || !c.IsValid || !c.IsClosed))
                        {
                            warnings.Add(label + ", шаг " + (step + 1) + ": результат получился разомкнутым или некорректным; ветка пропущена.");
                            continue;
                        }

                        // Create the destination layer only when there is geometry to put on it.
                        if (layerIndices[step] < 0)
                        {
                            string layerPath = parentLayerName.Length == 0
                                ? layerNames[step]
                                : parentLayerName + "::" + layerNames[step];

                            int targetLayerIndex = doc.Layers.AddPath(layerPath, layerColors[step]);
                            if (targetLayerIndex < 0)
                            {
                                warnings.Add(label + ", шаг " + (step + 1) + ": не удалось создать слой " + layerPath + ".");
                                continue;
                            }

                            // AddPath sets colors for new layers. Explicitly update an existing
                            // destination layer so it matches the selected color in the panel.
                            Layer targetLayer = doc.Layers[targetLayerIndex];
                            if (targetLayer != null && targetLayer.Color != layerColors[step])
                            {
                                targetLayer.Color = layerColors[step];
                                if (!doc.Layers.Modify(targetLayer, targetLayerIndex, true))
                                {
                                    warnings.Add(label + ", шаг " + (step + 1) +
                                        ": слой создан, но изменить его цвет не удалось.");
                                }
                            }

                            layerIndices[step] = targetLayerIndex;
                        }

                        var idsForBranch = new List<Guid>();
                        bool addFailed = false;
                        string addError = string.Empty;

                        foreach (Curve offsetCurve in candidates)
                        {
                            try
                            {
                                ObjectAttributes attributes = sourceObject.Attributes.Duplicate();
                                attributes.LayerIndex = layerIndices[step];

                                Guid newId = doc.Objects.AddCurve(offsetCurve, attributes);
                                if (newId == Guid.Empty)
                                {
                                    addFailed = true;
                                    addError = "Rhino не смог добавить кривую в документ.";
                                    break;
                                }

                                idsForBranch.Add(newId);
                            }
                            catch (Exception ex)
                            {
                                addFailed = true;
                                addError = ex.Message;
                                break;
                            }
                        }

                        if (addFailed)
                        {
                            foreach (Guid id in idsForBranch)
                                doc.Objects.Delete(id, true);

                            warnings.Add(label + ", шаг " + (step + 1) + ": " + addError);
                            continue;
                        }

                        createdIds.AddRange(idsForBranch);
                        createdCount += idsForBranch.Count;
                        nextCurves.AddRange(candidates);
                    }

                    currentCurves = nextCurves;
                    if (currentCurves.Count == 0)
                        break;
                }
            }

            if (createdIds.Count > 0)
            {
                doc.Objects.UnselectAll();
                foreach (Guid id in createdIds)
                    doc.Objects.Select(id, true);

                doc.Views.Redraw();
            }

            string direction = inward ? "внутрь" : "наружу";
            string summary = string.Format(
                "Последовательный оффсет {0} завершён. Выбрано объектов: {1}. Шагов задано: {2}. Создано кривых: {3}. Предупреждений: {4}.",
                direction,
                sourceCount,
                distances.Length,
                createdCount,
                warnings.Count);

            RhinoApp.WriteLine(summary);

            if (warnings.Count > 0)
            {
                const int maxDetails = 15;
                string details = string.Join(System.Environment.NewLine, warnings.Take(maxDetails));
                if (warnings.Count > maxDetails)
                    details += System.Environment.NewLine + string.Format(
                        "…и ещё {0} предупреждений. Подробности выведены в командную строку Rhino.",
                        warnings.Count - maxDetails);

                foreach (string warning in warnings)
                    RhinoApp.WriteLine("Script Shelf: " + warning);

                MessageBox.Show(
                    summary + System.Environment.NewLine + System.Environment.NewLine + details,
                    "Script Shelf — предупреждения оффсета",
                    MessageBoxType.Warning);
            }
            else
            {
                RhinoApp.WriteLine("Слои результатов: " + string.Join("; ", layerNames.Select(name =>
                    parentLayerName.Length == 0 ? name : parentLayerName + "::" + name)));
            }

            return createdCount > 0 ? Result.Success : Result.Nothing;
        }

        private static string GetObjectLabel(RhinoObject rhinoObject)
        {
            if (rhinoObject == null)
                return "Объект";

            string name = rhinoObject.Attributes != null ? rhinoObject.Attributes.Name : null;
            if (!string.IsNullOrWhiteSpace(name))
                return name;

            string id = rhinoObject.Id.ToString("N");
            return "Объект " + id.Substring(0, Math.Min(8, id.Length));
        }
    }
}