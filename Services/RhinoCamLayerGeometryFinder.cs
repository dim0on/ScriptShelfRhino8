using System;
using System.Collections.Generic;
using System.Linq;
using Rhino;
using Rhino.DocObjects;

namespace ScriptShelfRhino8.Services
{
    internal sealed class RhinoCamLayerPreviewResult
    {
        public bool Success { get; set; }
        public string Error { get; set; }
        public bool IncludeChildLayers { get; set; }
        public List<string> RequestedLayerFullPaths { get; } = new List<string>();
        public int LayerTableSlotCount { get; set; }
        public int LayerTableActiveCount { get; set; }
        public int EnumeratedLayerCount { get; set; }
        public int MatchingLayerCount { get; set; }
        public int ObjectCount { get; set; }
        public int SelectableObjectCount { get; set; }
        public int HiddenOrInvisibleObjectCount { get; set; }
        public int LockedObjectCount { get; set; }
        public List<string> MatchingLayerPaths { get; } = new List<string>();
        public List<string> ObjectSamples { get; } = new List<string>();
    }

    /// <summary>
    /// Read-only layer-based geometry preview. This service does not change Rhino selection
    /// and does not call the RhinoCAM SDK.
    /// </summary>
    internal static class RhinoCamLayerGeometryFinder
    {
        private const string LayerPathSeparator = "::";
        private const int MaxSampleCount = 15;

        public static RhinoCamLayerPreviewResult Preview(
            RhinoDoc doc,
            IEnumerable<int> targetLayerIndices,
            bool includeChildLayers)
        {
            var result = new RhinoCamLayerPreviewResult
            {
                IncludeChildLayers = includeChildLayers
            };

            if (doc == null)
            {
                result.Error = "Нет активного документа Rhino.";
                return result;
            }

            result.LayerTableSlotCount = doc.Layers.Count;
            result.LayerTableActiveCount = doc.Layers.ActiveCount;

            // LayerTable.Count includes deleted/purged slots. The index equality check
            // rejects the default-layer stand-in returned for an empty slot.
            var allLayers = new List<Layer>();
            for (int i = 0; i < doc.Layers.Count; i++)
            {
                Layer layer = doc.Layers[i];
                if (layer == null || layer.Index != i || layer.IsDeleted)
                    continue;

                if (!string.IsNullOrWhiteSpace(layer.FullPath))
                    allLayers.Add(layer);
            }

            result.EnumeratedLayerCount = allLayers.Count;

            var requestedIndices = new HashSet<int>(
                targetLayerIndices ?? Enumerable.Empty<int>());

            if (requestedIndices.Count == 0)
            {
                result.Error = "Не выбраны слои для предварительного просмотра.";
                return result;
            }

            var requestedLayers = allLayers
                .Where(layer => requestedIndices.Contains(layer.Index))
                .OrderBy(layer => layer.FullPath, StringComparer.OrdinalIgnoreCase)
                .ThenBy(layer => layer.Index)
                .ToList();

            if (requestedLayers.Count != requestedIndices.Count)
            {
                var missingIndices = requestedIndices
                    .Except(requestedLayers.Select(layer => layer.Index))
                    .OrderBy(index => index);

                result.Error =
                    "Некоторые выбранные слои больше не существуют (индексы: " +
                    string.Join(", ", missingIndices) +
                    "). Обновите список слоёв.";
                return result;
            }

            result.RequestedLayerFullPaths.AddRange(requestedLayers.Select(layer =>
                string.Format("{0} [индекс {1}]", layer.FullPath, layer.Index)));

            // Each document layer is included once, even when both a parent layer
            // and one or more of its descendants are selected.
            var matchingLayers = allLayers
                .Where(layer =>
                    requestedIndices.Contains(layer.Index) ||
                    (includeChildLayers && requestedLayers.Any(root =>
                        layer.FullPath.StartsWith(
                            root.FullPath + LayerPathSeparator,
                            StringComparison.OrdinalIgnoreCase))))
                .OrderBy(layer => layer.FullPath, StringComparer.OrdinalIgnoreCase)
                .ThenBy(layer => layer.Index)
                .ToList();

            var matchingLayerIndices = new HashSet<int>(
                matchingLayers.Select(layer => layer.Index));

            result.MatchingLayerCount = matchingLayers.Count;
            result.MatchingLayerPaths.AddRange(matchingLayers.Select(layer =>
                string.Format("{0} [индекс {1}]", layer.FullPath, layer.Index)));

            var layersByPath = allLayers
                .GroupBy(layer => layer.FullPath, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(
                    group => group.Key,
                    group => group.First(),
                    StringComparer.OrdinalIgnoreCase);

            var layerStates = matchingLayers.ToDictionary(
                layer => layer.Index,
                layer => GetEffectiveLayerState(layer.FullPath, layersByPath));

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

            foreach (RhinoObject rhinoObject in doc.Objects.GetObjectList(settings))
            {
                if (rhinoObject == null || rhinoObject.IsDeleted || rhinoObject.IsReference)
                    continue;

                int layerIndex = rhinoObject.Attributes.LayerIndex;
                if (!matchingLayerIndices.Contains(layerIndex))
                    continue;

                LayerState layerState;
                if (!layerStates.TryGetValue(layerIndex, out layerState))
                    continue;

                result.ObjectCount++;

                bool effectivelyHidden = rhinoObject.IsHidden || !layerState.Visible;
                bool effectivelyLocked = rhinoObject.IsLocked || layerState.Locked;

                if (effectivelyHidden)
                    result.HiddenOrInvisibleObjectCount++;
                else if (effectivelyLocked)
                    result.LockedObjectCount++;
                else if (rhinoObject.IsNormal)
                    result.SelectableObjectCount++;

                if (result.ObjectSamples.Count < MaxSampleCount)
                {
                    string objectName = rhinoObject.Attributes != null
                        ? rhinoObject.Attributes.Name
                        : null;

                    if (string.IsNullOrWhiteSpace(objectName))
                        objectName = rhinoObject.Id.ToString("N");

                    Layer objectLayer = doc.Layers[layerIndex];
                    string objectLayerPath = objectLayer != null ? objectLayer.FullPath : "(слой не найден)";

                    result.ObjectSamples.Add(string.Format(
                        "{0} | {1} | {2}",
                        objectName,
                        rhinoObject.ObjectType,
                        objectLayerPath));
                }
            }

            result.Success = true;
            return result;
        }

        private static LayerState GetEffectiveLayerState(
            string fullPath,
            IDictionary<string, Layer> layersByPath)
        {
            bool visible = true;
            bool locked = false;
            string currentPath = string.Empty;

            string[] segments = fullPath.Split(
                new[] { LayerPathSeparator },
                StringSplitOptions.None);

            foreach (string segment in segments)
            {
                currentPath = currentPath.Length == 0
                    ? segment
                    : currentPath + LayerPathSeparator + segment;

                Layer ancestor;
                if (layersByPath.TryGetValue(currentPath, out ancestor))
                {
                    visible = visible && ancestor.IsVisible;
                    locked = locked || ancestor.IsLocked;
                }
            }

            return new LayerState(visible, locked);
        }

        private struct LayerState
        {
            public readonly bool Visible;
            public readonly bool Locked;

            public LayerState(bool visible, bool locked)
            {
                Visible = visible;
                Locked = locked;
            }
        }
    }
}
