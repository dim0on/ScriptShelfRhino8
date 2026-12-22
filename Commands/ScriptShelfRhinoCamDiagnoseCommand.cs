#if NET10_0
using System;
using Rhino;
using Rhino.Commands;
using ScriptShelfRhino8.Services;

namespace ScriptShelfRhino8.Commands
{
    /// <summary>
    /// Read-only RhinoCAM runtime reflection diagnostic.
    /// Available only in the Rhino 9 / .NET 10 build.
    /// </summary>
    public sealed class ScriptShelfRhinoCamDiagnoseCommand : Command
    {
        public override string EnglishName => "ScriptShelfRhinoCamDiagnose";

        protected override Result RunCommand(RhinoDoc doc, RunMode mode)
        {
            try
            {
                RhinoCamDiagnosticResult result = RhinoCamApiDiagnostics.Run();

                RhinoApp.WriteLine("ScriptShelf RhinoCAM diagnostics: " + result.Summary);
                RhinoApp.WriteLine("Report: " + result.OutputPath);

                if (!result.AssemblyFound)
                {
                    RhinoApp.WriteLine(
                        "Запустите RhinoCAM 2026 в этой сессии Rhino 9, откройте Machining Job и повторите команду.");
                }

                return Result.Success;
            }
            catch (Exception ex)
            {
                RhinoApp.WriteLine("ScriptShelf RhinoCAM diagnostics failed: " + ex);
                return Result.Failure;
            }
        }
    }
}
#endif
