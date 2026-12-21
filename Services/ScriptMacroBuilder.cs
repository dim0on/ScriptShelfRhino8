using System.IO;

namespace ScriptShelfRhino8.Services
{
    internal static class ScriptMacroBuilder
    {
        /// <summary>
        /// Rhino 8's legacy RunPythonScript command uses IronPython 2.7 by default.
        /// Python 3-marked scripts are filtered out by ScriptCatalog.
        /// </summary>
        public static string BuildIronPython2RunMacro(string scriptPath)
        {
            string fullPath = Path.GetFullPath(scriptPath);
            string quotedPath = fullPath.Replace("\"", "\\\"");
            return "_-RunPythonScript \"" + quotedPath + "\"";
        }
    }
}
