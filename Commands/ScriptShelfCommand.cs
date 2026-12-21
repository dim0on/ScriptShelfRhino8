using Rhino.Commands;
using Rhino.UI;
using ScriptShelfRhino8.UI;

namespace ScriptShelfRhino8.Commands
{
    public sealed class ScriptShelfCommand : Command
    {
        public override string EnglishName => "ScriptShelf";

        protected override Result RunCommand(Rhino.RhinoDoc doc, RunMode mode)
        {
            Panels.OpenPanel(typeof(ScriptShelfPanel));
            return Result.Success;
        }
    }
}
