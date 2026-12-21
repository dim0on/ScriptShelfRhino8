using System;
using Rhino;
using Rhino.Commands;
using ScriptShelfRhino8.Services;

namespace ScriptShelfRhino8.Commands
{
    // Internal ScriptRunner: launches the legacy RunPythonScript command.
    [CommandStyle(Style.ScriptRunner | Style.Hidden)]
    public sealed class ScriptShelfRunCommand : Command
    {
        public override string EnglishName => "ScriptShelfRun";

        protected override Result RunCommand(RhinoDoc doc, RunMode mode)
        {
            string path = ScriptShelfPlugin.TakePendingScript();
            if (string.IsNullOrWhiteSpace(path) || !System.IO.File.Exists(path))
            {
                RhinoApp.WriteLine("Script Shelf: the selected script no longer exists.");
                return Result.Failure;
            }

            try
            {
                string macro = ScriptMacroBuilder.BuildIronPython2RunMacro(path);
                bool ran = RhinoApp.RunScript(macro, false);
                return ran ? Result.Success : Result.Failure;
            }
            catch (Exception ex)
            {
                RhinoApp.WriteLine("Script Shelf: could not start script. {0}", ex.Message);
                return Result.Failure;
            }
        }
    }
}
