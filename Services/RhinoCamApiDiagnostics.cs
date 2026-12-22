#if NET10_0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace ScriptShelfRhino8.Services
{
    internal sealed class RhinoCamDiagnosticResult
    {
        public bool AssemblyFound { get; set; }
        public string OutputPath { get; set; }
        public string Summary { get; set; }
    }

    /// <summary>
    /// Read-only runtime reflection probe for RhinoCAM.
    /// It deliberately inspects only assemblies that RhinoCAM has already loaded.
    /// It does not initialize the CAM API or mutate any CAM/Rhino document state.
    /// </summary>
    internal static class RhinoCamApiDiagnostics
    {
        private const string TargetAssemblyName = "MecSoftCAMNet";

        private const BindingFlags AllMembers =
            BindingFlags.Public |
            BindingFlags.NonPublic |
            BindingFlags.Instance |
            BindingFlags.Static |
            BindingFlags.FlattenHierarchy;

        public static RhinoCamDiagnosticResult Run()
        {
            var report = new StringBuilder();
            var result = new RhinoCamDiagnosticResult();

            report.AppendLine("ScriptShelf - RhinoCAM runtime API diagnostics");
            report.AppendLine("Generated: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss zzz"));
            report.AppendLine("Target: Rhino 9 / .NET 10");
            report.AppendLine("Runtime: " + RuntimeInformation.FrameworkDescription);
            report.AppendLine("Process: " + (Environment.Is64BitProcess ? "64-bit" : "32-bit"));
            report.AppendLine("This report is read-only. No RhinoCAM API methods were invoked.");
            report.AppendLine();

            Assembly[] loadedAssemblies = AppDomain.CurrentDomain.GetAssemblies();
            report.AppendLine("LOADED ASSEMBLIES");
            report.AppendLine("=================");

            foreach (Assembly assembly in loadedAssemblies
                .OrderBy(a => SafeAssemblyName(a), StringComparer.OrdinalIgnoreCase))
            {
                string name = SafeAssemblyName(assembly);
                if (name.IndexOf("MecSoftCAM", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("RhinoCommon", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    report.AppendLine("Name: " + name);
                    report.AppendLine("Full name: " + SafeAssemblyFullName(assembly));
                    report.AppendLine("Location: " + SafeAssemblyLocation(assembly));
                    report.AppendLine("Dynamic: " + SafeAssemblyDynamic(assembly));
                    report.AppendLine();
                }
            }

            Assembly[] camAssemblies = loadedAssemblies
                .Where(a => string.Equals(
                    SafeAssemblyName(a),
                    TargetAssemblyName,
                    StringComparison.OrdinalIgnoreCase))
                .ToArray();

            result.AssemblyFound = camAssemblies.Length > 0;

            if (!result.AssemblyFound)
            {
                report.AppendLine("RESULT: MecSoftCAMNet is NOT loaded in the current Rhino process.");
                report.AppendLine();
                report.AppendLine("How to get a useful report:");
                report.AppendLine("1. Start RhinoCAM 2026 inside this Rhino 9 session.");
                report.AppendLine("2. Open or create a Machining Job and switch to the MILL or TURN module.");
                report.AppendLine("3. Wait until the RhinoCAM browser/UI is initialized.");
                report.AppendLine("4. Run ScriptShelfRhinoCamDiagnose again.");
                report.AppendLine();
                report.AppendLine("The diagnostic intentionally does not load MecSoftCAMNet from disk. " +
                                  "The supplied SDK report says the on-disk file is protected and " +
                                  "that the usable metadata is available after RhinoCAM loads it.");
            }
            else
            {
                report.AppendLine("RESULT: MecSoftCAMNet found in the current Rhino process.");
                report.AppendLine("Matching loaded assemblies: " + camAssemblies.Length);
                report.AppendLine();

                foreach (Assembly assembly in camAssemblies)
                    InspectCamAssembly(assembly, report);
            }

            string folder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ScriptShelfRhino8",
                "Diagnostics");

            Directory.CreateDirectory(folder);

            string fileName = "RhinoCAM_API_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt";
            string outputPath = Path.Combine(folder, fileName);
            File.WriteAllText(outputPath, report.ToString(), new UTF8Encoding(true));

            result.OutputPath = outputPath;
            result.Summary = result.AssemblyFound
                ? "MecSoftCAMNet найдена. Runtime-отчёт записан."
                : "MecSoftCAMNet пока не загружена. Записан отчёт с инструкцией.";
            return result;
        }

        private static void InspectCamAssembly(Assembly assembly, StringBuilder report)
        {
            report.AppendLine("CAM ASSEMBLY");
            report.AppendLine("============");
            report.AppendLine("Full name: " + SafeAssemblyFullName(assembly));
            report.AppendLine("Location: " + SafeAssemblyLocation(assembly));
            report.AppendLine("Dynamic: " + SafeAssemblyDynamic(assembly));
            report.AppendLine();

            List<string> loaderErrors;
            List<Type> types = GetLoadableTypes(assembly, out loaderErrors);

            report.AppendLine("TYPE DISCOVERY");
            report.AppendLine("==============");
            report.AppendLine("Loadable types: " + types.Count);

            if (loaderErrors.Count > 0)
            {
                report.AppendLine("Type loader warnings: " + loaderErrors.Count);
                foreach (string error in loaderErrors)
                    report.AppendLine("  WARNING: " + error);
            }

            report.AppendLine();

            List<Type> relevantTypes = types
                .Where(IsRelevantType)
                .OrderBy(t => t.FullName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            report.AppendLine("API CAPABILITY FLAGS");
            report.AppendLine("====================");
            report.AppendLine("MecSoftCAM.API type: " + HasType(types, "MecSoftCAM.API"));
            report.AppendLine("MecSoftCAM.Version type: " + HasType(types, "MecSoftCAM.Version"));
            report.AppendLine("MOpManager type: " + HasType(types, "MecSoftCAM.Managers.MOpManager"));
            report.AppendLine("MOpSetMOp type: " + HasTypeByName(types, "MOpSetMOp"));
            report.AppendLine("MOpSetup type: " + HasTypeByName(types, "MOpSetup"));

            List<MethodInfo> allMethods = new List<MethodInfo>();
            foreach (Type type in types)
                allMethods.AddRange(GetMethods(type));

            report.AppendLine("MecSoftCAM.API.Initialize(): " +
                              HasMethodOnType(types, "MecSoftCAM.API", "Initialize"));
            report.AppendLine("MecSoftCAM.API.Uninitialize(): " +
                              HasMethodOnType(types, "MecSoftCAM.API", "Uninitialize"));
            report.AppendLine("MecSoftCAM.API.SetActiveModule(): " +
                              HasMethodOnType(types, "MecSoftCAM.API", "SetActiveModule"));
            report.AppendLine("MecSoftCAM.Version.GetVersion(): " +
                              HasMethodOnType(types, "MecSoftCAM.Version", "GetVersion"));
            report.AppendLine("MOpManager.SetActiveSetup(): " +
                              HasMethodOnType(types, "MecSoftCAM.Managers.MOpManager", "SetActiveSetup"));
            report.AppendLine("MOpManager.GetMOpCount(): " +
                              HasMethodOnType(types, "MecSoftCAM.Managers.MOpManager", "GetMOpCount"));
            report.AppendLine("MOpManager.RegenerateMOp(): " +
                              HasMethodOnType(types, "MecSoftCAM.Managers.MOpManager", "RegenerateMOp"));
            report.AppendLine("MOpManager.LoadKnowledgeBase(): " +
                              HasMethodOnType(types, "MecSoftCAM.Managers.MOpManager", "LoadKnowledgeBase"));
            report.AppendLine("SelectionManager.PopulateMOpWithSelectedGeometry(): " +
                              HasMethodOnType(types, "MecSoftCAM.Managers.SelectionManager", "PopulateMOpWithSelectedGeometry"));
            report.AppendLine("Create*MOp factory methods: " +
                              allMethods.Count(m => m.Name.StartsWith("Create", StringComparison.OrdinalIgnoreCase) &&
                                                    (m.Name.IndexOf("MOp", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                     (m.ReturnType != null &&
                                                      m.ReturnType.Name.IndexOf("MOp", StringComparison.OrdinalIgnoreCase) >= 0))));
            report.AppendLine("MOpMoveIntoMOpSet* methods: " +
                              allMethods.Count(m => m.Name.IndexOf("MOpMoveIntoMOpSet", StringComparison.OrdinalIgnoreCase) >= 0));
            report.AppendLine("Create*MOpSet* candidates: " +
                              allMethods.Count(m => m.Name.StartsWith("Create", StringComparison.OrdinalIgnoreCase) &&
                                                    (m.Name.IndexOf("MOpSet", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                     (m.ReturnType != null &&
                                                      m.ReturnType.Name.IndexOf("MOpSet", StringComparison.OrdinalIgnoreCase) >= 0))));
            report.AppendLine();

            report.AppendLine("RELEVANT TYPES AND MEMBERS");
            report.AppendLine("==========================");

            foreach (Type type in relevantTypes)
                AppendTypeDetails(type, report);

            report.AppendLine();
            report.AppendLine("METHOD SEARCH: MOp Set / tree management");
            report.AppendLine("========================================");

            List<MethodInfo> treeMethods = allMethods
                .Where(m =>
                    m.Name.IndexOf("MOpSet", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    m.Name.IndexOf("MoveIntoMOpSet", StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderBy(m => m.DeclaringType != null ? m.DeclaringType.FullName : string.Empty,
                    StringComparer.OrdinalIgnoreCase)
                .ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(m => FormatMethod(m), StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (treeMethods.Count == 0)
                report.AppendLine("<No matching MOp Set methods discovered>");
            else
            {
                foreach (MethodInfo method in treeMethods)
                {
                    report.AppendLine(FormatMethod(method));
                    report.AppendLine("    Declaring type: " +
                                      (method.DeclaringType != null ? method.DeclaringType.FullName : "<unknown>"));
                }
            }

            report.AppendLine();
            report.AppendLine("REFLECTION COMPLETENESS");
            report.AppendLine("=======================");
            report.AppendLine(loaderErrors.Count == 0
                ? "Assembly.GetTypes completed without loader warnings."
                : "Partial type discovery: inspect loader warnings above. Absence of a method is not conclusive.");
        }

        private static bool IsRelevantType(Type type)
        {
            string fullName = type.FullName ?? type.Name;
            if (!fullName.StartsWith("MecSoftCAM", StringComparison.OrdinalIgnoreCase))
                return false;

            string name = type.Name;
            string ns = type.Namespace ?? string.Empty;

            return fullName.Equals("MecSoftCAM.API", StringComparison.OrdinalIgnoreCase) ||
                   fullName.Equals("MecSoftCAM.Version", StringComparison.OrdinalIgnoreCase) ||
                   name.IndexOf("MOpManager", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("MOpSet", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("MOpSetup", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   (name.IndexOf("MOp", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    (ns.IndexOf("Objects", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     ns.IndexOf("Managers", StringComparison.OrdinalIgnoreCase) >= 0)) ||
                   name.Equals("ToolManager", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("SelectionManager", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("StockManager", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("KnowledgeBase", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("ModuleType", StringComparison.OrdinalIgnoreCase) ||
                   name.IndexOf("Post", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static void AppendTypeDetails(Type type, StringBuilder report)
        {
            report.AppendLine();
            report.AppendLine("TYPE: " + (type.FullName ?? type.Name));
            report.AppendLine("Kind: " + GetTypeKind(type));
            report.AppendLine("Assembly: " + SafeAssemblyName(type.Assembly));
            report.AppendLine("Base type: " + (type.BaseType != null ? type.BaseType.FullName : "<none>"));

            try
            {
                ConstructorInfo[] constructors = type.GetConstructors(AllMembers);
                report.AppendLine("Constructors:");
                if (constructors.Length == 0)
                    report.AppendLine("    <none visible>");
                foreach (ConstructorInfo constructor in constructors.OrderBy(FormatConstructor, StringComparer.Ordinal))
                    report.AppendLine("    " + FormatConstructor(constructor));
            }
            catch (Exception ex)
            {
                report.AppendLine("Constructors: <reflection error: " + ex.Message + ">");
            }

            try
            {
                PropertyInfo[] properties = type.GetProperties(AllMembers);
                report.AppendLine("Properties:");
                if (properties.Length == 0)
                    report.AppendLine("    <none>");
                foreach (PropertyInfo property in properties
                    .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(p => p.PropertyType.FullName, StringComparer.OrdinalIgnoreCase))
                {
                    MethodInfo getter = property.GetGetMethod(true);
                    MethodInfo setter = property.GetSetMethod(true);
                    string access = getter != null ? GetMemberAccess(getter) : "<write-only>";
                    string staticText = getter != null && getter.IsStatic ? " static" : string.Empty;
                    report.AppendLine("    " + access + staticText + " " +
                                      FormatTypeName(property.PropertyType) + " " + property.Name +
                                      (property.GetIndexParameters().Length > 0 ? "[indexer]" : string.Empty) +
                                      (setter != null ? " { set; }" : " { get; }"));
                }
            }
            catch (Exception ex)
            {
                report.AppendLine("Properties: <reflection error: " + ex.Message + ">");
            }

            try
            {
                FieldInfo[] fields = type.GetFields(AllMembers);
                if (fields.Length > 0)
                {
                    report.AppendLine("Fields:");
                    foreach (FieldInfo field in fields.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
                    {
                        report.AppendLine("    " + GetMemberAccess(field) +
                                          (field.IsStatic ? " static" : string.Empty) + " " +
                                          FormatTypeName(field.FieldType) + " " + field.Name);
                    }
                }
            }
            catch (Exception ex)
            {
                report.AppendLine("Fields: <reflection error: " + ex.Message + ">");
            }

            report.AppendLine("Methods:");
            List<MethodInfo> methods = GetMethods(type)
                .OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(FormatMethod, StringComparer.Ordinal)
                .ToList();

            if (methods.Count == 0)
                report.AppendLine("    <none visible>");
            foreach (MethodInfo method in methods)
                report.AppendLine("    " + FormatMethod(method));
        }

        private static List<Type> GetLoadableTypes(Assembly assembly, out List<string> loaderErrors)
        {
            loaderErrors = new List<string>();
            try
            {
                return assembly.GetTypes().Where(t => t != null).ToList();
            }
            catch (ReflectionTypeLoadException ex)
            {
                loaderErrors.Add("ReflectionTypeLoadException: " + ex.Message);
                if (ex.LoaderExceptions != null)
                {
                    foreach (Exception loaderException in ex.LoaderExceptions)
                    {
                        if (loaderException != null)
                            loaderErrors.Add(loaderException.GetType().Name + ": " + loaderException.Message);
                    }
                }

                return ex.Types.Where(t => t != null).ToList();
            }
            catch (Exception ex)
            {
                loaderErrors.Add(ex.GetType().Name + ": " + ex.Message);
                return new List<Type>();
            }
        }

        private static List<MethodInfo> GetMethods(Type type)
        {
            try
            {
                return type.GetMethods(AllMembers)
                    .Where(m => !m.IsSpecialName)
                    .ToList();
            }
            catch
            {
                return new List<MethodInfo>();
            }
        }

        private static bool HasType(IEnumerable<Type> types, string fullName)
        {
            return types.Any(t => string.Equals(t.FullName, fullName, StringComparison.OrdinalIgnoreCase));
        }

        private static bool HasMethodOnType(IEnumerable<Type> types, string typeFullName, string methodName)
        {
            Type type = types.FirstOrDefault(t =>
                string.Equals(t.FullName, typeFullName, StringComparison.OrdinalIgnoreCase));

            return type != null && GetMethods(type).Any(m =>
                string.Equals(m.Name, methodName, StringComparison.OrdinalIgnoreCase));
        }

        private static bool HasTypeByName(IEnumerable<Type> types, string typeName)
        {
            return types.Any(t => string.Equals(t.Name, typeName, StringComparison.OrdinalIgnoreCase));
        }

        private static string FormatMethod(MethodInfo method)
        {
            string modifiers = GetMemberAccess(method);
            if (method.IsStatic)
                modifiers += " static";
            if (method.IsAbstract)
                modifiers += " abstract";
            if (method.IsVirtual)
                modifiers += " virtual";

            string genericArguments = method.IsGenericMethod
                ? "<" + string.Join(", ", method.GetGenericArguments().Select(FormatTypeName)) + ">"
                : string.Empty;

            string parameters = string.Join(", ", method.GetParameters().Select(FormatParameter));
            return modifiers + " " + FormatTypeName(method.ReturnType) + " " +
                   method.Name + genericArguments + "(" + parameters + ")";
        }

        private static string FormatConstructor(ConstructorInfo constructor)
        {
            string modifiers = GetMemberAccess(constructor);
            if (constructor.IsStatic)
                modifiers += " static";

            return modifiers + " " +
                   (constructor.DeclaringType != null ? constructor.DeclaringType.Name : ".ctor") +
                   "(" + string.Join(", ", constructor.GetParameters().Select(FormatParameter)) + ")";
        }

        private static string FormatParameter(ParameterInfo parameter)
        {
            string parameterType = FormatTypeName(parameter.ParameterType);
            if (parameter.IsOut)
                parameterType = "out " + parameterType;
            else if (parameter.IsIn)
                parameterType = "in " + parameterType;

            string optional = string.Empty;
            try
            {
                if (parameter.HasDefaultValue)
                {
                    object defaultValue = parameter.DefaultValue;
                    optional = " = " + (defaultValue == null ? "null" : defaultValue.ToString());
                }
            }
            catch
            {
                if (parameter.IsOptional)
                    optional = " = <optional>";
            }

            return parameterType + " " + parameter.Name + optional;
        }

        private static string FormatTypeName(Type type)
        {
            if (type == null)
                return "<null>";

            if (type.IsByRef)
                return FormatTypeName(type.GetElementType()) + "&";
            if (type.IsPointer)
                return FormatTypeName(type.GetElementType()) + "*";
            if (type.IsArray)
                return FormatTypeName(type.GetElementType()) + "[]";
            if (type.IsGenericParameter)
                return type.Name;
            if (type.IsGenericType)
            {
                string name = type.GetGenericTypeDefinition().FullName ?? type.Name;
                int tick = name.IndexOf('`');
                if (tick >= 0)
                    name = name.Substring(0, tick);
                return name + "<" +
                       string.Join(", ", type.GetGenericArguments().Select(FormatTypeName)) + ">";
            }

            return type.FullName ?? type.Name;
        }

        private static string GetTypeKind(Type type)
        {
            if (type.IsEnum) return "enum";
            if (type.IsInterface) return "interface";
            if (type.IsValueType) return "struct";
            if (type.IsAbstract && type.IsSealed) return "static class";
            if (type.IsAbstract) return "abstract class";
            return "class";
        }

        private static string GetMemberAccess(MethodBase method)
        {
            if (method.IsPublic) return "public";
            if (method.IsFamilyOrAssembly) return "protected internal";
            if (method.IsFamily) return "protected";
            if (method.IsAssembly) return "internal";
            if (method.IsPrivate) return "private";
            return "unknown";
        }

        private static string GetMemberAccess(FieldInfo field)
        {
            if (field.IsPublic) return "public";
            if (field.IsFamilyOrAssembly) return "protected internal";
            if (field.IsFamily) return "protected";
            if (field.IsAssembly) return "internal";
            if (field.IsPrivate) return "private";
            return "unknown";
        }

        private static string SafeAssemblyName(Assembly assembly)
        {
            try { return assembly.GetName().Name ?? "<no name>"; }
            catch { return "<name unavailable>"; }
        }

        private static string SafeAssemblyFullName(Assembly assembly)
        {
            try { return assembly.FullName ?? "<no full name>"; }
            catch (Exception ex) { return "<unavailable: " + ex.Message + ">"; }
        }

        private static string SafeAssemblyLocation(Assembly assembly)
        {
            try { return string.IsNullOrWhiteSpace(assembly.Location) ? "<no location>" : assembly.Location; }
            catch (Exception ex) { return "<unavailable: " + ex.Message + ">"; }
        }

        private static string SafeAssemblyDynamic(Assembly assembly)
        {
            try { return assembly.IsDynamic ? "yes" : "no"; }
            catch { return "<unknown>"; }
        }
    }
}
#endif
