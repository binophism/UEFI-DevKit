using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace UefiDevExtension.Services
{
    public sealed class Edk2ModuleReference
    {
        public string RelativePath { get; set; } = string.Empty;
        public string? ResolvedPath { get; set; }
        public bool Exists { get; set; }
        public string SourceDscFile { get; set; } = string.Empty;
        public int LineNumber { get; set; }
        public string DisplayName => Path.GetFileNameWithoutExtension(RelativePath);
    }

    public sealed class Edk2IncludeReference
    {
        public string RawPath { get; set; } = string.Empty;
        public string? ResolvedPath { get; set; }
        public bool Exists { get; set; }
        public string SourceFile { get; set; } = string.Empty;
        public int LineNumber { get; set; }
    }

    public sealed class Edk2DscModel
    {
        public string DscPath { get; set; } = string.Empty;
        public string PlatformName { get; set; } = string.Empty;
        public string PlatformGuid { get; set; } = string.Empty;
        public string OutputDirectory { get; set; } = string.Empty;
        public string FlashDefinition { get; set; } = string.Empty;
        public string SupportedArchitectures { get; set; } = string.Empty;
        public List<Edk2IncludeReference> Includes { get; } = new List<Edk2IncludeReference>();
        public List<Edk2ModuleReference> Components { get; } = new List<Edk2ModuleReference>();
    }

    public sealed class Edk2InfModel
    {
        public string InfPath { get; set; } = string.Empty;
        public string BaseName { get; set; } = string.Empty;
        public string ModuleType { get; set; } = string.Empty;
        public string FileGuid { get; set; } = string.Empty;
        public string EntryPoint { get; set; } = string.Empty;
        public string LibraryClass { get; set; } = string.Empty;
        public List<string> Sources { get; } = new List<string>();
        public List<string> Packages { get; } = new List<string>();
        public List<string> LibraryClasses { get; } = new List<string>();
        public List<string> Protocols { get; } = new List<string>();
        public List<string> Guids { get; } = new List<string>();
        public List<string> Ppis { get; } = new List<string>();

        public bool IsDriver =>
            string.Equals(ModuleType, "DXE_DRIVER", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(ModuleType, "UEFI_DRIVER", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(ModuleType, "DXE_RUNTIME_DRIVER", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(ModuleType, "DXE_SMM_DRIVER", StringComparison.OrdinalIgnoreCase);
    }

    public static class Edk2WorkspaceParser
    {
        private static readonly Regex SectionHeaderRegex = new Regex(@"^\s*\[(?<name>[^\]\r\n]+)\]", RegexOptions.Compiled);
        private static readonly Regex IncludeDirectiveRegex = new Regex(@"^\s*!include\s+(?<path>.+?)\s*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex CIncludeRegex = new Regex(@"^\s*#\s*include\s*[<""](?<path>[^>"">]+)[>""]", RegexOptions.Compiled);
        private static readonly Regex FileTokenRegex = new Regex(@"[A-Za-z0-9_.\-\\/$()]+\.(?:inf|dec|dsc|fdf|inc|vfr|hfr|uni|asl|dsl|c|h|nasm|asm|s)\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public static IEnumerable<string> EnumerateSearchRoots(string? workspace, string? packagesPath, string? currentFileDirectory = null)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (!string.IsNullOrWhiteSpace(currentFileDirectory) && Directory.Exists(currentFileDirectory) && seen.Add(currentFileDirectory!))
                yield return currentFileDirectory!;

            if (!string.IsNullOrWhiteSpace(workspace) && Directory.Exists(workspace) && seen.Add(workspace!))
                yield return workspace!;

            if (!string.IsNullOrWhiteSpace(packagesPath))
            {
                foreach (string entry in packagesPath!.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string trimmed = entry.Trim();
                    if (trimmed.Length > 0 && Directory.Exists(trimmed) && seen.Add(trimmed))
                        yield return trimmed;
                }
            }
        }

        public static string? ResolveEdk2Path(
            string? rawPath,
            string? workspace,
            string? packagesPath,
            string? currentFileDirectory = null,
            Dictionary<string, string>? defines = null)
        {
            if (string.IsNullOrWhiteSpace(rawPath))
                return null;

            string expanded = rawPath!.Trim().Trim('"', '\'');
            if (expanded.Length == 0)
                return null;

            if (!string.IsNullOrWhiteSpace(workspace))
            {
                expanded = Regex.Replace(expanded, @"\$\(WORKSPACE\)", workspace!, RegexOptions.IgnoreCase);
            }

            if (defines != null)
            {
                foreach (KeyValuePair<string, string> kv in defines)
                {
                    expanded = Regex.Replace(expanded, @"\$\(" + Regex.Escape(kv.Key) + @"\)", kv.Value, RegexOptions.IgnoreCase);
                }
            }

            // Unresolved macro like $(PLATFORM_NAME) cannot be resolved cleanly if still present unless handled
            string normalized = expanded.Replace('/', Path.DirectorySeparatorChar);
            if (Path.IsPathRooted(normalized))
            {
                return File.Exists(normalized) || Directory.Exists(normalized) ? Path.GetFullPath(normalized) : null;
            }

            foreach (string root in EnumerateSearchRoots(workspace, packagesPath, currentFileDirectory))
            {
                try
                {
                    string candidate = Path.GetFullPath(Path.Combine(root, normalized));
                    if (File.Exists(candidate) || Directory.Exists(candidate))
                        return candidate;
                }
                catch
                {
                }
            }

            // If it looks like a C header include (e.g. Library/UefiLib.h or Uefi.h), search standard Package Include directories
            if (normalized.EndsWith(".h", StringComparison.OrdinalIgnoreCase))
            {
                foreach (string root in EnumerateSearchRoots(workspace, packagesPath))
                {
                    foreach (string pkgDir in new[] { "MdePkg", "MdeModulePkg", "ShellPkg", "NetworkPkg", "UefiCpuPkg", "SecurityPkg", "CryptoPkg", "OvmfPkg" })
                    {
                        string inc = Path.Combine(root, pkgDir, "Include", normalized);
                        if (File.Exists(inc))
                            return Path.GetFullPath(inc);
                    }
                }
            }

            return null;
        }

        public static string? ExtractPathFromLine(string? lineText, int caretColumn = -1)
        {
            if (string.IsNullOrWhiteSpace(lineText))
                return null;

            string noComment = StripIniComment(lineText!);

            Match cInc = CIncludeRegex.Match(lineText!);
            if (cInc.Success)
                return cInc.Groups["path"].Value.Trim();

            Match inc = IncludeDirectiveRegex.Match(noComment);
            if (inc.Success)
                return inc.Groups["path"].Value.Trim();

            // Check token under caret first if column is valid
            MatchCollection matches = FileTokenRegex.Matches(noComment);
            if (matches.Count == 0)
                return null;

            if (caretColumn >= 0)
            {
                foreach (Match m in matches)
                {
                    if (caretColumn >= m.Index && caretColumn <= m.Index + m.Length)
                        return m.Value.Trim();
                }
            }

            return matches[0].Value.Trim();
        }

        public static Edk2DscModel ParseDsc(string dscPath, string? workspace, string? packagesPath)
        {
            var model = new Edk2DscModel { DscPath = dscPath };
            if (string.IsNullOrWhiteSpace(dscPath) || !File.Exists(dscPath))
                return model;

            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var defines = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            ParseDscRecursive(dscPath, workspace, packagesPath, model, defines, visited, 0);
            return model;
        }

        private static void ParseDscRecursive(
            string filePath,
            string? workspace,
            string? packagesPath,
            Edk2DscModel model,
            Dictionary<string, string> defines,
            HashSet<string> visited,
            int depth)
        {
            if (depth > 8 || !File.Exists(filePath))
                return;

            string fullPath = Path.GetFullPath(filePath);
            if (!visited.Add(fullPath))
                return;

            string? currentDir = Path.GetDirectoryName(fullPath);
            string currentSection = string.Empty;
            int braceDepth = 0;

            string[] lines;
            try
            {
                lines = File.ReadAllLines(fullPath);
            }
            catch
            {
                return;
            }

            for (int i = 0; i < lines.Length; i++)
            {
                string raw = StripIniComment(lines[i]).Trim();
                if (raw.Length == 0)
                    continue;

                Match secMatch = SectionHeaderRegex.Match(raw);
                if (secMatch.Success)
                {
                    currentSection = secMatch.Groups["name"].Value.Trim();
                    braceDepth = 0;
                    continue;
                }

                Match incMatch = IncludeDirectiveRegex.Match(raw);
                if (incMatch.Success)
                {
                    string incRaw = incMatch.Groups["path"].Value.Trim();
                    string? resolved = ResolveEdk2Path(incRaw, workspace, packagesPath, currentDir, defines);
                    model.Includes.Add(new Edk2IncludeReference
                    {
                        RawPath = incRaw,
                        ResolvedPath = resolved,
                        Exists = resolved != null && File.Exists(resolved),
                        SourceFile = fullPath,
                        LineNumber = i + 1
                    });
                    if (resolved != null && File.Exists(resolved))
                    {
                        ParseDscRecursive(resolved, workspace, packagesPath, model, defines, visited, depth + 1);
                    }
                    continue;
                }

                if (raw.StartsWith("DEFINE ", StringComparison.OrdinalIgnoreCase))
                {
                    string rest = raw.Substring(7).Trim();
                    int eq = rest.IndexOf('=');
                    if (eq > 0)
                    {
                        string k = rest.Substring(0, eq).Trim();
                        string v = rest.Substring(eq + 1).Trim();
                        defines[k] = v;
                    }
                    continue;
                }

                if (raw.StartsWith("!"))
                    continue;

                if (currentSection.StartsWith("Defines", StringComparison.OrdinalIgnoreCase))
                {
                    int eq = raw.IndexOf('=');
                    if (eq > 0)
                    {
                        string key = raw.Substring(0, eq).Trim();
                        string val = raw.Substring(eq + 1).Trim();
                        defines[key] = val;

                        if (key.Equals("PLATFORM_NAME", StringComparison.OrdinalIgnoreCase))
                            model.PlatformName = val;
                        else if (key.Equals("PLATFORM_GUID", StringComparison.OrdinalIgnoreCase))
                            model.PlatformGuid = val;
                        else if (key.Equals("OUTPUT_DIRECTORY", StringComparison.OrdinalIgnoreCase))
                            model.OutputDirectory = val;
                        else if (key.Equals("FLASH_DEFINITION", StringComparison.OrdinalIgnoreCase))
                            model.FlashDefinition = val;
                        else if (key.Equals("SUPPORTED_ARCHITECTURES", StringComparison.OrdinalIgnoreCase))
                            model.SupportedArchitectures = val;
                    }
                }
                else if (currentSection.StartsWith("Components", StringComparison.OrdinalIgnoreCase))
                {
                    // Skip nested <LibraryClasses> / <Pcds...> overrides inside Component { ... } blocks
                    bool opensBlock = raw.EndsWith("{", StringComparison.Ordinal);
                    if (braceDepth == 0)
                    {
                        string infCandidate = opensBlock ? raw.Substring(0, raw.Length - 1).Trim() : raw;
                        if (infCandidate.EndsWith(".inf", StringComparison.OrdinalIgnoreCase))
                        {
                            string? resolved = ResolveEdk2Path(infCandidate, workspace, packagesPath, currentDir, defines);
                            model.Components.Add(new Edk2ModuleReference
                            {
                                RelativePath = infCandidate,
                                ResolvedPath = resolved,
                                Exists = resolved != null && File.Exists(resolved),
                                SourceDscFile = fullPath,
                                LineNumber = i + 1
                            });
                        }
                    }

                    if (opensBlock)
                        braceDepth++;
                    else if (raw.StartsWith("}", StringComparison.Ordinal) && braceDepth > 0)
                        braceDepth--;
                }
            }
        }

        public static Edk2InfModel ParseInf(string infPath)
        {
            var model = new Edk2InfModel { InfPath = infPath };
            if (string.IsNullOrWhiteSpace(infPath) || !File.Exists(infPath))
                return model;

            string currentSection = string.Empty;
            string[] lines;
            try
            {
                lines = File.ReadAllLines(infPath);
            }
            catch
            {
                return model;
            }

            foreach (string rawLine in lines)
            {
                string line = StripIniComment(rawLine).Trim();
                if (line.Length == 0)
                    continue;

                Match secMatch = SectionHeaderRegex.Match(line);
                if (secMatch.Success)
                {
                    currentSection = secMatch.Groups["name"].Value.Trim();
                    continue;
                }

                string sectionBase = currentSection.Split('.')[0].Trim();
                if (sectionBase.Equals("Defines", StringComparison.OrdinalIgnoreCase))
                {
                    int eq = line.IndexOf('=');
                    if (eq > 0)
                    {
                        string key = line.Substring(0, eq).Trim();
                        string val = line.Substring(eq + 1).Trim();
                        if (key.Equals("BASE_NAME", StringComparison.OrdinalIgnoreCase))
                            model.BaseName = val;
                        else if (key.Equals("MODULE_TYPE", StringComparison.OrdinalIgnoreCase))
                            model.ModuleType = val;
                        else if (key.Equals("FILE_GUID", StringComparison.OrdinalIgnoreCase))
                            model.FileGuid = val;
                        else if (key.Equals("ENTRY_POINT", StringComparison.OrdinalIgnoreCase))
                            model.EntryPoint = val;
                        else if (key.Equals("LIBRARY_CLASS", StringComparison.OrdinalIgnoreCase))
                            model.LibraryClass = val;
                    }
                }
                else if (sectionBase.Equals("Sources", StringComparison.OrdinalIgnoreCase))
                {
                    string src = line.Split('|')[0].Trim();
                    if (src.Length > 0)
                        model.Sources.Add(src);
                }
                else if (sectionBase.Equals("Packages", StringComparison.OrdinalIgnoreCase))
                {
                    model.Packages.Add(line.Split('|')[0].Trim());
                }
                else if (sectionBase.Equals("LibraryClasses", StringComparison.OrdinalIgnoreCase))
                {
                    model.LibraryClasses.Add(line.Split('|')[0].Trim());
                }
                else if (sectionBase.Equals("Protocols", StringComparison.OrdinalIgnoreCase))
                {
                    model.Protocols.Add(line.Split('|')[0].Trim());
                }
                else if (sectionBase.Equals("Guids", StringComparison.OrdinalIgnoreCase))
                {
                    model.Guids.Add(line.Split('|')[0].Trim());
                }
                else if (sectionBase.Equals("Ppis", StringComparison.OrdinalIgnoreCase))
                {
                    model.Ppis.Add(line.Split('|')[0].Trim());
                }
            }

            return model;
        }

        public static string? FindOwningInf(string? filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                return null;

            if (filePath!.EndsWith(".inf", StringComparison.OrdinalIgnoreCase))
                return Path.GetFullPath(filePath);

            string fileName = Path.GetFileName(filePath);
            string? dir = Path.GetDirectoryName(Path.GetFullPath(filePath));

            for (int depth = 0; depth < 3 && !string.IsNullOrEmpty(dir) && Directory.Exists(dir); depth++)
            {
                string[] infs;
                try
                {
                    infs = Directory.GetFiles(dir!, "*.inf", SearchOption.TopDirectoryOnly);
                }
                catch
                {
                    break;
                }

                if (infs.Length > 0)
                {
                    foreach (string inf in infs)
                    {
                        Edk2InfModel parsed = ParseInf(inf);
                        if (parsed.Sources.Any(s => string.Equals(Path.GetFileName(s), fileName, StringComparison.OrdinalIgnoreCase)))
                            return inf;
                    }

                    if (depth == 0 && infs.Length == 1)
                        return infs[0];
                }

                dir = Path.GetDirectoryName(dir);
            }

            return null;
        }

        public static string StripIniComment(string line)
        {
            bool inQuotes = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '"' && (i == 0 || line[i - 1] != '\\'))
                {
                    inQuotes = !inQuotes;
                }
                else if (!inQuotes && c == '#')
                {
                    return line.Substring(0, i);
                }
            }

            return line;
        }
    }
}
