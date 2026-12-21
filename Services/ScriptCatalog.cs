using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ScriptShelfRhino8.Services
{
    internal static class ScriptCatalog
    {
        private const int MetadataLineLimit = 40;

        public static List<ScriptEntry> Scan(string rootFolder)
        {
            var results = new List<ScriptEntry>();
            if (string.IsNullOrWhiteSpace(rootFolder) || !Directory.Exists(rootFolder))
                return results;

            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(rootFolder, "*", SearchOption.AllDirectories).ToArray();
            }
            catch
            {
                return results;
            }

            foreach (string file in files)
            {
                if (!Path.GetExtension(file).Equals(".py", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (IsInsideIgnoredFolder(file, rootFolder))
                    continue;

                try
                {
                    results.Add(ReadEntry(file, rootFolder));
                }
                catch
                {
                    // A locked or unreadable file must not prevent the rest of the library from loading.
                }
            }

            return results
                .OrderBy(x => x.Category, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(x => x.Title, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        private static ScriptEntry ReadEntry(string file, string rootFolder)
        {
            string[] lines = File.ReadLines(file).Take(MetadataLineLimit).ToArray();
            string firstLine = lines.Length > 0 ? lines[0].TrimStart('\uFEFF').Trim() : string.Empty;
            bool python3 = firstLine.StartsWith("#! python 3", StringComparison.OrdinalIgnoreCase) ||
                           firstLine.StartsWith("#!python 3", StringComparison.OrdinalIgnoreCase);

            string title = Path.GetFileNameWithoutExtension(file);
            string description = "Скрипт IronPython 2.7";
            string category = GetRelativeCategory(file, rootFolder);

            foreach (string rawLine in lines)
            {
                string line = rawLine.Trim();
                if (!line.StartsWith("#", StringComparison.Ordinal))
                    continue;

                string metadata = line.Substring(1).Trim();
                if (TryReadMetadata(metadata, "@title:", out string value)) title = value;
                else if (TryReadMetadata(metadata, "@description:", out value)) description = value;
                else if (TryReadMetadata(metadata, "@category:", out value)) category = value;
            }

            return new ScriptEntry
            {
                FullPath = Path.GetFullPath(file),
                Title = title,
                Description = description,
                Category = string.IsNullOrWhiteSpace(category) ? "Общие" : category,
                IsRunnable = !python3,
                Status = python3 ? "Python 3 отключён — требуется IronPython 2.7" : "IronPython 2.7 (RunPythonScript)"
            };
        }

        private static bool TryReadMetadata(string line, string key, out string value)
        {
            value = null;
            if (!line.StartsWith(key, StringComparison.OrdinalIgnoreCase))
                return false;
            value = line.Substring(key.Length).Trim();
            return value.Length > 0;
        }

        private static string GetRelativeCategory(string file, string rootFolder)
        {
            string parent = Path.GetDirectoryName(file);
            if (string.IsNullOrEmpty(parent)) return "Общие";

            string root = Path.GetFullPath(rootFolder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string fullParent = Path.GetFullPath(parent).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (fullParent.Equals(root, StringComparison.OrdinalIgnoreCase)) return "Общие";

            string relative = fullParent.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return relative.Replace(Path.DirectorySeparatorChar, '›').Replace(Path.AltDirectorySeparatorChar, '›');
        }

        private static bool IsInsideIgnoredFolder(string file, string rootFolder)
        {
            string root = Path.GetFullPath(rootFolder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string relative = Path.GetFullPath(file).Substring(root.Length);
            string[] parts = relative.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);

            return parts.Any(p =>
                p.Equals(".git", StringComparison.OrdinalIgnoreCase) ||
                p.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
                p.Equals("obj", StringComparison.OrdinalIgnoreCase) ||
                p.Equals("__pycache__", StringComparison.OrdinalIgnoreCase));
        }
    }
}
