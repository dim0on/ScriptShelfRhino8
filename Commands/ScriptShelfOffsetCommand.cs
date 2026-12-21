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
        private static double _pendingDistance;
        private static bool _pendingInward;

        public override string EnglishName => "ScriptShelfOffset";

        public static void SetPendingOffset(double distance, bool inward)
        {
            lock (PendingLock)
            {
                _pendingDistance = distance;
                _pendingInward = inward;
                _hasPendingOffset = true;
            }
        }

        private static bool TryTakePendingOffset(out double distance, out bool inward)
        {
            lock (PendingLock)
            {
                distance = _pendingDistance;
                inward = _pendingInward;
                bool available = _hasPendingOffset;
                _hasPendingOffset = false;
                return available;
            }
        }

        protected override Result RunCommand(RhinoDoc doc, RunMode mode)
        {
            double distance;
            bool inward;

            if (!TryTakePendingOffset(out distance, out inward))
            {
                RhinoApp.WriteLine("Script Shelf: запускайте оффсет кнопками панели Script Shelf.");
                return Result.Failure;
            }

            if (double.IsNaN(distance) || double.IsInfinity(distance) || distance <= doc.ModelAbsoluteTolerance)
            {
                MessageBox.Show(
                    "Расстояние должно быть больше допуска модели.",
                    "Script Shelf — Offset",
                    MessageBoxType.Warning);
                return Result.Failure;
            }

            var getObject = new GetObject();
            getObject.SetCommandPrompt("Выберите объекты для оффсета; поддерживаются замкнутые плоские кривые");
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

            double tolerance = doc.ModelAbsoluteTolerance;
            int sourceCount = getObject.ObjectCount;
            int createdCount = 0;
            var createdIds = new List<Guid>();
            var warnings = new List<string>();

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

                Curve curve = objectRef.Curve();
                if (curve == null)
                {
                    warnings.Add(label + ": объект не является кривой.");
                    continue;
                }

                if (!curve.IsValid)
                {
                    warnings.Add(label + ": кривая некорректна.");
                    continue;
                }

                if (!curve.IsClosed)
                {
                    warnings.Add(label + ": контур не замкнут.");
                    continue;
                }

                Plane plane;
                if (!curve.TryGetPlane(out plane, tolerance))
                {
                    warnings.Add(label + ": контур не является плоским.");
                    continue;
                }

                CurveOrientation orientation = curve.ClosedCurveOrientation(plane);
                if (orientation == CurveOrientation.Undefined)
                {
                    warnings.Add(label + ": невозможно определить внутреннюю сторону (возможны самопересечения).");
                    continue;
                }

                // RhinoCommon's signed-distance convention for this overload is opposite
                // to the intuitive left-side assumption used in the original implementation.
                // Invert the sign so the requested inside/outside direction is respected.
                bool counterClockwise = orientation == CurveOrientation.CounterClockwise;
                double signedDistance = inward
                    ? (counterClockwise ? -distance : distance)
                    : (counterClockwise ? distance : -distance);

                Curve[] rawOffsets;
                try
                {
                    rawOffsets = curve.Offset(
                        plane,
                        signedDistance,
                        tolerance,
                        CurveOffsetCornerStyle.Sharp);
                }
                catch (Exception ex)
                {
                    warnings.Add(label + ": ошибка при построении оффсета — " + ex.Message);
                    continue;
                }

                if (rawOffsets == null || rawOffsets.Length == 0)
                {
                    warnings.Add(label + ": оффсет на этом расстоянии построить невозможно.");
                    continue;
                }

                Curve[] joinedOffsets = Curve.JoinCurves(rawOffsets, tolerance);
                Curve[] candidates = joinedOffsets != null && joinedOffsets.Length > 0
                    ? joinedOffsets
                    : rawOffsets;

                if (candidates.Any(c => c == null || !c.IsValid || !c.IsClosed))
                {
                    warnings.Add(label + ": результат оффсета получился разомкнутым или некорректным; этот контур пропущен.");
                    continue;
                }

                var idsForSource = new List<Guid>();
                bool addFailed = false;

                foreach (Curve offsetCurve in candidates)
                {
                    ObjectAttributes attributes = sourceObject.Attributes.Duplicate();
                    Guid newId = doc.Objects.AddCurve(offsetCurve, attributes);

                    if (newId == Guid.Empty)
                    {
                        addFailed = true;
                        break;
                    }

                    idsForSource.Add(newId);
                }

                if (addFailed)
                {
                    foreach (Guid id in idsForSource)
                        doc.Objects.Delete(id, true);

                    warnings.Add(label + ": Rhino не смог добавить результат в документ.");
                    continue;
                }

                createdIds.AddRange(idsForSource);
                createdCount += idsForSource.Count;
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
                "Оффсет {0} завершён. Выбрано объектов: {1}. Создано кривых: {2}. Пропущено: {3}.",
                direction,
                sourceCount,
                createdCount,
                warnings.Count);

            RhinoApp.WriteLine(summary);

            if (warnings.Count > 0)
            {
                const int maxDetails = 15;
                string details = string.Join(System.Environment.NewLine, warnings.Take(maxDetails));
                if (warnings.Count > maxDetails)
                    details += System.Environment.NewLine + string.Format("…и ещё {0} предупреждений. Подробности выведены в командную строку Rhino.", warnings.Count - maxDetails);

                foreach (string warning in warnings)
                    RhinoApp.WriteLine("Script Shelf: " + warning);

                MessageBox.Show(
                    summary + System.Environment.NewLine + System.Environment.NewLine + details,
                    "Script Shelf — предупреждения оффсета",
                    MessageBoxType.Warning);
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