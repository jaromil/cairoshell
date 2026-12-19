// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace CairoDesktop.Common
{
    /// <summary>One fail-closed grammar for aliases, runtime metadata, stems and generic text.</summary>
    internal static class AppNameText
    {
        internal const int MaximumTextElements = 48;
        private static readonly HashSet<string> Generic = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Application", "App", "Unknown", "Unknown Application", "N/A", "None", "Default",
            "Version", "Product Name", "File Description", "Null", "Undefined",
            "Microsoft Office", "Office", "Microsoft 365", "Microsoft Windows", "Windows",
            "Microsoft Windows Operating System", "Windows Operating System", "Microsoft Corporation",
            "Application Frame Host", "ApplicationFrameHost", "Runtime Broker", "RuntimeBroker",
            "Windows Host Process", "Host Process for Windows Services", "Windows Command Processor",
            "Windows PowerShell", "PowerShell", ".NET Host", "Java", "Java Platform SE binary",
            "Windows Script Host", "COM Surrogate", "dllhost", "rundll32", "svchost", "wwahost"
        };

        private static readonly Regex Architecture = new Regex(@"(?:\s+|[-_])\(?(?:x64|x86|64-bit|32-bit)\)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex VersionSuffix = new Regex(@"(?:\s+|[-_])\(?(?:v(?:ersion)?\s*\d+(?:\.\d+){0,3}|\d+(?:\.\d+){1,3})\)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        // Token boundaries include brackets and punctuation, without matching inside brand words.
        private static readonly Regex Version = new Regex(@"\d+\.\d+|^\d+$|(?<![\p{L}\p{N}])(?:v(?:ersion)?\s*\d+(?:\.\d+)*(?:(?:alpha|beta|rc)\d*)?|x64|x86|64-bit|32-bit)(?![\p{L}\p{N}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex GenericSuite = new Regex(@"^(?:Microsoft Office|Office|Microsoft Windows|Windows|Microsoft 365)(?:\s+v?\d+(?:\.\d+)*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Document = new Regex(@"\.(?:exe|dll|lnk|doc[xm]?|xls[xmb]?|ppt[xm]?|pdf|txt|rtf|csv|odt|ods|odp|html?|json|xml|toml|zip|png|jpe?g|eml|msg|md|ya?ml)(?![\p{L}\p{N}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static bool HasUnsafeUnicode(string value)
        {
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (char.IsHighSurrogate(c))
                {
                    int start = i;
                    if (i + 1 >= value.Length || !char.IsLowSurrogate(value[++i])) return true;
                    if (CharUnicodeInfo.GetUnicodeCategory(value, start) == UnicodeCategory.Format) return true;
                    continue;
                }
                if (char.IsLowSurrogate(c) || char.IsControl(c) || c == '\ufffd' ||
                    (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.Format && c != '\u200c' && c != '\u200d'))
                    return true;
            }
            return false;
        }

        internal static bool TryKey(string value, bool executable, out string key)
        {
            key = null;
            if (string.IsNullOrWhiteSpace(value) || value.Length > 256 || HasUnsafeUnicode(value) ||
                value.IndexOfAny(new[] { '/', '\\', ':', '"', '<', '>', '|', '?', '*' }) >= 0)
                return false;
            if (value != value.Trim() || (!executable && Array.Exists(value.ToCharArray(), char.IsWhiteSpace))) return false;
            if (executable && (!value.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || value.Length <= 4 ||
                value.Contains(" --", StringComparison.Ordinal) || value.Contains(" -", StringComparison.Ordinal))) return false;
            key = value.Normalize(NormalizationForm.FormC);
            return true;
        }

        internal static bool TryNormalize(string value, out string label, bool genericFallback = false)
        {
            label = null;
            if (string.IsNullOrWhiteSpace(value) || value.Length > 1024 || HasUnsafeUnicode(value)) return false;
            var normalized = Regex.Replace(value.Normalize(NormalizationForm.FormC), @"\s+", " ").Trim();
            // Validate before suffix handling, so it cannot hide a private path, document or command.
            if (UnsafeSyntax(normalized)) return false;
            string prior;
            do
            {
                prior = normalized;
                normalized = VersionSuffix.Replace(Architecture.Replace(normalized, ""), "").Trim();
            } while (prior != normalized);
            string genericName = Regex.Replace(normalized, "[®™©]", "");
            if (UnsafeSyntax(normalized) || Version.IsMatch(normalized) ||
                ((Generic.Contains(genericName) || GenericSuite.IsMatch(genericName)) && !(genericFallback && normalized == "Application")) ||
                new StringInfo(normalized).LengthInTextElements > MaximumTextElements ||
                !ContainsLetter(normalized)) return false;
            label = normalized;
            return true;
        }

        private static bool UnsafeSyntax(string text) =>
            text.IndexOfAny(new[] { '/', '\\', ':', '"', '<', '>', '|', '?', '*', '@', '!', '=', ';', '$', '%', '&', '`', '{', '}' }) >= 0 ||
            text.StartsWith('-') || text.Contains(" --", StringComparison.Ordinal) || text.Contains(" -", StringComparison.Ordinal) || Document.IsMatch(text);

        private static bool ContainsLetter(string text)
        {
            foreach (var rune in text.EnumerateRunes())
                if (Rune.IsLetter(rune)) return true;
            return false;
        }
    }
}
