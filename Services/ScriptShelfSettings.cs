using System;
using System.IO;
using System.Text;

namespace ScriptShelfRhino8.Services
{
    internal static class ScriptShelfSettings
    {
        private static string SettingsFile
        {
            get
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                string folder = Path.Combine(appData, "ScriptShelfRhino8");
                Directory.CreateDirectory(folder);
                return Path.Combine(folder, "scripts-folder.txt");
            }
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
    }
}
