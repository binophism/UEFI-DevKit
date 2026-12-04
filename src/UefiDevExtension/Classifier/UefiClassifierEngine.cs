using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace UefiDevExtension.Classifier
{
    public enum UefiTokenKind
    {
        SectionHeader,
        Preprocessor,
        Directive,
        Comment,
        String,
        Guid,
        Macro,
        Pcd,
        Number,
        Keyword
    }

    public readonly struct UefiToken
    {
        public UefiToken(int start, int length, UefiTokenKind kind)
        {
            Start = start;
            Length = length;
            Kind = kind;
        }

        public int Start { get; }
        public int Length { get; }
        public UefiTokenKind Kind { get; }
    }

    public static class UefiClassifierEngine
    {
        private static readonly Regex SectionRegex = new Regex(@"^\s*(\[[^\]\r\n]+\])", RegexOptions.Compiled);
        private static readonly Regex IniPreprocessorRegex = new Regex(@"^\s*(!include|!ifdef|!ifndef|!elseif|!if|!else|!endif|!error|DEFINE|EDK_GLOBAL)\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex CPreprocessorRegex = new Regex(@"^\s*(#\s*(?:include|define|ifdef|ifndef|if|elif|else|endif|pragma))\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex UniDirectiveRegex = new Regex(@"(#(?:string|language|include|ifdef|ifndef|else|endif|pragma))\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex UuidRegex = new Regex(@"^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\b", RegexOptions.Compiled);
        private static readonly Regex CStructGuidRegex = new Regex(@"^\{\s*0x[0-9a-fA-F]+(?:\s*,\s*0x[0-9a-fA-F]+)+\s*(?:,\s*\{\s*0x[0-9a-fA-F]+(?:\s*,\s*0x[0-9a-fA-F]+)+\s*\})?\s*\}", RegexOptions.Compiled);
        private static readonly Regex MacroRegex = new Regex(@"^\$\([A-Za-z0-9_]+\)", RegexOptions.Compiled);
        private static readonly Regex PcdRegex = new Regex(@"^g[A-Za-z0-9_]*Guid\.[A-Za-z0-9_]+", RegexOptions.Compiled);
        private static readonly Regex HexNumberRegex = new Regex(@"^0[xX][0-9a-fA-F]+\b", RegexOptions.Compiled);
        private static readonly Regex DecNumberRegex = new Regex(@"^\d+\b", RegexOptions.Compiled);
        private static readonly Regex IdentifierRegex = new Regex(@"^[A-Za-z_][A-Za-z0-9_]*", RegexOptions.Compiled);

        private static readonly HashSet<string> IniKeywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "INF_VERSION", "BASE_NAME", "FILE_GUID", "MODULE_TYPE", "VERSION_STRING",
            "ENTRY_POINT", "UNLOAD_IMAGE", "CONSTRUCTOR", "DESTRUCTOR", "LIBRARY_CLASS",
            "PACKAGE_NAME", "PACKAGE_GUID", "PACKAGE_VERSION", "VALID_ARCHITECTURES",
            "DEC_SPECIFICATION", "DSC_SPECIFICATION", "FDF_SPECIFICATION",
            "PLATFORM_NAME", "PLATFORM_GUID", "PLATFORM_VERSION", "OUTPUT_DIRECTORY",
            "SUPPORTED_ARCHITECTURES", "BUILD_TARGETS", "SKUID_IDENTIFIER", "FLASH_DEFINITION",
            "BUILD_NUMBER", "PCD_INFO_GENERATION", "FIX_LOAD_TOP_MEMORY_ADDRESS",
            "TRUE", "FALSE", "COMMON", "SEC", "PEI_CORE", "PEIM", "DXE_CORE", "DXE_DRIVER",
            "DXE_RUNTIME_DRIVER", "DXE_SMM_DRIVER", "DXE_SAL_DRIVER", "UEFI_DRIVER", "UEFI_APPLICATION",
            "USER_DEFINED", "MM_STANDALONE", "MM_CORE_STANDALONE", "HOST_APPLICATION",
            "BASE", "AND", "OR", "NOT", "BEFORE", "AFTER", "SOR",
            "MSFT", "GCC", "CLANGPDB", "CLANGDWARF", "DEBUG", "RELEASE", "NOOPT",
            "X64", "IA32", "ARM", "AARCH64", "RISCV64", "LOONGARCH64", "EBC"
        };

        private static readonly HashSet<string> FdfKeywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "FD", "FV", "Rule", "SET", "FILE", "INF", "SECTION", "RAW", "PE32", "DXE_DEPEX",
            "PEI_DEPEX", "SMM_DEPEX", "UI", "VER", "FV_IMAGE", "Capsule", "FREEFORM", "DRIVER",
            "APPLICATION", "APRIORI", "DATA", "SUBTYPE_GUID", "COMPRESS", "PI_STD", "PI_NONE",
            "GUIDED", "ENCAPSULATION", "TE", "PIC", "ALIGN", "TRUE", "FALSE", "DEFINE", "ErasePolarity",
            "BlockSize", "NumBlocks", "BaseAddress", "Size"
        };

        private static readonly HashSet<string> VfrKeywords = new HashSet<string>(StringComparer.Ordinal)
        {
            "formset", "endformset", "form", "endform", "formmap", "endformmap",
            "guid", "title", "help", "classguid", "class", "subclass", "oneof", "endoneof",
            "option", "flags", "value", "key", "checkbox", "endcheckbox", "numeric", "endnumeric",
            "string", "endstring", "password", "endpassword", "date", "enddate", "time", "endtime",
            "orderedlist", "endorderedlist", "goto", "text", "subtitle", "endsubtitle", "label",
            "grayoutif", "suppressif", "disableif", "inconsistentif", "warningif", "nosubmitif",
            "ideqval", "ideqvallist", "ideqwid", "questionref", "pushthis", "endif", "resetbutton",
            "reset_button", "default", "defaultstore", "step", "minimum", "maximum", "minsize",
            "maxsize", "varstore", "efivarstore", "namevaluevarstore", "varid", "prompt",
            "image", "animation", "modal", "refresh", "timeout", "TRUE", "FALSE", "AND", "OR", "NOT"
        };

        private static readonly HashSet<string> AslKeywords = new HashSet<string>(StringComparer.Ordinal)
        {
            "DefinitionBlock", "Device", "Scope", "Method", "Name", "Return", "Field",
            "OperationRegion", "BankField", "IndexField", "Package", "If", "Else", "ElseIf",
            "While", "Break", "Continue", "Store", "Buffer", "ThermalZone", "Processor",
            "PowerResource", "Mutex", "Event", "External", "CreateByteField", "CreateWordField",
            "CreateDWordField", "CreateQWordField", "CreateBitField", "CreateField",
            "Notify", "Acquire", "Release", "Reset", "Signal", "Wait", "Sleep", "Stall",
            "And", "Or", "Xor", "Not", "ShiftLeft", "ShiftRight", "Add", "Subtract", "Multiply", "Divide",
            "LAnd", "LOr", "LNot", "LEqual", "LGreater", "LLess", "LNotEqual",
            "Local0", "Local1", "Local2", "Local3", "Local4", "Local5", "Local6", "Local7",
            "Arg0", "Arg1", "Arg2", "Arg3", "Arg4", "Arg5", "Arg6", "Zero", "One", "Ones",
            "Serialized", "NotSerialized", "SystemMemory", "SystemIO", "PCI_Config", "EmbeddedControl",
            "ByteAcc", "WordAcc", "DWordAcc", "QWordAcc", "AnyAcc", "NoLock", "Lock", "Preserve",
            "WriteAsOnes", "WriteAsZeros", "ResourceTemplate", "ToUUID", "EisaId", "Unicode"
        };

        private static readonly HashSet<string> UniKeywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "en-US", "en", "fr-FR", "de-DE", "zh-Hans", "ja-JP", "ko-KR", "ru-RU"
        };

        public static bool SupportsBlockComments(string contentTypeName) =>
            string.Equals(contentTypeName, "edk2-vfr", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(contentTypeName, "uefi-asl", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(contentTypeName, "edk2-uni", StringComparison.OrdinalIgnoreCase);

        public static bool SupportsHashComments(string contentTypeName) =>
            !string.Equals(contentTypeName, "edk2-uni", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(contentTypeName, "edk2-vfr", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(contentTypeName, "uefi-asl", StringComparison.OrdinalIgnoreCase);

        public static bool IsIniFamily(string contentTypeName) =>
            string.Equals(contentTypeName, "edk2-inf", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(contentTypeName, "edk2-dec", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(contentTypeName, "edk2-dsc", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(contentTypeName, "edk2-fdf", StringComparison.OrdinalIgnoreCase);

        public static IReadOnlyList<UefiToken> TokenizeLine(string text, string contentTypeName, ref bool inBlockComment)
        {
            var tokens = new List<UefiToken>();
            if (string.IsNullOrEmpty(text))
                return tokens;

            bool supportsBlock = SupportsBlockComments(contentTypeName);
            bool supportsHash = SupportsHashComments(contentTypeName);
            bool isIni = IsIniFamily(contentTypeName);
            bool isUni = string.Equals(contentTypeName, "edk2-uni", StringComparison.OrdinalIgnoreCase);
            bool isFdf = string.Equals(contentTypeName, "edk2-fdf", StringComparison.OrdinalIgnoreCase);
            bool isVfr = string.Equals(contentTypeName, "edk2-vfr", StringComparison.OrdinalIgnoreCase);
            bool isAsl = string.Equals(contentTypeName, "uefi-asl", StringComparison.OrdinalIgnoreCase);

            int pos = 0;
            int len = text.Length;

            if (inBlockComment && supportsBlock)
            {
                int closeIdx = text.IndexOf("*/", StringComparison.Ordinal);
                if (closeIdx < 0)
                {
                    tokens.Add(new UefiToken(0, len, UefiTokenKind.Comment));
                    return tokens;
                }

                int commentEnd = closeIdx + 2;
                tokens.Add(new UefiToken(0, commentEnd, UefiTokenKind.Comment));
                inBlockComment = false;
                pos = commentEnd;
            }

            // Section headers in INF/DEC/DSC/FDF (only when not resuming a block comment)
            if (pos == 0 && isIni)
            {
                Match sec = SectionRegex.Match(text);
                if (sec.Success)
                {
                    Group g = sec.Groups[1];
                    tokens.Add(new UefiToken(g.Index, g.Length, UefiTokenKind.SectionHeader));
                    pos = g.Index + g.Length;
                }
                else
                {
                    Match prep = IniPreprocessorRegex.Match(text);
                    if (prep.Success)
                    {
                        Group g = prep.Groups[1];
                        tokens.Add(new UefiToken(g.Index, g.Length, UefiTokenKind.Preprocessor));
                        pos = g.Index + g.Length;
                    }
                }
            }
            else if (pos == 0 && (isVfr || isAsl))
            {
                Match cPrep = CPreprocessorRegex.Match(text);
                if (cPrep.Success)
                {
                    Group g = cPrep.Groups[1];
                    tokens.Add(new UefiToken(g.Index, g.Length, UefiTokenKind.Preprocessor));
                    pos = g.Index + g.Length;
                }
            }

            while (pos < len)
            {
                char ch = text[pos];

                if (char.IsWhiteSpace(ch))
                {
                    pos++;
                    continue;
                }

                // Line comments: // (all formats) or # (INI family)
                if (ch == '/' && pos + 1 < len && text[pos + 1] == '/')
                {
                    tokens.Add(new UefiToken(pos, len - pos, UefiTokenKind.Comment));
                    break;
                }

                if (supportsBlock && ch == '/' && pos + 1 < len && text[pos + 1] == '*')
                {
                    int closeIdx = text.IndexOf("*/", pos + 2, StringComparison.Ordinal);
                    if (closeIdx < 0)
                    {
                        tokens.Add(new UefiToken(pos, len - pos, UefiTokenKind.Comment));
                        inBlockComment = true;
                        break;
                    }

                    int commentLen = (closeIdx + 2) - pos;
                    tokens.Add(new UefiToken(pos, commentLen, UefiTokenKind.Comment));
                    pos += commentLen;
                    continue;
                }

                if (ch == '#')
                {
                    if (isUni)
                    {
                        Match uniDir = UniDirectiveRegex.Match(text, pos);
                        if (uniDir.Success && uniDir.Index == pos)
                        {
                            tokens.Add(new UefiToken(pos, uniDir.Length, UefiTokenKind.Directive));
                            pos += uniDir.Length;
                            continue;
                        }
                    }
                    else if (supportsHash)
                    {
                        tokens.Add(new UefiToken(pos, len - pos, UefiTokenKind.Comment));
                        break;
                    }
                }

                // String literal (supports L"..." wide string in VFR/UNI/C as well)
                if (ch == '"' || ((ch == 'L' || ch == 'l') && pos + 1 < len && text[pos + 1] == '"'))
                {
                    int start = pos;
                    if (ch != '"')
                        pos++; // skip L
                    pos++; // skip opening "
                    while (pos < len)
                    {
                        if (text[pos] == '\\' && pos + 1 < len)
                        {
                            pos += 2;
                            continue;
                        }
                        if (text[pos] == '"')
                        {
                            pos++;
                            break;
                        }
                        pos++;
                    }
                    tokens.Add(new UefiToken(start, pos - start, UefiTokenKind.String));
                    continue;
                }

                // EDK II macro $(...)
                if (ch == '$' && pos + 1 < len && text[pos + 1] == '(')
                {
                    string slice = text.Substring(pos);
                    Match macro = MacroRegex.Match(slice);
                    if (macro.Success)
                    {
                        tokens.Add(new UefiToken(pos, macro.Length, UefiTokenKind.Macro));
                        pos += macro.Length;
                        continue;
                    }
                }

                // C struct GUID { 0x..., 0x..., ... }
                if (ch == '{')
                {
                    string slice = text.Substring(pos);
                    Match cguid = CStructGuidRegex.Match(slice);
                    if (cguid.Success)
                    {
                        tokens.Add(new UefiToken(pos, cguid.Length, UefiTokenKind.Guid));
                        pos += cguid.Length;
                        continue;
                    }
                }

                // Registry GUID (starts with hex char)
                if (IsHexDigit(ch) && pos + 35 < len && text[pos + 8] == '-')
                {
                    string slice = text.Substring(pos, Math.Min(36, len - pos));
                    Match uuid = UuidRegex.Match(slice);
                    if (uuid.Success && (pos + uuid.Length == len || !IsWordChar(text[pos + uuid.Length])))
                    {
                        tokens.Add(new UefiToken(pos, uuid.Length, UefiTokenKind.Guid));
                        pos += uuid.Length;
                        continue;
                    }
                }

                // Numbers (Hex or Decimal)
                if (char.IsDigit(ch))
                {
                    string slice = text.Substring(pos);
                    Match hex = HexNumberRegex.Match(slice);
                    if (hex.Success)
                    {
                        tokens.Add(new UefiToken(pos, hex.Length, UefiTokenKind.Number));
                        pos += hex.Length;
                        continue;
                    }

                    Match dec = DecNumberRegex.Match(slice);
                    if (dec.Success)
                    {
                        tokens.Add(new UefiToken(pos, dec.Length, UefiTokenKind.Number));
                        pos += dec.Length;
                        continue;
                    }
                }

                // PCDs & Identifiers/Keywords
                if (char.IsLetter(ch) || ch == '_')
                {
                    string slice = text.Substring(pos);

                    if (ch == 'g')
                    {
                        Match pcd = PcdRegex.Match(slice);
                        if (pcd.Success)
                        {
                            tokens.Add(new UefiToken(pos, pcd.Length, UefiTokenKind.Pcd));
                            pos += pcd.Length;
                            continue;
                        }
                    }

                    Match id = IdentifierRegex.Match(slice);
                    if (id.Success)
                    {
                        string word = id.Value;
                        if (IsKeywordForContentType(word, isIni, isFdf, isVfr, isAsl, isUni))
                        {
                            tokens.Add(new UefiToken(pos, word.Length, UefiTokenKind.Keyword));
                        }
                        pos += word.Length;
                        continue;
                    }
                }

                pos++;
            }

            return tokens;
        }

        private static bool IsKeywordForContentType(string word, bool isIni, bool isFdf, bool isVfr, bool isAsl, bool isUni)
        {
            if (isIni && IniKeywords.Contains(word))
                return true;
            if (isFdf && FdfKeywords.Contains(word))
                return true;
            if (isVfr && VfrKeywords.Contains(word))
                return true;
            if (isAsl && AslKeywords.Contains(word))
                return true;
            if (isUni && UniKeywords.Contains(word))
                return true;
            return false;
        }

        private static bool IsHexDigit(char c) =>
            (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');

        private static bool IsWordChar(char c) =>
            char.IsLetterOrDigit(c) || c == '_';
    }
}
