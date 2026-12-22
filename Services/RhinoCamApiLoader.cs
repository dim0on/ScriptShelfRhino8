#if NET10_0
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;

namespace ScriptShelfRhino8.Services
{
    internal sealed class RhinoCamApiLoadResult
    {
        public Assembly Assembly { get; set; }
        public bool Loaded { get; set; }
        public bool LoadedFromDisk { get; set; }
        public bool AlreadyLoaded { get; set; }
        public string PluginDirectory { get; set; }
        public string AssemblyPath { get; set; }
        public string AssemblyIdentity { get; set; }
        public string LoadContext { get; set; }
        public string Error { get; set; }
        public string ApiTypeFound { get; set; }
        public string InitializeMethodFound { get; set; }
        public string UninitializeMethodFound { get; set; }
        public string SetActiveModuleMethodFound { get; set; }
        public string MOpManagerTypeFound { get; set; }
        public string Create3AxFinishingFactoryFound { get; set; }
        public List<string> ResolverNotes { get; } = new List<string>();
    }

    /// <summary>
    /// Loads the RhinoCAM managed API from the folder of the RhinoCAM RHP
    /// that is already loaded in this Rhino process. This only loads the
    /// managed assembly and inspects metadata; it never initializes RhinoCAM
    /// or invokes CAM methods.
    /// </summary>
    internal static class RhinoCamApiLoader
    {
        private const string AssemblyFileName = "MecSoftCAMNet.dll";
        private const string AssemblySimpleName = "MecSoftCAMNet";
        private static readonly object ResolverLock = new object();
        private static string _resolverDirectory;
        private static bool _resolverRegistered;
        private static readonly List<string> ResolverMessages = new List<string>();

        public static RhinoCamApiLoadResult TryLoadAndInspect()
        {
            var result = new RhinoCamApiLoadResult();
            Assembly assembly = FindLoadedAssembly();

            if (assembly != null)
            {
                result.AlreadyLoaded = true;
                result.Loaded = true;
                result.Assembly = assembly;
                result.AssemblyPath = SafeLocation(assembly);
                result.PluginDirectory = SafeDirectory(result.AssemblyPath);
            }
            else
            {
                string pluginDirectory = FindLoadedRhinoCamPluginDirectory();
                result.PluginDirectory = pluginDirectory;

                if (string.IsNullOrWhiteSpace(pluginDirectory))
                {
                    result.Error =
                        "Не удалось определить каталог RhinoCAM по загруженному RhinoCAM .rhp. " +
                        "Проверьте, что RhinoCAM 2026 загружен в этом процессе Rhino.";
                    CopyResolverMessages(result);
                    return result;
                }

                string assemblyPath = Path.GetFullPath(Path.Combine(pluginDirectory, AssemblyFileName));
                result.AssemblyPath = assemblyPath;

                if (!File.Exists(assemblyPath))
                {
                    result.Error = "Файл API не найден рядом с RhinoCAM .rhp: " + assemblyPath;
                    CopyResolverMessages(result);
                    return result;
                }

                try
                {
                    AssemblyName fileIdentity = AssemblyName.GetAssemblyName(assemblyPath);
                    if (!string.Equals(fileIdentity.Name, AssemblySimpleName, StringComparison.OrdinalIgnoreCase))
                    {
                        AddResolverMessage(
                            "The file is named " + AssemblyFileName +
                            " but its managed identity is " + (fileIdentity.FullName ?? fileIdentity.Name) +
                            ". Loading continues because file name and assembly identity are not required to match.");
                    }

                    RegisterDependencyResolver(pluginDirectory);
                    assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(assemblyPath);
                    result.LoadedFromDisk = true;
                    result.Loaded = true;
                    result.Assembly = assembly;
                }
                catch (Exception ex)
                {
                    // ALC.Default may have loaded the assembly before a dependency
                    // failed. Re-check the process so the report can distinguish
                    // a partial load from a failure before assembly registration.
                    assembly = FindLoadedAssembly();
                    if (assembly != null)
                    {
                        result.Assembly = assembly;
                        result.Loaded = true;
                        result.LoadedFromDisk = true;
                    }

                    result.Error = ex.GetType().FullName + ": " + ex.Message;
                }
            }

            if (result.Assembly != null)
            {
                result.AssemblyIdentity = SafeFullName(result.Assembly);
                result.LoadContext = SafeLoadContext(result.Assembly);
                InspectRequiredApiSurface(result);
            }

            CopyResolverMessages(result);
            return result;
        }

        private static Assembly FindLoadedAssembly()
        {
            return AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(assembly =>
            {
                try
                {
                    string simpleName = assembly.GetName().Name;
                    if (string.Equals(
                        simpleName,
                        AssemblySimpleName,
                        StringComparison.OrdinalIgnoreCase))
                        return true;

                    string location = SafeLocation(assembly);
                    return string.Equals(
                        Path.GetFileName(location),
                        AssemblyFileName,
                        StringComparison.OrdinalIgnoreCase);
                }
                catch
                {
                    return false;
                }
            });
        }

        private static string FindLoadedRhinoCamPluginDirectory()
        {
            try
            {
                using (Process process = Process.GetCurrentProcess())
                {
                    foreach (ProcessModule module in process.Modules.Cast<ProcessModule>())
                    {
                        string moduleName = module.ModuleName ?? string.Empty;
                        string modulePath = module.FileName ?? string.Empty;

                        if (modulePath.Length == 0)
                            continue;

                        bool isRhinoCamPlugin =
                            moduleName.IndexOf("RhinoCAM", StringComparison.OrdinalIgnoreCase) >= 0 &&
                            string.Equals(Path.GetExtension(modulePath), ".rhp", StringComparison.OrdinalIgnoreCase);

                        if (!isRhinoCamPlugin)
                            continue;

                        string directory = Path.GetDirectoryName(modulePath);
                        if (!string.IsNullOrWhiteSpace(directory) &&
                            File.Exists(Path.Combine(directory, AssemblyFileName)))
                            return directory;
                    }
                }
            }
            catch
            {
                // The caller records a useful message when no installation folder
                // can be resolved. Native module enumeration is best-effort.
            }

            return null;
        }

        private static void RegisterDependencyResolver(string pluginDirectory)
        {
            lock (ResolverLock)
            {
                _resolverDirectory = pluginDirectory;

                if (_resolverRegistered)
                    return;

                AssemblyLoadContext.Default.Resolving += ResolveCamDependency;
                _resolverRegistered = true;
            }
        }

        private static Assembly ResolveCamDependency(
            AssemblyLoadContext loadContext,
            AssemblyName requestedAssembly)
        {
            if (loadContext != AssemblyLoadContext.Default || requestedAssembly == null)
                return null;

            string simpleName = requestedAssembly.Name;
            if (string.IsNullOrWhiteSpace(simpleName) || IsHostFrameworkAssembly(simpleName))
                return null;

            string directory;
            lock (ResolverLock)
                directory = _resolverDirectory;

            if (string.IsNullOrWhiteSpace(directory))
                return null;

            string candidatePath = Path.Combine(directory, simpleName + ".dll");
            if (!File.Exists(candidatePath))
                return null;

            try
            {
                AssemblyName candidateIdentity = AssemblyName.GetAssemblyName(candidatePath);
                if (!string.Equals(candidateIdentity.Name, simpleName, StringComparison.OrdinalIgnoreCase))
                    return null;

                if (requestedAssembly.Version != null &&
                    candidateIdentity.Version != null &&
                    candidateIdentity.Version != requestedAssembly.Version)
                {
                    AddResolverMessage(
                        "Dependency version mismatch for " + simpleName +
                        ": requested " + requestedAssembly.Version +
                        ", found " + candidateIdentity.Version + ".");
                    return null;
                }

                Assembly alreadyLoaded = AssemblyLoadContext.Default.Assemblies.FirstOrDefault(assembly =>
                {
                    try
                    {
                        return string.Equals(
                            assembly.GetName().Name,
                            simpleName,
                            StringComparison.OrdinalIgnoreCase);
                    }
                    catch
                    {
                        return false;
                    }
                });

                if (alreadyLoaded != null)
                    return alreadyLoaded;

                AddResolverMessage("Resolved dependency from RhinoCAM folder: " + candidatePath);
                return loadContext.LoadFromAssemblyPath(Path.GetFullPath(candidatePath));
            }
            catch (Exception ex)
            {
                AddResolverMessage(
                    "Dependency resolution failed for " + simpleName + ": " +
                    ex.GetType().Name + ": " + ex.Message);
                return null;
            }
        }

        private static bool IsHostFrameworkAssembly(string name)
        {
            return name.StartsWith("System", StringComparison.OrdinalIgnoreCase) ||
                   name.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase) ||
                   name.StartsWith("Rhino", StringComparison.OrdinalIgnoreCase) ||
                   name.StartsWith("Eto", StringComparison.OrdinalIgnoreCase) ||
                   name.StartsWith("Grasshopper", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(name, "mscorlib", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(name, "netstandard", StringComparison.OrdinalIgnoreCase);
        }

        private static void InspectRequiredApiSurface(RhinoCamApiLoadResult result)
        {
            Assembly assembly = result.Assembly;
            Type apiType = SafeGetType(assembly, "MecSoftCAM.API");
            Type managerType = SafeGetType(assembly, "MecSoftCAM.Managers.MOpManager");

            result.ApiTypeFound = apiType != null ? "True" : "False";
            result.InitializeMethodFound = HasStaticMethod(apiType, "Initialize", 0).ToString();
            result.UninitializeMethodFound = HasStaticMethod(apiType, "Uninitialize", 0).ToString();
            result.SetActiveModuleMethodFound = HasStaticMethod(apiType, "SetActiveModule", 1).ToString();
            result.MOpManagerTypeFound = managerType != null ? "True" : "False";
            result.Create3AxFinishingFactoryFound =
                HasStaticMethod(managerType, "Create3AxParallelFinishingMOp", 0).ToString();
        }

        private static Type SafeGetType(Assembly assembly, string fullName)
        {
            try
            {
                return assembly.GetType(fullName, false, false);
            }
            catch
            {
                return null;
            }
        }

        private static bool HasStaticMethod(Type type, string methodName, int parameterCount)
        {
            if (type == null)
                return false;

            try
            {
                return type.GetMethods(
                        BindingFlags.Public | BindingFlags.NonPublic |
                        BindingFlags.Static | BindingFlags.FlattenHierarchy)
                    .Any(method =>
                        string.Equals(method.Name, methodName, StringComparison.Ordinal) &&
                        method.GetParameters().Length == parameterCount);
            }
            catch
            {
                return false;
            }
        }

        private static void CopyResolverMessages(RhinoCamApiLoadResult result)
        {
            lock (ResolverLock)
                result.ResolverNotes.AddRange(ResolverMessages);
        }

        private static void AddResolverMessage(string message)
        {
            lock (ResolverLock)
            {
                if (ResolverMessages.Count < 100)
                    ResolverMessages.Add(message);
            }
        }

        private static string SafeLocation(Assembly assembly)
        {
            try { return assembly.Location ?? string.Empty; }
            catch { return string.Empty; }
        }

        private static string SafeDirectory(string path)
        {
            try { return string.IsNullOrWhiteSpace(path) ? null : Path.GetDirectoryName(path); }
            catch { return null; }
        }

        private static string SafeFullName(Assembly assembly)
        {
            try { return assembly.FullName ?? "<no identity>"; }
            catch (Exception ex) { return "<unavailable: " + ex.Message + ">"; }
        }

        private static string SafeLoadContext(Assembly assembly)
        {
            try
            {
                AssemblyLoadContext context = AssemblyLoadContext.GetLoadContext(assembly);
                return context == null ? "<default/unknown>" : (context.Name ?? "<unnamed>");
            }
            catch (Exception ex)
            {
                return "<unavailable: " + ex.Message + ">";
            }
        }
    }
}
#endif
