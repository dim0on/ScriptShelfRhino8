using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace ScriptShelfRhino8.Services
{
    internal static class ScriptShelfSettings
    {
        private static string SettingsFolder
        {
            get
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                string folder = Path.Combine(appData, "ScriptShelfRhino8");
                Directory.CreateDirectory(folder);
                return folder;
            }
        }

        private static string SettingsFile
        {
            get { return Path.Combine(SettingsFolder, "scripts-folder.txt"); }
        }

        private static string OffsetSettingsFile
        {
            get { return Path.Combine(SettingsFolder, "offset-settings.txt"); }
        }

        public static string LoadFolder()
        {
            try
            {
                if (File.Exists(SettingsFile))
                    return File.ReadAllText(SettingsFile, Encoding.UTF8).Trim();
            }
            catch
            {
                // Settings are optional; the panel remains usable without them.
            }
            return string.Empty;
        }

        public static void SaveFolder(string path)
        {
            File.WriteAllText(SettingsFile, path ?? string.Empty, Encoding.UTF8);
        }

        public static void LoadOffsetSettings(
            out string parentLayer,
            out string[] distances,
            out string[] layerNames,
            out System.Drawing.Color[] layerColors)
        {
            parentLayer = string.Empty;
            distances = new[] { "1.0" };
            layerNames = new[] { "Offset_1" };
            layerColors = new[] { System.Drawing.Color.White };

            try
            {
                if (!File.Exists(OffsetSettingsFile))
                    return;

                string[] lines = File.ReadAllLines(OffsetSettingsFile, Encoding.UTF8);
                if (lines.Length < 2)
                    return;

                bool version1 = string.Equals(lines[0], "v1", StringComparison.Ordinal);
                bool version2 = string.Equals(lines[0], "v2", StringComparison.Ordinal);
                if (!version1 && !version2)
                    return;

                parentLayer = Decode(lines[1]);

                var loadedDistances = new List<string>();
                var loadedLayerNames = new List<string>();
                var loadedLayerColors = new List<System.Drawing.Color>();

                for (int i = 2; i < lines.Length; i++)
                {
                    if (string.IsNullOrWhiteSpace(lines[i]))
                        continue;

                    string[] parts = lines[i].Split('|');
                    if ((version1 && parts.Length != 2) || (version2 && parts.Length != 3))
                        continue;

                    try
                    {
                        string distance = Decode(parts[0]);
                        string layerName = Decode(parts[1]);
                        System.Drawing.Color color = System.Drawing.Color.White;

                        if (version2)
                        {
                            int argb;
                            if (!int.TryParse(parts[2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out argb))
                                continue;

                            color = System.Drawing.Color.FromArgb(argb);
                        }

                        loadedDistances.Add(distance);
                        loadedLayerNames.Add(layerName);
                        loadedLayerColors.Add(color);
                    }
                    catch (FormatException)
                    {
                        // Ignore a malformed row and keep the other saved steps.
                    }
                }

                if (loadedDistances.Count > 0 &&
                    loadedDistances.Count == loadedLayerNames.Count &&
                    loadedDistances.Count == loadedLayerColors.Count)
                {
                    distances = loadedDistances.ToArray();
                    layerNames = loadedLayerNames.ToArray();
                    layerColors = loadedLayerColors.ToArray();
                }
            }
            catch
            {
                // A damaged or inaccessible settings file must not prevent the panel from opening.
            }
        }

        public static void SaveOffsetSettings(
            string parentLayer,
            string[] distances,
            string[] layerNames,
            System.Drawing.Color[] layerColors)
        {
            var lines = new List<string>
            {
                "v2",
                Encode(parentLayer ?? string.Empty)
            };

            int distanceCount = distances != null ? distances.Length : 0;
            int layerCount = layerNames != null ? layerNames.Length : 0;
            int colorCount = layerColors != null ? layerColors.Length : 0;
            int count = Math.Min(Math.Min(distanceCount, layerCount), colorCount);

            for (int i = 0; i < count; i++)
            {
                lines.Add(
                    Encode(distances[i] ?? string.Empty) + "|" +
                    Encode(layerNames[i] ?? string.Empty) + "|" +
                    layerColors[i].ToArgb().ToString("X8", CultureInfo.InvariantCulture));
            }

            File.WriteAllLines(OffsetSettingsFile, lines, Encoding.UTF8);
        }

        private static string Encode(string value)
        {
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(value ?? string.Empty));
        }

        private static string Decode(string value)
        {
            return Encoding.UTF8.GetString(Convert.FromBase64String(value ?? string.Empty));
        }
    }
}
