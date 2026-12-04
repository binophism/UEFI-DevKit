using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using UefiDevExtension.Options;

namespace UefiDevExtension.Services
{
    public static class IntelliSenseService
    {
        public static string GetMdeArchIncludeFolder(UefiArch arch)
        {
            switch (arch)
            {
                case UefiArch.IA32: return "Ia32";
                case UefiArch.ARM: return "Arm";
                case UefiArch.AARCH64: return "AArch64";
                case UefiArch.RISCV64: return "RiscV64";
                default: return "X64";
            }
        }

        public static string GetMdeCpuMacro(UefiArch arch)
        {
            switch (arch)
            {
                case UefiArch.IA32: return "MDE_CPU_IA32";
                case UefiArch.ARM: return "MDE_CPU_ARM";
                case UefiArch.AARCH64: return "MDE_CPU_AARCH64";
                case UefiArch.RISCV64: return "MDE_CPU_RISCV64";
                default: return "MDE_CPU_X64";
            }
        }

        public static List<string> BuildIncludePaths(string workspacePath, string? packagesPath, UefiArch arch)
        {
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void TryAdd(string path, bool requireExists)
            {
                if (string.IsNullOrWhiteSpace(path))
                    return;
                string normalized = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (requireExists && !Directory.Exists(normalized))
                    return;
                if (seen.Add(normalized))
                    result.Add(normalized);
            }

            string archFolder = GetMdeArchIncludeFolder(arch);
            // Core MdePkg / MdeModulePkg always added first (even if user points to a partial tree, MdePkg is essential)
            TryAdd(Path.Combine(workspacePath, "MdePkg", "Include"), requireExists: false);
            TryAdd(Path.Combine(workspacePath, "MdePkg", "Include", archFolder), requireExists: false);
            TryAdd(Path.Combine(workspacePath, "MdeModulePkg", "Include"), requireExists: false);

            foreach (string extraPkg in new[] { "ShellPkg", "NetworkPkg", "UefiCpuPkg", "CryptoPkg", "SecurityPkg", "OvmfPkg" })
            {
                TryAdd(Path.Combine(workspacePath, extraPkg, "Include"), requireExists: true);
            }

            if (!string.IsNullOrWhiteSpace(packagesPath))
            {
                foreach (string rawRoot in packagesPath!.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string root = rawRoot.Trim();
                    if (!Directory.Exists(root))
                        continue;

                    TryAdd(Path.Combine(root, "Include"), requireExists: true);
                    TryAdd(Path.Combine(root, "MdePkg", "Include"), requireExists: true);
                    TryAdd(Path.Combine(root, "MdePkg", "Include", archFolder), requireExists: true);
                }
            }

            return result;
        }

        public static int ConfigureSolutionProjects(string? solutionDirectory, string workspacePath, string? packagesPath, UefiArch arch)
        {
            if (string.IsNullOrWhiteSpace(solutionDirectory) || !Directory.Exists(solutionDirectory) || string.IsNullOrWhiteSpace(workspacePath))
                return 0;

            string[] vcxprojFiles;
            try
            {
                vcxprojFiles = Directory.GetFiles(solutionDirectory, "*.vcxproj", SearchOption.AllDirectories);
            }
            catch
            {
                return 0;
            }

            int updated = 0;
            foreach (string vcxproj in vcxprojFiles)
            {
                if (ConfigureProjectFile(vcxproj, workspacePath, packagesPath, arch))
                    updated++;
            }

            return updated;
        }

        public static bool ConfigureProjectFile(string vcxprojPath, string workspacePath, string? packagesPath, UefiArch arch)
        {
            if (!File.Exists(vcxprojPath))
                return false;

            try
            {
                XDocument doc = XDocument.Load(vcxprojPath, LoadOptions.PreserveWhitespace);
                XElement? root = doc.Root;
                if (root == null)
                    return false;

                XNamespace ns = root.Name.Namespace;
                List<string> desiredIncludes = BuildIncludePaths(workspacePath, packagesPath, arch);
                string[] desiredDefines =
                {
                    "_MSC_EXTENSIONS",
                    GetMdeCpuMacro(arch),
                    arch == UefiArch.X64 || arch == UefiArch.IA32 ? "EFIAPI=__cdecl" : "EFIAPI="
                };

                bool modified = false;
                IEnumerable<XElement> nmakeIncludeElements = root.Descendants(ns + "NMakeIncludeSearchPath");
                foreach (XElement elem in nmakeIncludeElements)
                {
                    string merged = MergeSemicolonList(desiredIncludes, elem.Value);
                    if (!string.Equals(merged, elem.Value, StringComparison.Ordinal))
                    {
                        elem.Value = merged;
                        modified = true;
                    }

                    XElement? parentGroup = elem.Parent;
                    if (parentGroup != null)
                    {
                        XElement? preproc = parentGroup.Element(ns + "NMakePreprocessorDefinitions");
                        if (preproc == null)
                        {
                            preproc = new XElement(ns + "NMakePreprocessorDefinitions",
                                string.Join(";", desiredDefines) + ";$(NMakePreprocessorDefinitions)");
                            elem.AddAfterSelf(preproc);
                            modified = true;
                        }
                        else
                        {
                            string mergedDefs = MergeSemicolonList(desiredDefines, preproc.Value);
                            if (!string.Equals(mergedDefs, preproc.Value, StringComparison.Ordinal))
                            {
                                preproc.Value = mergedDefs;
                                modified = true;
                            }
                        }
                    }
                }

                if (modified)
                {
                    doc.Save(vcxprojPath);
                }

                return modified;
            }
            catch
            {
                return false;
            }
        }

        private static string MergeSemicolonList(IEnumerable<string> requiredItems, string existingValue)
        {
            var existingParts = existingValue
                .Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(p => p.Trim())
                .Where(p => p.Length > 0)
                .ToList();

            var merged = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string item in requiredItems)
            {
                if (seen.Add(item))
                    merged.Add(item);
            }

            foreach (string item in existingParts)
            {
                if (seen.Add(item))
                    merged.Add(item);
            }

            return string.Join(";", merged);
        }
    }
}
