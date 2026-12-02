using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;

namespace RebornFrame.Spell.Editor
{
    /// <summary>
    ///     把当前项目里的自定义效果源码收进临时目录，对着本编辑器已加载的 spell 和 Entities 打成 DLL。
    /// </summary>
    public static class BuffEffectDllBuilder
    {
        public const string DefaultAssemblyName = "ProjectBuffEffects";

        static readonly string[] DirectReferenceNames =
        {
            "reborn.spell",
            "Unity.Entities",
            "Unity.Collections",
            "Unity.Burst",
            "Unity.Mathematics",
            "Unity.Scripting",
            "FixedMathSharp",
            "Google.Protobuf",
            "UnityEngine.CoreModule",
            "UnityEngine.BurstModule",
            "UnityEngine.ScriptingModule",
            "UnityEngine.PropertiesModule",
            "UnityEngine.SharedInternalsModule",
            "UnityEditor.CoreModule"
        };

        /// <summary>
        ///     收集自定义效果，把 DLL 写到指定目录。程序集名同时用作文件名。
        /// </summary>
        public static void ExportTo(string directory, string assemblyName)
        {
            try
            {
                if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
                {
                    Notify("先选择一个存在的输出目录。");
                    return;
                }

                if (!IsAssemblyName(assemblyName))
                {
                    Notify("程序集名只能用字母、数字、下划线和点，并且以字母或下划线开头。");
                    return;
                }

                var sources = CollectSources();
                if (sources.Count == 0)
                {
                    Notify("当前项目没有自定义效果。库内置效果不会打包。");
                    return;
                }

                var root = Path.Combine(Path.GetTempPath(), "ProjectBuffEffects", assemblyName);
                if (Directory.Exists(root))
                    Directory.Delete(root, true);
                Directory.CreateDirectory(root);

                var copied = CopySources(root, sources);
                var catalog = BuildCatalog();
                var references = SelectReferences(catalog);
                File.WriteAllText(Path.Combine(root, assemblyName + ".asmdef"), AsmdefText(assemblyName));
                var dll = Path.Combine(directory, assemblyName + ".dll");
                var log = Compile(root, copied, catalog, references, dll);
                if (log != null)
                {
                    UnityEngine.Debug.LogError(log);
                    Notify("打包失败。编译输出已写到 Console。");
                    return;
                }

                var spell = references["reborn.spell"];
                var entities = references["Unity.Entities"];
                UnityEngine.Debug.Log(
                    "项目效果 DLL：" + dll + "\nreborn.spell：" + spell + "\nUnity.Entities：" + entities);
                Notify("已打包 " + copied.Count + " 个源文件。\n" + dll);
                EditorUtility.RevealInFinder(dll);
            }
            catch (Exception error)
            {
                UnityEngine.Debug.LogException(error);
                Notify(error.Message);
            }
        }

        static List<string> CollectSources()
        {
            var packageRoot = SpellPackageRoot();
            var found = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var assemblies = CompilationPipeline.GetAssemblies(AssembliesType.Player);
            for (var assemblyIndex = 0; assemblyIndex < assemblies.Length; assemblyIndex++)
            {
                var assembly = assemblies[assemblyIndex];
                if (IsSkippedAssembly(assembly.name))
                    continue;

                var files = assembly.sourceFiles;
                for (var fileIndex = 0; fileIndex < files.Length; fileIndex++)
                {
                    var path = files[fileIndex];
                    if (string.IsNullOrEmpty(path) || !seen.Add(path))
                        continue;
                    if (IsUnder(path, packageRoot) || IsGenerated(path))
                        continue;
                    if (!File.Exists(path))
                        continue;

                    string text;
                    try
                    {
                        text = File.ReadAllText(path);
                    }
                    catch (IOException)
                    {
                        continue;
                    }

                    if (!IsCustomEffectSource(text))
                        continue;

                    found.Add(path);
                }
            }

            found.Sort(StringComparer.OrdinalIgnoreCase);
            return found;
        }

        static bool IsSkippedAssembly(string name)
        {
            return name == "reborn.spell"
                   || name.EndsWith(".Tests", StringComparison.OrdinalIgnoreCase)
                   || name.EndsWith(".tests", StringComparison.OrdinalIgnoreCase);
        }

        static bool IsCustomEffectSource(string text)
        {
            return text.Contains("[BuffEffect(")
                   || text.Contains("[FormulaElement(")
                   || text.Contains("BuffEffectDispatchSystemGroup")
                   || text.Contains("BuffEffectDispatchRoutes");
        }

        static bool IsGenerated(string path)
        {
            var normalized = path.Replace('\\', '/');
            return normalized.Contains("/Temp/")
                   || normalized.Contains("/GeneratedCode/")
                   || normalized.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase);
        }

        static string SpellPackageRoot()
        {
            var info = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(BuffEffectBase).Assembly);
            return info == null ? "" : info.resolvedPath;
        }

        static bool IsUnder(string path, string root)
        {
            if (string.IsNullOrEmpty(root))
                return false;

            var full = Path.GetFullPath(path);
            var basePath = Path.GetFullPath(root);
            if (!basePath.EndsWith(Path.DirectorySeparatorChar.ToString()))
                basePath += Path.DirectorySeparatorChar;
            return full.StartsWith(basePath, StringComparison.OrdinalIgnoreCase);
        }

        static List<string> CopySources(string root, List<string> sources)
        {
            var project = ProjectRoot();
            var copied = new List<string>(sources.Count);
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var index = 0; index < sources.Count; index++)
            {
                var source = sources[index];
                var relative = RelativeTo(project, source);
                var destination = Path.Combine(root, relative);
                if (!used.Add(destination))
                {
                    relative = index + "_" + Path.GetFileName(source);
                    destination = Path.Combine(root, relative);
                }

                var directory = Path.GetDirectoryName(destination);
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);
                File.Copy(source, destination, true);
                copied.Add(destination);
            }

            return copied;
        }

        static string RelativeTo(string root, string path)
        {
            var full = Path.GetFullPath(path);
            var basePath = Path.GetFullPath(root);
            if (!basePath.EndsWith(Path.DirectorySeparatorChar.ToString()))
                basePath += Path.DirectorySeparatorChar;
            if (full.StartsWith(basePath, StringComparison.OrdinalIgnoreCase))
                return full.Substring(basePath.Length);

            return Path.Combine("external", Path.GetFileName(full));
        }

        static bool IsAssemblyName(string name)
        {
            if (string.IsNullOrEmpty(name))
                return false;

            var first = name[0];
            if (!char.IsLetter(first) && first != '_')
                return false;

            for (var index = 1; index < name.Length; index++)
            {
                var letter = name[index];
                if (!char.IsLetterOrDigit(letter) && letter != '_' && letter != '.')
                    return false;
            }

            return true;
        }

        static string AsmdefText(string assemblyName)
        {
            return "{\n"
                   + "  \"name\": \"" + assemblyName + "\",\n"
                   + "  \"references\": [\n"
                   + "    \"reborn.spell\",\n"
                   + "    \"Unity.Entities\"\n"
                   + "  ],\n"
                   + "  \"includePlatforms\": [],\n"
                   + "  \"excludePlatforms\": [],\n"
                   + "  \"allowUnsafeCode\": false,\n"
                   + "  \"overrideReferences\": false,\n"
                   + "  \"precompiledReferences\": [],\n"
                   + "  \"autoReferenced\": false,\n"
                   + "  \"defineConstraints\": [],\n"
                   + "  \"versionDefines\": [],\n"
                   + "  \"noEngineReferences\": false\n"
                   + "}\n";
        }

        static Dictionary<string, string> BuildCatalog()
        {
            var catalog = new Dictionary<string, string>(StringComparer.Ordinal);
            IndexLoadedAssemblies(catalog);
            IndexScriptAssemblies(catalog);
            IndexEngineModules(catalog);
            IndexPrecompiled(catalog);
            return catalog;
        }

        static Dictionary<string, string> SelectReferences(Dictionary<string, string> catalog)
        {
            var netstandard = FindContentsFile(
                "NetStandard", "ref", "2.1.0", "netstandard.dll");
            if (netstandard == null)
            {
                netstandard = FindContentsFile(
                    "Resources", "Scripting", "NetStandard", "ref", "2.1.0", "netstandard.dll");
            }

            if (netstandard == null)
                throw new InvalidOperationException("编辑器里找不到 netstandard 引用程序集。");

            var selected = new Dictionary<string, string>(StringComparer.Ordinal);
            selected["netstandard"] = netstandard;
            for (var index = 0; index < DirectReferenceNames.Length; index++)
                Take(catalog, selected, DirectReferenceNames[index]);

            if (!selected.ContainsKey("reborn.spell") || !selected.ContainsKey("Unity.Entities"))
                throw new InvalidOperationException("编辑器里找不到 reborn.spell 或 Unity.Entities。");

            AlignWithSpell(selected);
            return selected;
        }

        static void AlignWithSpell(Dictionary<string, string> selected)
        {
            var referenced = typeof(BuffEffectBase).Assembly.GetReferencedAssemblies();
            for (var index = 0; index < referenced.Length; index++)
            {
                var wanted = referenced[index];
                if (wanted.Name == "netstandard" || !selected.ContainsKey(wanted.Name))
                    continue;

                var match = MatchReferencedAssembly(wanted);
                if (match != null)
                    selected[wanted.Name] = match;
            }
        }

        static string MatchReferencedAssembly(AssemblyName wanted)
        {
            var candidates = new List<string>();
            AddDlls(candidates, Path.Combine(ProjectRoot(), "Library", "ScriptAssemblies"));
            var precompiled = CompilationPipeline.GetPrecompiledAssemblyPaths(
                CompilationPipeline.PrecompiledAssemblySources.All);
            for (var index = 0; index < precompiled.Length; index++)
                AddFile(candidates, precompiled[index]);

            var loaded = AppDomain.CurrentDomain.GetAssemblies();
            for (var index = 0; index < loaded.Length; index++)
            {
                if (loaded[index].IsDynamic)
                    continue;
                try
                {
                    AddFile(candidates, loaded[index].Location);
                }
                catch (NotSupportedException)
                {
                }
            }

            string fallback = null;
            for (var index = 0; index < candidates.Count; index++)
            {
                AssemblyName actual;
                try
                {
                    actual = AssemblyName.GetAssemblyName(candidates[index]);
                }
                catch (Exception)
                {
                    continue;
                }

                if (!string.Equals(actual.Name, wanted.Name, StringComparison.Ordinal))
                    continue;

                if (actual.Version == wanted.Version)
                    return candidates[index];

                fallback ??= candidates[index];
            }

            return fallback;
        }

        static void AddDlls(List<string> files, string folder)
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
                return;

            string[] found;
            try
            {
                found = Directory.GetFiles(folder, "*.dll");
            }
            catch (IOException)
            {
                return;
            }

            for (var index = 0; index < found.Length; index++)
                AddFile(files, found[index]);
        }

        static void AddFile(List<string> files, string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                return;

            for (var index = 0; index < files.Count; index++)
            {
                if (string.Equals(files[index], path, StringComparison.OrdinalIgnoreCase))
                    return;
            }

            files.Add(path);
        }

        static void Take(Dictionary<string, string> catalog, Dictionary<string, string> selected, string name)
        {
            if (selected.ContainsKey(name))
                return;
            if (!catalog.TryGetValue(name, out var path) || !File.Exists(path))
                ResolveByFileName(catalog, name);
            if (catalog.TryGetValue(name, out path) && File.Exists(path))
                selected[name] = path;
        }

        static void IndexLoadedAssemblies(Dictionary<string, string> resolved)
        {
            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (var index = 0; index < assemblies.Length; index++)
            {
                var assembly = assemblies[index];
                if (assembly.IsDynamic)
                    continue;

                string location;
                try
                {
                    location = assembly.Location;
                }
                catch (NotSupportedException)
                {
                    continue;
                }

                if (string.IsNullOrEmpty(location) || !File.Exists(location))
                    continue;
                var name = assembly.GetName().Name;
                if (!string.IsNullOrEmpty(name))
                    resolved[name] = location;
            }
        }

        static void IndexScriptAssemblies(Dictionary<string, string> resolved)
        {
            var folder = Path.Combine(ProjectRoot(), "Library", "ScriptAssemblies");
            if (!Directory.Exists(folder))
                return;

            string[] files;
            try
            {
                files = Directory.GetFiles(folder, "*.dll");
            }
            catch (IOException)
            {
                return;
            }

            for (var index = 0; index < files.Length; index++)
            {
                var name = Path.GetFileNameWithoutExtension(files[index]);
                if (!resolved.ContainsKey(name))
                    resolved[name] = files[index];
            }
        }

        static void IndexEngineModules(Dictionary<string, string> resolved)
        {
            var folder = EngineModuleFolder();
            if (folder == null)
                return;

            string[] files;
            try
            {
                files = Directory.GetFiles(folder, "*.dll");
            }
            catch (IOException)
            {
                return;
            }

            for (var index = 0; index < files.Length; index++)
            {
                var name = Path.GetFileNameWithoutExtension(files[index]);
                if (!resolved.ContainsKey(name))
                    resolved[name] = files[index];
            }
        }

        static void IndexPrecompiled(Dictionary<string, string> resolved)
        {
            var paths = CompilationPipeline.GetPrecompiledAssemblyPaths(
                CompilationPipeline.PrecompiledAssemblySources.All);
            for (var index = 0; index < paths.Length; index++)
            {
                var path = paths[index];
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                    continue;
                var name = Path.GetFileNameWithoutExtension(path);
                if (!resolved.ContainsKey(name))
                    resolved[name] = path;
            }
        }

        static void ResolveByFileName(Dictionary<string, string> resolved, string name)
        {
            if (resolved.ContainsKey(name))
                return;

            var fileName = name + ".dll";
            var engine = EngineModuleFolder();
            var roots = new[]
            {
                Path.Combine(ProjectRoot(), "Library", "ScriptAssemblies"),
                engine ?? "",
                FindContentsDirectory("Managed") ?? "",
                FindContentsDirectory("Resources", "Scripting", "Managed") ?? ""
            };
            for (var index = 0; index < roots.Length; index++)
            {
                var candidate = Path.Combine(roots[index], fileName);
                if (!File.Exists(candidate))
                    continue;
                resolved[name] = candidate;
                return;
            }
        }

        static string Compile(
            string root,
            List<string> sources,
            Dictionary<string, string> catalog,
            Dictionary<string, string> references,
            string dll)
        {
            var csc = FindCsc();
            var dotnet = FindContentsFile("NetCoreRuntime", "dotnet")
                         ?? FindContentsFile("Resources", "Scripting", "NetCoreRuntime", "dotnet");
            if (dotnet == null)
                throw new InvalidOperationException("编辑器里找不到 dotnet。");

            for (var pass = 0; pass < 5; pass++)
            {
                var rsp = Path.Combine(root, "compile.rsp");
                WriteResponse(rsp, sources, references, dll);
                var output = RunCompiler(dotnet, csc, rsp);
                if (output.ExitCode == 0)
                    return null;

                if (!AddMissingReferences(output.Text, catalog, references))
                    return output.Text;

                AlignWithSpell(references);
            }

            return "编译器反复要求新的引用，已停止。";
        }

        static void WriteResponse(
            string rsp,
            List<string> sources,
            Dictionary<string, string> references,
            string dll)
        {
            var builder = new StringBuilder();
            builder.Append("/target:library\n/nologo\n/nostdlib+\n/langversion:9.0\n");
            builder.Append("/utf8output\n/preferreduilang:en\n/debug:portable\n");
            builder.Append("/out:").Append(Quote(dll)).Append('\n');
            foreach (var pair in references)
                builder.Append("/reference:").Append(Quote(pair.Value)).Append('\n');
            for (var index = 0; index < sources.Count; index++)
                builder.Append(Quote(sources[index])).Append('\n');
            File.WriteAllText(rsp, builder.ToString());
        }

        static CompilerOutput RunCompiler(string dotnet, string csc, string rsp)
        {
            var start = new ProcessStartInfo
            {
                FileName = dotnet,
                Arguments = "exec " + Quote(csc) + " /noconfig /nologo @" + Quote(rsp),
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            using var process = Process.Start(start);
            if (process == null)
                throw new InvalidOperationException("没有启动 C# 编译器。");

            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(120000))
            {
                process.Kill();
                throw new InvalidOperationException("C# 编译器超时。");
            }

            process.WaitForExit();
            var text = stdout.Result + stderr.Result;
            return new CompilerOutput(process.ExitCode, text.Trim());
        }

        static bool AddMissingReferences(
            string log,
            Dictionary<string, string> catalog,
            Dictionary<string, string> references)
        {
            var added = false;
            var matches = Regex.Matches(log, "add a reference to assembly '([^,']+)");
            for (var index = 0; index < matches.Count; index++)
            {
                var name = matches[index].Groups[1].Value;
                if (references.ContainsKey(name))
                    continue;
                Take(catalog, references, name);
                if (!references.ContainsKey(name))
                    continue;
                added = true;
            }

            return added;
        }

        static string EngineModuleFolder()
        {
            return FindContentsDirectory("Managed", "UnityEngine")
                   ?? FindContentsDirectory("Resources", "Scripting", "Managed", "UnityEngine");
        }

        static string FindContentsFile(params string[] parts)
        {
            var path = Path.Combine(EditorApplication.applicationContentsPath, Path.Combine(parts));
            return File.Exists(path) ? path : null;
        }

        static string FindContentsDirectory(params string[] parts)
        {
            var path = Path.Combine(EditorApplication.applicationContentsPath, Path.Combine(parts));
            return Directory.Exists(path) ? path : null;
        }

        static string FindCsc()
        {
            var direct = FindContentsFile("DotNetSdkRoslyn", "csc.dll");
            if (direct != null)
                return direct;

            var contents = EditorApplication.applicationContentsPath;
            var sdk = Path.Combine(contents, "Resources", "Scripting", "DotNetSdk", "sdk");
            if (Directory.Exists(sdk))
            {
                var versions = Directory.GetDirectories(sdk);
                Array.Sort(versions, StringComparer.Ordinal);
                for (var index = versions.Length - 1; index >= 0; index--)
                {
                    var candidate = Path.Combine(versions[index], "Roslyn", "bincore", "csc.dll");
                    if (File.Exists(candidate))
                        return candidate;
                }
            }

            throw new InvalidOperationException("编辑器里找不到 csc.dll。");
        }

        static string ProjectRoot()
        {
            return Directory.GetParent(Application.dataPath).FullName;
        }

        static string Quote(string value)
        {
            return "\"" + value.Replace("\"", "\\\"") + "\"";
        }

        static void Notify(string message)
        {
            if (Application.isBatchMode)
                UnityEngine.Debug.Log(message);
            else
                EditorUtility.DisplayDialog("项目效果", message, "确定");
        }

        readonly struct CompilerOutput
        {
            public CompilerOutput(int exitCode, string text)
            {
                ExitCode = exitCode;
                Text = text;
            }

            public int ExitCode { get; }

            public string Text { get; }
        }
    }
}
