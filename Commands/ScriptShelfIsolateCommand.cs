using Rhino;
using Rhino.Commands;
using Rhino.DocObjects;
using Rhino.Geometry;
using Rhino.Input;
using Rhino.Input.Custom;
using ScriptShelfRhino8.Services;

namespace ScriptShelfRhino8.Commands
{
    public sealed class ScriptShelfIsolateCommand : Command
    {
        public override string EnglishName => "ScriptShelfIsolate";

        protected override Result RunCommand(RhinoDoc doc, RunMode mode)
        {
            if (doc == null)
                return Result.Failure;

            using (var getObject = new GetObject())
            {
                getObject.SetCommandPrompt("Выберите один замкнутый плоский контур для изоляции");
                getObject.GeometryFilter = ObjectType.Curve;
                getObject.GroupSelect = false;
                getObject.SubObjectSelect = false;
                getObject.EnableClearObjectsOnEntry(false);
                getObject.EnableUnselectObjectsOnExit(false);
                getObject.DeselectAllBeforePostSelect = false;
                getObject.EnablePreSelect(true, true);
                getObject.EnablePostSelect(true);

                GetResult getResult = getObject.GetMultiple(1, 1);
                if (getResult != GetResult.Object)
                    return getResult == GetResult.Cancel ? Result.Cancel : Result.Failure;

                if (getObject.ObjectCount != 1)
                {
                    RhinoApp.WriteLine("Script Shelf: выберите ровно один замкнутый контур.");
                    return Result.Failure;
                }

                ObjRef objectReference = getObject.Object(0);
                Curve boundary = objectReference != null
                    ? objectReference.Geometry() as Curve
                    : null;

                if (boundary == null || !boundary.IsClosed)
                {
                    RhinoApp.WriteLine("Script Shelf: выбранный объект не является замкнутой кривой.");
                    return Result.Failure;
                }

                BoundaryIsolationResult isolationResult = BoundaryIsolationService.Isolate(
                    doc,
                    objectReference.ObjectId,
                    boundary);

                if (!isolationResult.Success)
                {
                    RhinoApp.WriteLine("Script Shelf: " + isolationResult.Error);
                    return Result.Failure;
                }

                RhinoApp.WriteLine(string.Format(
                    "Script Shelf: оставлено объектов: {0}; скрыто: {1}; заблокированных осталось видимыми: {2}; предупреждений проверки геометрии: {3}; ошибок скрытия: {4}.",
                    isolationResult.IsolatedObjectCount,
                    isolationResult.HiddenObjectCount,
                    isolationResult.LockedObjectsLeftVisibleCount,
                    isolationResult.GeometryCheckWarningCount,
                    isolationResult.FailedHideCount));

                return Result.Success;
            }
        }
    }
}