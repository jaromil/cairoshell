// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace CairoDesktop.Common
{
    /// <summary>
    /// Optional lookup keys and application metadata, never window text or a launch target.
    /// ExecutableLeaf includes the final .exe extension. PackagedName must belong to ExactAumid.
    /// This value describes a naming request; its equality is not application identity.
    /// </summary>
    public sealed record AppNameInput(
        string ExactAumid = null,
        string ExecutableLeaf = null,
        string PackagedName = null,
        string ProductName = null,
        string FileDescription = null)
    {
        // Optional metadata may itself contain private text. Keep generated diagnostics opaque.
        public override string ToString() => nameof(AppNameInput);
    }

    public enum AppNameSource
    {
        Generic,
        UserAumidAlias,
        UserExecutableAlias,
        ShippedAumidAlias,
        ShippedExecutableAlias,
        PackagedName,
        ProductName,
        FileDescription,
        ExecutableStem
    }

    /// <summary>A presentation value. Never use it to authorize, group or deduplicate applications.</summary>
    public sealed record AppNameResult(string Label, AppNameSource Source);

    /// <summary>An owned snapshot: callers cannot mutate aliases after a policy is created.</summary>
    public sealed class AppNameAliases
    {
        public static AppNameAliases Empty { get; } = new AppNameAliases();

        public AppNameAliases(
            IEnumerable<KeyValuePair<string, string>> aumids = null,
            IEnumerable<KeyValuePair<string, string>> executables = null)
        {
            Aumids = Snapshot(aumids, StringComparer.Ordinal, nameof(aumids), false);
            Executables = Snapshot(executables, StringComparer.OrdinalIgnoreCase, nameof(executables), true);
        }

        public IReadOnlyDictionary<string, string> Aumids { get; }
        public IReadOnlyDictionary<string, string> Executables { get; }

        private static IReadOnlyDictionary<string, string> Snapshot(
            IEnumerable<KeyValuePair<string, string>> entries, StringComparer comparer, string location, bool executable)
        {
            var copy = new Dictionary<string, string>(comparer);
            if (entries != null)
            {
                int index = 0;
                foreach (var entry in entries)
                {
                    if (!AppNameText.TryKey(entry.Key, executable, out var key) ||
                        !AppNameText.TryNormalize(entry.Value, out var label) ||
                        (!executable && string.Equals(key, label, StringComparison.Ordinal)))
                        throw new ArgumentException($"Invalid alias at {location}[{index}].", location);
                    if (!copy.TryAdd(key, label))
                        throw new ArgumentException($"Duplicate alias at {location}[{index}].", location);
                    index++;
                }
            }
            return new ReadOnlyDictionary<string, string>(copy);
        }
    }

    /// <summary>Pure naming policy shared by AppGrabber and Taskbar through Common.</summary>
    public sealed class AppNameResolver
    {
        public static AppNameAliases ShippedAliases { get; } = new AppNameAliases(executables:
            new Dictionary<string, string>
            {
                ["explorer.exe"] = "Explorer",
                ["Code.exe"] = "Code",
                ["firefox.exe"] = "Firefox",
                ["chrome.exe"] = "Chrome",
                ["msedge.exe"] = "Edge",
                ["WindowsTerminal.exe"] = "Terminal",
                ["WINWORD.EXE"] = "Word",
                ["EXCEL.EXE"] = "Excel",
                ["POWERPNT.EXE"] = "PowerPoint"
            });

        private readonly AppNameAliases userAliases;
        private readonly AppNameAliases shippedAliases;
        private readonly string genericLabel;

        private static readonly HashSet<string> SharedHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ApplicationFrameHost.exe", "RuntimeBroker.exe", "rundll32.exe", "dllhost.exe", "svchost.exe",
            "wwahost.exe", "msedgewebview2.exe", "dotnet.exe", "java.exe", "javaw.exe", "wscript.exe", "cscript.exe"
        };

        public AppNameResolver(AppNameAliases userAliases = null, string genericLabel = "Application")
            : this(userAliases, ShippedAliases, genericLabel)
        {
        }

        // Explicit immutable tables keep the policy independent of platform/configuration discovery.
        internal AppNameResolver(AppNameAliases userAliases, AppNameAliases shippedAliases, string genericLabel)
        {
            this.userAliases = userAliases ?? AppNameAliases.Empty;
            this.shippedAliases = shippedAliases ?? AppNameAliases.Empty;
            this.genericLabel = AppNameText.TryNormalize(genericLabel, out var safeGeneric, true) ? safeGeneric : "Application";
        }

        public AppNameResult Resolve(AppNameInput input)
        {
            ArgumentNullException.ThrowIfNull(input);
            AppNameText.TryKey(input.ExactAumid, false, out var aumid);
            AppNameText.TryKey(input.ExecutableLeaf, true, out var executable);
            bool host = executable != null && SharedHosts.Contains(executable);
            if (aumid != null && userAliases.Aumids.TryGetValue(aumid, out var label))
                return new AppNameResult(label, AppNameSource.UserAumidAlias);
            if (!host && executable != null && userAliases.Executables.TryGetValue(executable, out label))
                return new AppNameResult(label, AppNameSource.UserExecutableAlias);
            if (aumid != null && shippedAliases.Aumids.TryGetValue(aumid, out label))
                return new AppNameResult(label, AppNameSource.ShippedAumidAlias);
            if (!host && executable != null && shippedAliases.Executables.TryGetValue(executable, out label))
                return new AppNameResult(label, AppNameSource.ShippedExecutableAlias);

            bool Candidate(string value, out string safe) =>
                AppNameText.TryNormalize(value, out safe) && !string.Equals(safe, aumid, StringComparison.Ordinal);
            if (aumid != null && Candidate(input.PackagedName, out label))
                return new AppNameResult(label, AppNameSource.PackagedName);
            if (!host && Candidate(input.ProductName, out label))
                return new AppNameResult(label, AppNameSource.ProductName);
            if (!host && Candidate(input.FileDescription, out label))
                return new AppNameResult(label, AppNameSource.FileDescription);
            if (!host && executable != null && Candidate(executable.Substring(0, executable.Length - 4), out label))
                return new AppNameResult(label, AppNameSource.ExecutableStem);
            return new AppNameResult(genericLabel, AppNameSource.Generic);
        }
    }
}
