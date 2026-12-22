using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
            out string[] layerNames)
        {
            parentLayer = string.Empty;
            distances = new[] { "1.0" };
            layerNames = new[] { "Offset_1" };

            try
            {
                if (!File.Exists(OffsetSettingsFile))
                    return;

                string[] lines = File.ReadAllLines(OffsetSettingsFile, Encoding.UTF8);
                if (lines.Length < 2 || !string.Equals(lines[0], "v1", StringComparison.Ordinal))
                    return;

                parentLayer = Decode(lines[1]);

                var loadedDistances = new List<string>();
                var loadedLayerNames = new List<string>();

                for (int i = 2; i < lines.Length; i++)
                {
                    if (string.IsNullOrWhiteSpace(lines[i]))
                        continue;

                    string[] parts = lines[i].Split('|');
                    if (parts.Length != 2)
                        continue;

                    try
                    {
                        loadedDistances.Add(Decode(parts[0]));
                        loadedLayerNames.Add(Decode(parts[1]));
                    }
                    catch (FormatException)
                    {
                        // Ignore a malformed row and keep the other saved steps.
                    }
                }

                if (loadedDistances.Count > 0 && loadedDistances.Count == loadedLayerNames.Count)
                {
                    distances = loadedDistances.ToArray();
                    layerNames = loadedLayerNames.ToArray();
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
            string[] layerNames)
        {
            var lines = new List<string>
            {
                "v1",
                Encode(parentLayer ?? string.Empty)
            };

            int distanceCount = distances != null ? distances.Length : 0;
            int layerCount = layerNames != null ? layerNames.Length : 0;
            int count = Math.Min(distanceCount, layerCount);

            for (int i = 0; i < count; i++)
            {
                lines.Add(Encode(distances[i] ?? string.Empty) + "|" + Encode(layerNames[i] ?? string.Empty));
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
