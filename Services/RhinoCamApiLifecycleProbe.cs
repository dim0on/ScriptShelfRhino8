#if NET10_0
using System;
using System.IO;
using System.Reflection;
using System.Text;

namespace ScriptShelfRhino8.Services
{
    internal sealed class RhinoCamApiLifecycleResult
    {
        public bool Success { get; set; }
        public string Summary { get; set; }
        public string ReportPath { get; set; }
    }

    /// <summary>
    /// Explicit smoke test for the RhinoCAM API lifecycle.
    /// This invokes only API.Initialize() and, after a successful initialization,
    /// API.Uninitialize() in a finally block. It does not create or alter CAM
    /// operations, select geometry, regenerate toolpaths, or postprocess.
    /// Must be called from a Rhino command on the Rhino UI thread.
    /// </summary>
    internal static class RhinoCamApiLifecycleProbe
    {
        public static RhinoCamApiLifecycleResult Run()
        {
            var result = new RhinoCamApiLifecycleResult();
            var report = new StringBuilder();

            report.AppendLine("ScriptShelf - RhinoCAM API lifecycle test");
            report.AppendLine("Generated: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss zzz"));
            report.AppendLine("Target: Rhino 9 / .NET 10");
            report.AppendLine("This test invokes only MecSoftCAM.API.Initialize() and Uninitialize().");
            report.AppendLine("No MOp creation, geometry selection, regeneration, or postprocessing is performed.");
            report.AppendLine();

            RhinoCamApiLoadResult load = RhinoCamApiLoader.TryLoadAndInspect();
            report.AppendLine("ASSEMBLY");
            report.AppendLine("========");
            report.AppendLine("Loaded: " + load.Loaded);
            report.AppendLine("Path: " + (load.AssemblyPath ?? "<not found>"));
            report.AppendLine("Identity: " + (load.AssemblyIdentity ?? "<not loaded>"));
            report.AppendLine("Load context: " + (load.LoadContext ?? "<not loaded>"));

            if (!load.Loaded || load.Assembly == null)
            {
                result.Summary = "MecSoftCAMNet не загружена. Сначала выполни проверку загрузки API.";
                if (!string.IsNullOrWhiteSpace(load.Error))
                    report.AppendLine("LOAD ERROR: " + load.Error);
                return SaveReport(result, report, false);
            }

            Type apiType;
            try
            {
                apiType = load.Assembly.GetType("MecSoftCAM.API", false, false);
            }
            catch (Exception ex)
            {
                report.AppendLine("API type lookup failed: " + ex);
                result.Summary = "Не удалось получить тип MecSoftCAM.API.";
                return SaveReport(result, report, false);
            }

            if (apiType == null)
            {
                report.AppendLine("MecSoftCAM.API type: <not found>");
                result.Summary = "В загруженной сборке не найден тип MecSoftCAM.API.";
                return SaveReport(result, report, false);
            }

            MethodInfo initialize = FindStaticNoArgMethod(apiType, "Initialize");
            MethodInfo uninitialize = FindStaticNoArgMethod(apiType, "Uninitialize");

            report.AppendLine("API type: " + apiType.FullName);
            report.AppendLine("Initialize(): " + (initialize != null ? "found" : "NOT FOUND"));
            report.AppendLine("Uninitialize(): " + (uninitialize != null ? "found" : "NOT FOUND"));

            if (initialize == null || uninitialize == null)
            {
                result.Summary = "Не найдена пара Initialize()/Uninitialize(); тест не запускался.";
                return SaveReport(result, report, false);
            }

            bool initialized = false;
            Exception initializeError = null;
            Exception uninitializeError = null;

            try
            {
                report.AppendLine();
                report.AppendLine("Initialize(): invoking on Rhino command/UI thread...");
                object initializeReturn = initialize.Invoke(null, null);
                initialized = true;
                report.AppendLine("Initialize(): completed successfully.");
                report.AppendLine("Return value: " + FormatReturnValue(initializeReturn));
            }
            catch (Exception ex)
            {
                initializeError = Unwrap(ex);
                report.AppendLine("Initialize(): FAILED");
                report.AppendLine(initializeError.ToString());
            }
            finally
            {
                if (initialized)
                {
                    try
                    {
                        report.AppendLine();
                        report.AppendLine("Uninitialize(): invoking...");
                        object uninitializeReturn = uninitialize.Invoke(null, null);
                        report.AppendLine("Uninitialize(): completed successfully.");
                        report.AppendLine("Return value: " + FormatReturnValue(uninitializeReturn));
                    }
                    catch (Exception ex)
                    {
                        uninitializeError = Unwrap(ex);
                        report.AppendLine("Uninitialize(): FAILED");
                        report.AppendLine(uninitializeError.ToString());
                    }
                }
                else
                {
                    report.AppendLine("Uninitialize(): skipped because Initialize() did not complete successfully.");
                }
            }

            bool success = initialized && uninitializeError == null;
            result.Summary = success
                ? "Initialize()/Uninitialize() выполнены успешно. CAM-операции не изменялись."
                : initializeError != null
                    ? "Ошибка Initialize(): " + initializeError.Message
                    : "Ошибка Uninitialize(): " + (uninitializeError != null ? uninitializeError.Message : "unknown error");

            return SaveReport(result, report, success);
        }

        private static MethodInfo FindStaticNoArgMethod(Type type, string name)
        {
            try
            {
                return type.GetMethods(
                        BindingFlags.Public | BindingFlags.NonPublic |
                        BindingFlags.Static | BindingFlags.FlattenHierarchy)
                    .FirstOrDefaultCompat(method =>
                        string.Equals(method.Name, name, StringComparison.Ordinal) &&
                        method.GetParameters().Length == 0);
            }
            catch
            {
                return null;
            }
        }

        private static Exception Unwrap(Exception exception)
        {
            TargetInvocationException invocation = exception as TargetInvocationException;
            return invocation != null && invocation.InnerException != null
                ? invocation.InnerException
                : exception;
        }

        private static string FormatReturnValue(object value)
        {
            return value == null
                ? "<void/null>"
                : value.GetType().FullName + ": " + Convert.ToString(value);
        }

        private static RhinoCamApiLifecycleResult SaveReport(
            RhinoCamApiLifecycleResult result,
            StringBuilder report,
            bool success)
        {
            try
            {
                string folder = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "ScriptShelfRhino8",
                    "Diagnostics");
                Directory.CreateDirectory(folder);

                string fileName = "RhinoCAM_API_Lifecycle_" +
                                  DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt";
                string path = Path.Combine(folder, fileName);
                File.WriteAllText(path, report.ToString(), new UTF8Encoding(true));
                result.ReportPath = path;
                result.Success = success;
                if (string.IsNullOrWhiteSpace(result.Summary))
                    result.Summary = success ? "API lifecycle test completed." : "API lifecycle test failed.";
                result.Summary += " Отчёт: " + path;
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.Summary = (result.Summary ?? "API lifecycle test failed.") +
                                 " Не удалось сохранить отчёт: " + ex.Message;
            }

            return result;
        }

        private static bool FirstOrDefaultCompat<T>(this IEnumerable<T> items, Func<T, bool> predicate)
        {
            foreach (T item in items)
            {
                if (predicate(item))
                    return true;
            }

            return false;
        }
    }
}
#endif
