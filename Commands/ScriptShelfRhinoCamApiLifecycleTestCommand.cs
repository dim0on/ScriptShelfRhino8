#if NET10_0
using System;
using Rhino;
using Rhino.Commands;
using ScriptShelfRhino8.Services;

namespace ScriptShelfRhino8.Commands
{
    /// <summary>
    /// Explicitly tests the RhinoCAM API Initialize/Uninitialize lifecycle.
    /// No CAM operations are created or regenerated.
    /// </summary>
    public sealed class ScriptShelfRhinoCamApiLifecycleTestCommand : Command
    {
        public override string EnglishName => "ScriptShelfRhinoCamApiLifecycleTest";

        protected override Result RunCommand(RhinoDoc doc, RunMode mode)
        {
            try
            {
                RhinoCamApiLifecycleResult result = RhinoCamApiLifecycleProbe.Run();
                RhinoApp.WriteLine("ScriptShelf RhinoCAM API lifecycle: " + result.Summary);

                if (!result.Success)
                    return Result.Failure;

                return Result.Success;
            }
            catch (Exception ex)
            {
                RhinoApp.WriteLine("ScriptShelf RhinoCAM API lifecycle test failed: " + ex);
                return Result.Failure;
            }
        }
    }
}
#endif
