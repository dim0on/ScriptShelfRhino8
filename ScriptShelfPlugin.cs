using System;
using System.Runtime.InteropServices;
using Rhino;
using Rhino.PlugIns;
using Rhino.UI;
using ScriptShelfRhino8.UI;

namespace ScriptShelfRhino8
{
    [Guid("6B1F8A31-6A0D-43AA-8B1C-5DE5E24C47A1")]
    public sealed class ScriptShelfPlugin : PlugIn
    {
        public static ScriptShelfPlugin Instance { get; private set; }
        private static string _pendingScriptPath;

        public ScriptShelfPlugin()
        {
            Instance = this;
        }

        protected override LoadReturnCode OnLoad(ref string errorMessage)
        {
            try
            {
                Panels.RegisterPanel(this, typeof(ScriptShelfPanel), "Script Shelf", null);
                RhinoApp.WriteLine("Script Shelf loaded. Run the ScriptShelf command to open the panel.");
                return LoadReturnCode.Success;
            }
            catch (Exception ex)
            {
                errorMessage = ex.ToString();
                return LoadReturnCode.ErrorShowDialog;
            }
        }

        public static void SetPendingScript(string path)
        {
            _pendingScriptPath = path;
        }

        public static string TakePendingScript()
        {
            string path = _pendingScriptPath;
            _pendingScriptPath = null;
            return path;
        }
    }
}
