using System;
using System.IO;
using System.Text.RegularExpressions;

namespace UefiDevExtension.Services
{
    public enum BuildDiagnosticSeverity
    {
        Error,
        Warning,
        Message
    }

    public sealed class BuildDiagnostic
    {
        public BuildDiagnosticSeverity Severity { get; set; }
        public string? FilePath { get; set; }
        public int Line { get; set; } // 1-based (0 if unspecified)
        public int Column { get; set; } // 1-based (0 if unspecified)
        public string Code { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
    }

    public static class BuildDiagnosticParser
    {
        // MSVC cl.exe / EDK II GenFds / build.py: path(line[,col]): error|warning|fatal error CODE: msg
        private static readonly Regex MsvcOrEdkLineRegex = new Regex(
            @"^(?:\[STDERR\]\s*)?(?<file>(?:[a-zA-Z]:\\|\\\\|\.?\\|/?)[^()<>""|?*\r\n]+?)\((?<line>\d+)(?:,(?<col>\d+))?\)\s*:\s*(?<kind>fatal error|error|warning)\s*(?<code>[A-Za-z]*\d+[A-Za-z0-9]*)?\s*:\s*(?<msg>.+)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        // NASM: path:line: error|warning: msg
        private static readonly Regex NasmRegex = new Regex(
            @"^(?:\[STDERR\]\s*)?(?<file>(?:[a-zA-Z]:\\)?[^:\r\n]+\.(?:nasm|asm|inc|s|S)):(?<line>\d+):\s*(?<kind>error|warning|fatal)\s*:\s*(?<msg>.+)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        // EDK II build.py / GenFw / GenFds summary errors without (line)
        // e.g. "build.py... : error F002: ..." or "GenFw: ERROR 3000: ..." or "LINK : fatal error LNK1181: ..."
        private static readonly Regex ToolSummaryRegex = new Regex(
            @"^(?:\[STDERR\]\s*)?(?<tool>[A-Za-z0-9_.\-\/\\]+\.(?:py|exe)|build\.py\.\.\.|LINK|NMAKE|GenFw|GenFds|GenSec|BPDG|VfrCompile)\s*:\s*(?<kind>fatal error|error|warning)\s*(?<code>[A-Za-z]*\d+[A-Za-z0-9]*)?\s*:\s*(?<msg>.+)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        // IASL style: "D:\path\Dsdt.asl   123: Method (FOO)" followed by "Error    6126 - syntax error"
        // or single-line "Error    6126 - ..."
        private static readonly Regex IaslDiagnosticRegex = new Regex(
            @"^(?:\[STDERR\]\s*)?(?<kind>Error|Warning|Remark)\s+(?<code>\d{4})\s*-\s*(?<msg>.+)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        // Standalone IASL source header line: "D:\edk2\...\Dsdt.dsl   123: ..."
        private static readonly Regex IaslLocationRegex = new Regex(
            @"^(?:\[STDERR\]\s*)?(?<file>(?:[a-zA-Z]:\\)[^\r\n]+?\.(?:asl|dsl))\s+(?<line>\d+)\s*:",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public static BuildDiagnostic? ParseLine(
            string? rawLine,
            string? workspace = null,
            string? packagesPath = null,
            string? pendingIaslFile = null,
            int pendingIaslLine = 0)
        {
            if (string.IsNullOrWhiteSpace(rawLine))
                return null;

            string line = rawLine!.Trim();

            Match msvc = MsvcOrEdkLineRegex.Match(line);
            if (msvc.Success)
            {
                string kind = msvc.Groups["kind"].Value;
                string file = ResolvePath(msvc.Groups["file"].Value.Trim(), workspace, packagesPath);
                int.TryParse(msvc.Groups["line"].Value, out int lineNo);
                int.TryParse(msvc.Groups["col"].Value, out int colNo);
                return new BuildDiagnostic
                {
                    Severity = MapSeverity(kind),
                    FilePath = file,
                    Line = lineNo,
                    Column = colNo,
                    Code = msvc.Groups["code"].Value.Trim(),
                    Message = msvc.Groups["msg"].Value.Trim()
                };
            }

            Match nasm = NasmRegex.Match(line);
            if (nasm.Success)
            {
                string file = ResolvePath(nasm.Groups["file"].Value.Trim(), workspace, packagesPath);
                int.TryParse(nasm.Groups["line"].Value, out int lineNo);
                return new BuildDiagnostic
                {
                    Severity = MapSeverity(nasm.Groups["kind"].Value),
                    FilePath = file,
                    Line = lineNo,
                    Column = 0,
                    Code = "NASM",
                    Message = nasm.Groups["msg"].Value.Trim()
                };
            }

            Match iasl = IaslDiagnosticRegex.Match(line);
            if (iasl.Success)
            {
                return new BuildDiagnostic
                {
                    Severity = MapSeverity(iasl.Groups["kind"].Value),
                    FilePath = pendingIaslFile,
                    Line = pendingIaslLine,
                    Column = 0,
                    Code = "IASL" + iasl.Groups["code"].Value.Trim(),
                    Message = iasl.Groups["msg"].Value.Trim()
                };
            }

            Match tool = ToolSummaryRegex.Match(line);
            if (tool.Success)
            {
                string toolName = tool.Groups["tool"].Value.Trim();
                return new BuildDiagnostic
                {
                    Severity = MapSeverity(tool.Groups["kind"].Value),
                    FilePath = null,
                    Line = 0,
                    Column = 0,
                    Code = string.IsNullOrEmpty(tool.Groups["code"].Value) ? toolName : tool.Groups["code"].Value.Trim(),
                    Message = $"{toolName}: {tool.Groups["msg"].Value.Trim()}"
                };
            }

            return null;
        }

        public static bool TryMatchIaslLocation(string? rawLine, out string file, out int lineNumber)
        {
            file = string.Empty;
            lineNumber = 0;
            if (string.IsNullOrWhiteSpace(rawLine))
                return false;

            Match match = IaslLocationRegex.Match(rawLine!.Trim());
            if (!match.Success)
                return false;

            file = match.Groups["file"].Value.Trim();
            int.TryParse(match.Groups["line"].Value, out lineNumber);
            return lineNumber > 0;
        }

        private static BuildDiagnosticSeverity MapSeverity(string kind)
        {
            if (kind.IndexOf("warning", StringComparison.OrdinalIgnoreCase) >= 0)
                return BuildDiagnosticSeverity.Warning;
            if (kind.IndexOf("remark", StringComparison.OrdinalIgnoreCase) >= 0)
                return BuildDiagnosticSeverity.Message;
            return BuildDiagnosticSeverity.Error;
        }

        private static string ResolvePath(string rawPath, string? workspace, string? packagesPath)
        {
            string normalized = rawPath.Replace('/', Path.DirectorySeparatorChar);
            if (Path.IsPathRooted(normalized))
                return normalized;

            if (!string.IsNullOrWhiteSpace(workspace))
            {
                string candidate = Path.Combine(workspace, normalized);
                if (File.Exists(candidate))
                    return candidate;
            }

            if (!string.IsNullOrWhiteSpace(packagesPath))
            {
                foreach (string root in packagesPath!.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string candidate = Path.Combine(root.Trim(), normalized);
                    if (File.Exists(candidate))
                        return candidate;
                }
            }

            return !string.IsNullOrWhiteSpace(workspace)
                ? Path.Combine(workspace, normalized)
                : normalized;
        }
    }
}
