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
                        "MecSoftCAMNet не подключена. В отчёте проверьте раздел MANAGED API ASSEMBLY LOAD и строку LOAD ERROR.");
                    RhinoApp.WriteLine(
                        "Загрузчик не запускал Initialize(), не создавал MOp и не изменял CAM-проект.");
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
