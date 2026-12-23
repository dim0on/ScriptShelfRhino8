using System;
using System.Collections.Generic;
using System.Linq;
using Rhino;
using Rhino.DocObjects;
using Rhino.Geometry;
using Rhino.Geometry.Intersect;

namespace ScriptShelfRhino8.Services
{
    internal sealed class BoundaryIsolationResult
    {
        public bool Success { get; set; }
        public string Error { get; set; }
        public int IsolatedObjectCount { get; set; }
        public int HiddenObjectCount { get; set; }
        public int LockedObjectsLeftVisibleCount { get; set; }
        public int GeometryCheckWarningCount { get; set; }
        public int FailedHideCount { get; set; }
    }

    /// <summary>
    /// Keeps the selected boundary and objects whose projected geometry lies inside
    /// or touches the boundary. All other visible, normal objects are hidden.
    /// </summary>
    internal static class BoundaryIsolationService
    {
        private const int CurveSampleCount = 32;
        private const int BoundarySampleCount = 64;

        public static BoundaryIsolationResult Isolate(
            RhinoDoc doc,
            Guid boundaryObjectId,
            Curve boundary)
        {
            var result = new BoundaryIsolationResult();

            if (doc == null)
            {
                result.Error = "Нет активного документа Rhino.";
                return result;
            }

            if (boundary == null || !boundary.IsValid || !boundary.IsClosed)
            {
                result.Error = "Нужен корректный замкнутый контур.";
                return result;
            }

            double tolerance = doc.ModelAbsoluteTolerance;
            if (tolerance <= 0.0 || double.IsNaN(tolerance) || double.IsInfinity(tolerance))
                tolerance = 0.001;

            Plane boundaryPlane;
            if (!boundary.TryGetPlane(out boundaryPlane, tolerance))
            {
                result.Error = "Контур должен быть плоским. Неплоские замкнутые кривые не поддерживаются.";
                return result;
            }

            var layersByPath = BuildLayerPathIndex(doc);
            var settings = new ObjectEnumeratorSettings
            {
                ActiveObjects = true,
                NormalObjects = true,
                LockedObjects = true,
                HiddenObjects = true,
                ReferenceObjects = false,
                IncludeLights = false,
                IncludeGrips = false
            };

            // Classify every object before changing document visibility. This prevents
            // a geometry exception late in the scan from leaving a half-isolated model.
            var objectsToHide = new List<RhinoObject>();
            List<RhinoObject> candidates = doc.Objects.GetObjectList(settings).ToList();

            foreach (RhinoObject rhinoObject in candidates)
            {
                if (rhinoObject == null ||
                    rhinoObject.IsDeleted ||
                    rhinoObject.IsReference ||
                    rhinoObject.Id == boundaryObjectId ||
                    rhinoObject.IsHidden)
                {
                    continue;
                }

                if (!IsEffectivelyVisible(doc, rhinoObject.Attributes.LayerIndex, layersByPath))
                    continue;

                bool belongsToRegion;
                try
                {
                    belongsToRegion = GeometryTouchesOrInside(
                        rhinoObject.Geometry,
                        boundary,
                        boundaryPlane,
                        tolerance);
                }
                catch
                {
                    // Unknown geometry must be retained rather than hidden by mistake.
                    belongsToRegion = true;
                    result.GeometryCheckWarningCount++;
                }

                if (rhinoObject.IsLocked)
                {
                    result.LockedObjectsLeftVisibleCount++;
                    if (belongsToRegion)
                        result.IsolatedObjectCount++;

                    // Rhino's ObjectTable.Hide only hides normal objects. Do not change
                    // lock state automatically because it would not be restored by Show.
                    continue;
                }

                if (belongsToRegion)
                    result.IsolatedObjectCount++;
                else
                    objectsToHide.Add(rhinoObject);
            }

            foreach (RhinoObject rhinoObject in objectsToHide)
            {
                try
                {
                    if (doc.Objects.Hide(rhinoObject, true))
                        result.HiddenObjectCount++;
                    else
                        result.FailedHideCount++;
                }
                catch
                {
                    result.FailedHideCount++;
                }
            }

            // The selected contour is always part of the isolated set.
            result.IsolatedObjectCount++;
            doc.Views.Redraw();
            result.Success = true;
            return result;
        }

        private static Dictionary<string, Layer> BuildLayerPathIndex(RhinoDoc doc)
        {
            var layersByPath = new Dictionary<string, Layer>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < doc.Layers.Count; i++)
            {
                Layer layer = doc.Layers[i];
                if (layer == null || layer.Index != i || layer.IsDeleted ||
                    string.IsNullOrWhiteSpace(layer.FullPath))
                {
                    continue;
                }

                if (!layersByPath.ContainsKey(layer.FullPath))
                    layersByPath.Add(layer.FullPath, layer);
            }

            return layersByPath;
        }

        private static bool IsEffectivelyVisible(
            RhinoDoc doc,
            int layerIndex,
            IDictionary<string, Layer> layersByPath)
        {
            if (layerIndex < 0 || layerIndex >= doc.Layers.Count)
                return true;

            Layer layer = doc.Layers[layerIndex];
            if (layer == null || layer.Index != layerIndex || layer.IsDeleted)
                return true;

            string[] segments = layer.FullPath.Split(
                new[] { "::" },
                StringSplitOptions.None);

            string currentPath = string.Empty;
            bool visible = true;

            foreach (string segment in segments)
            {
                currentPath = currentPath.Length == 0
                    ? segment
                    : currentPath + "::" + segment;

                Layer ancestor;
                if (layersByPath.TryGetValue(currentPath, out ancestor))
                    visible = visible && ancestor.IsVisible;
            }

            return visible;
        }

        private static bool GeometryTouchesOrInside(
            GeometryBase geometry,
            Curve boundary,
            Plane boundaryPlane,
            double tolerance)
        {
            if (geometry == null)
                return false;

            var point = geometry as Rhino.Geometry.Point;
            if (point != null)
                return IsPointInsideOrOn(boundary, point.Location, boundaryPlane, tolerance);

            var curve = geometry as Curve;
            if (curve != null)
            {
                if (ProjectedCurveTouchesOrInside(curve, boundary, boundaryPlane, tolerance))
                    return true;

                return BoundingBoxOverlapsRegion(geometry, boundary, boundaryPlane, tolerance);
            }

            var brep = geometry as Brep;
            if (brep != null)
            {
                foreach (BrepEdge edge in brep.Edges)
                {
                    if (ProjectedCurveTouchesOrInside(edge, boundary, boundaryPlane, tolerance))
                        return true;
                }

                return BoundingBoxOverlapsRegion(geometry, boundary, boundaryPlane, tolerance);
            }

            var extrusion = geometry as Extrusion;
            if (extrusion != null)
            {
                Brep extrusionBrep = extrusion.ToBrep();
                if (extrusionBrep != null)
                {
                    foreach (BrepEdge edge in extrusionBrep.Edges)
                    {
                        if (ProjectedCurveTouchesOrInside(edge, boundary, boundaryPlane, tolerance))
                            return true;
                    }
                }

                return BoundingBoxOverlapsRegion(geometry, boundary, boundaryPlane, tolerance);
            }

            var mesh = geometry as Mesh;
            if (mesh != null)
            {
                for (int i = 0; i < mesh.Vertices.Count; i++)
                {
                    var vertex = mesh.Vertices[i];
                    var vertexPoint = new Point3d(vertex.X, vertex.Y, vertex.Z);
                    if (IsPointInsideOrOn(boundary, vertexPoint, boundaryPlane, tolerance))
                        return true;
                }

                for (int i = 0; i < mesh.TopologyEdges.Count; i++)
                {
                    Line edgeLine = mesh.TopologyEdges.EdgeLine(i);
                    if (edgeLine.IsValid &&
                        ProjectedLineTouchesOrInside(edgeLine, boundary, boundaryPlane, tolerance))
                    {
                        return true;
                    }
                }

                return BoundingBoxOverlapsRegion(geometry, boundary, boundaryPlane, tolerance);
            }

            return BoundingBoxOverlapsRegion(geometry, boundary, boundaryPlane, tolerance);
        }

        private static bool ProjectedCurveTouchesOrInside(
            Curve source,
            Curve boundary,
            Plane boundaryPlane,
            double tolerance)
        {
            if (source == null)
                return false;

            Curve projected = Curve.ProjectToPlane(source, boundaryPlane);
            if (projected == null || !projected.IsValid)
                return false;

            CurveIntersections intersections = Intersection.CurveCurve(
                boundary,
                projected,
                tolerance,
                tolerance);

            if (intersections != null && intersections.Count > 0)
                return true;

            double[] parameters = projected.DivideByCount(CurveSampleCount, true);
            if (parameters == null || parameters.Length == 0)
                return IsPointInsideOrOn(
                    boundary,
                    projected.PointAt(projected.Domain.Mid),
                    boundaryPlane,
                    tolerance);

            foreach (double parameter in parameters)
            {
                if (IsPointInsideOrOn(
                    boundary,
                    projected.PointAt(parameter),
                    boundaryPlane,
                    tolerance))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool ProjectedLineTouchesOrInside(
            Line source,
            Curve boundary,
            Plane boundaryPlane,
            double tolerance)
        {
            Transform projection = Transform.PlanarProjection(boundaryPlane);
            Point3d from = source.From;
            Point3d to = source.To;
            from.Transform(projection);
            to.Transform(projection);

            if (IsPointInsideOrOn(boundary, from, boundaryPlane, tolerance) ||
                IsPointInsideOrOn(boundary, to, boundaryPlane, tolerance))
            {
                return true;
            }

            var projectedLine = new LineCurve(from, to);
            CurveIntersections intersections = Intersection.CurveCurve(
                boundary,
                projectedLine,
                tolerance,
                tolerance);

            return intersections != null && intersections.Count > 0;
        }

        private static bool IsPointInsideOrOn(
            Curve boundary,
            Point3d point,
            Plane boundaryPlane,
            double tolerance)
        {
            PointContainment containment = boundary.Contains(point, boundaryPlane, tolerance);
            return containment == PointContainment.Inside ||
                   containment == PointContainment.Coincident;
        }

        private static bool BoundingBoxOverlapsRegion(
            GeometryBase geometry,
            Curve boundary,
            Plane boundaryPlane,
            double tolerance)
        {
            BoundingBox box = geometry.GetBoundingBox(boundaryPlane);
            if (!box.IsValid)
                return false;

            double minX = box.Min.X;
            double minY = box.Min.Y;
            double maxX = box.Max.X;
            double maxY = box.Max.Y;

            Point3d p0 = boundaryPlane.PointAt(minX, minY, 0.0);
            Point3d p1 = boundaryPlane.PointAt(maxX, minY, 0.0);
            Point3d p2 = boundaryPlane.PointAt(maxX, maxY, 0.0);
            Point3d p3 = boundaryPlane.PointAt(minX, maxY, 0.0);

            if (IsPointInsideOrOn(boundary, p0, boundaryPlane, tolerance) ||
                IsPointInsideOrOn(boundary, p1, boundaryPlane, tolerance) ||
                IsPointInsideOrOn(boundary, p2, boundaryPlane, tolerance) ||
                IsPointInsideOrOn(boundary, p3, boundaryPlane, tolerance) ||
                IsPointInsideOrOn(boundary, boundaryPlane.PointAt(
                    (minX + maxX) * 0.5,
                    (minY + maxY) * 0.5,
                    0.0), boundaryPlane, tolerance))
            {
                return true;
            }

            var rectangleEdges = new[]
            {
                new LineCurve(p0, p1),
                new LineCurve(p1, p2),
                new LineCurve(p2, p3),
                new LineCurve(p3, p0)
            };

            foreach (LineCurve rectangleEdge in rectangleEdges)
            {
                CurveIntersections intersections = Intersection.CurveCurve(
                    boundary,
                    rectangleEdge,
                    tolerance,
                    tolerance);

                if (intersections != null && intersections.Count > 0)
                    return true;
            }

            // Also catches the case where the contour is completely inside a large
            // object's projected bounding box and therefore does not cross its edges.
            Transform worldToPlane = Transform.PlaneToPlane(boundaryPlane, Plane.WorldXY);
            double[] boundaryParameters = boundary.DivideByCount(BoundarySampleCount, true);
            if (boundaryParameters != null)
            {
                foreach (double parameter in boundaryParameters)
                {
                    Point3d localPoint = boundary.PointAt(parameter);
                    localPoint.Transform(worldToPlane);

                    if (localPoint.X >= minX - tolerance &&
                        localPoint.X <= maxX + tolerance &&
                        localPoint.Y >= minY - tolerance &&
                        localPoint.Y <= maxY + tolerance)
                    {
                        return true;
                    }
                }
            }

            return false;
        }
    }
}