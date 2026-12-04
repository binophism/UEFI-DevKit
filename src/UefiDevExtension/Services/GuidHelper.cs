using System;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace UefiDevExtension.Services
{
    public static class GuidHelper
    {
        private static readonly Regex CStructGuidRegex = new Regex(
            @"\{\s*0x(?<d1>[0-9a-fA-F]{1,8})\s*,\s*0x(?<d2>[0-9a-fA-F]{1,4})\s*,\s*0x(?<d3>[0-9a-fA-F]{1,4})\s*,\s*\{\s*" +
            @"0x(?<b0>[0-9a-fA-F]{1,2})\s*,\s*0x(?<b1>[0-9a-fA-F]{1,2})\s*,\s*0x(?<b2>[0-9a-fA-F]{1,2})\s*,\s*0x(?<b3>[0-9a-fA-F]{1,2})\s*,\s*" +
            @"0x(?<b4>[0-9a-fA-F]{1,2})\s*,\s*0x(?<b5>[0-9a-fA-F]{1,2})\s*,\s*0x(?<b6>[0-9a-fA-F]{1,2})\s*,\s*0x(?<b7>[0-9a-fA-F]{1,2})\s*\}\s*\}",
            RegexOptions.Compiled);

        public static string FormatCStruct(Guid guid)
        {
            byte[] bytes = guid.ToByteArray();
            uint d1 = BitConverter.ToUInt32(bytes, 0);
            ushort d2 = BitConverter.ToUInt16(bytes, 4);
            ushort d3 = BitConverter.ToUInt16(bytes, 6);

            return $"{{ 0x{d1:x8}, 0x{d2:x4}, 0x{d3:x4}, {{ 0x{bytes[8]:x2}, 0x{bytes[9]:x2}, 0x{bytes[10]:x2}, 0x{bytes[11]:x2}, 0x{bytes[12]:x2}, 0x{bytes[13]:x2}, 0x{bytes[14]:x2}, 0x{bytes[15]:x2} }} }}";
        }

        public static string FormatDecDeclaration(string name, Guid guid)
        {
            string varName = FormatGlobalGuidVariableName(name);
            return $"{varName} = {FormatCStruct(guid)}";
        }

        public static string FormatCHeader(string name, Guid guid)
        {
            string macroName = FormatMacroName(name);
            string varName = FormatGlobalGuidVariableName(name);
            return $"#define {macroName} \\\n  {FormatCStruct(guid)}\n\nextern EFI_GUID {varName};";
        }

        public static string FormatCGlobalDefinition(string name, Guid guid)
        {
            string varName = FormatGlobalGuidVariableName(name);
            return $"GLOBAL_REMOVE_IF_UNREFERENCED EFI_GUID {varName} = {FormatCStruct(guid)};";
        }

        public static string FormatRegistry(Guid guid)
        {
            return guid.ToString("D");
        }

        public static string FormatMacroName(string? name)
        {
            string clean = SanitizeIdentifier(name, "MY_PROTOCOL");
            var sb = new StringBuilder();
            for (int i = 0; i < clean.Length; i++)
            {
                char ch = clean[i];
                if (i > 0 && char.IsUpper(ch) && char.IsLower(clean[i - 1]))
                {
                    sb.Append('_');
                }
                sb.Append(char.ToUpperInvariant(ch));
            }

            string upper = sb.ToString();
            if (!upper.EndsWith("_GUID", StringComparison.Ordinal))
            {
                upper += "_GUID";
            }

            return upper;
        }

        public static string FormatGlobalGuidVariableName(string? name)
        {
            string clean = SanitizeIdentifier(name, "MyCustom");
            if (clean.StartsWith("g", StringComparison.Ordinal) && clean.Length > 1 && char.IsUpper(clean[1]))
            {
                return clean.EndsWith("Guid", StringComparison.OrdinalIgnoreCase) ? clean : clean + "Guid";
            }

            string pascal = char.ToUpperInvariant(clean[0]) + (clean.Length > 1 ? clean.Substring(1) : string.Empty);
            if (!pascal.EndsWith("Guid", StringComparison.OrdinalIgnoreCase))
            {
                pascal += "Guid";
            }

            return "g" + pascal;
        }

        /// <summary>
        /// Parses either a standard registry UUID (with or without braces/parens)
        /// or an EDK II C EFI_GUID structure literal.
        /// </summary>
        public static bool TryParseGuid(string? input, out Guid guid)
        {
            guid = Guid.Empty;
            if (string.IsNullOrWhiteSpace(input))
                return false;

            string trimmed = input!.Trim();
            if (Guid.TryParse(trimmed, out guid))
                return true;

            Match match = CStructGuidRegex.Match(trimmed);
            if (!match.Success)
                return false;

            try
            {
                uint d1 = uint.Parse(match.Groups["d1"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                ushort d2 = ushort.Parse(match.Groups["d2"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                ushort d3 = ushort.Parse(match.Groups["d3"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                byte[] tail = new byte[8];
                for (int i = 0; i < 8; i++)
                {
                    tail[i] = byte.Parse(match.Groups["b" + i].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                }

                guid = new Guid((int)d1, (short)d2, (short)d3, tail);
                return true;
            }
            catch
            {
                guid = Guid.Empty;
                return false;
            }
        }

        private static string SanitizeIdentifier(string? raw, string fallback)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return fallback;

            var sb = new StringBuilder();
            foreach (char ch in raw!.Trim())
            {
                if (char.IsLetterOrDigit(ch) || ch == '_')
                    sb.Append(ch);
                else if (char.IsWhiteSpace(ch) || ch == '-')
                    sb.Append('_');
            }

            string result = sb.ToString().Trim('_');
            if (result.Length == 0)
                return fallback;

            if (char.IsDigit(result[0]))
                result = "_" + result;

            return result;
        }
    }
}
