// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using CairoDesktop.Common;

namespace CairoDesktop.Tests.Fixtures
{
    public enum AppNameCanaryKind { Tab, Path, Document, Title, Version }

    public sealed record AppNameCanary(AppNameCanaryKind Kind, string Token, string UnsafeProjection);

    // Test descriptors deliberately retain private fields separately from the naming request.
    // They describe synthetic inputs, never a substitute for native window/shortcut adapters.
    public sealed record SyntheticAppWindow(
        int WindowId, int? ProcessId, bool IsActive, string WindowTitle,
        AppNameInput NamingInput, string ExpectedLabel);

    public sealed record SyntheticAppShortcut(
        string ShortcutText, string LaunchTarget, string Arguments, string Category,
        AppNameInput NamingInput, string ExpectedLabel);

    public static class AppNamePrivacyFixtures
    {
        public static IReadOnlyList<AppNameCanary> Canaries { get; } = Array.AsReadOnly(new[]
        {
            new AppNameCanary(AppNameCanaryKind.Tab, "tab-CANARY", "tab-CANARY-L1 browsing session"),
            new AppNameCanary(AppNameCanaryKind.Path, @"C:\Private\Docs\", @"C:\Private\Docs\path-CANARY-L1\"),
            new AppNameCanary(AppNameCanaryKind.Document, "Budget-private-2026", "Budget-private-2026.xlsx"),
            new AppNameCanary(AppNameCanaryKind.Title, "title-CANARY-L1", "title-CANARY-L1 unrelated window"),
            new AppNameCanary(AppNameCanaryKind.Version, "17.4.2", "Editor version 17.4.2")
        });

        public static IReadOnlyList<SyntheticAppWindow> SameApplicationWindows() => Array.AsReadOnly(
            Canaries.Select((canary, index) => new SyntheticAppWindow(
                100 + index, 42, index == 0, canary.UnsafeProjection,
                new AppNameInput(ExecutableLeaf: "Code.exe"), "Code")).ToArray());

        public static IReadOnlyList<SyntheticAppWindow> MissingMetadataWindows() => Array.AsReadOnly(new[]
        {
            new SyntheticAppWindow(200, null, true, Canaries[0].UnsafeProjection, new AppNameInput(), "Application"),
            new SyntheticAppWindow(201, null, false, Canaries[2].UnsafeProjection,
                new AppNameInput(ProductName: Canaries[1].UnsafeProjection, FileDescription: Canaries[2].UnsafeProjection), "Application"),
            new SyntheticAppWindow(202, 43, false, Canaries[3].UnsafeProjection,
                new AppNameInput("Example.Suite_abc123!Draw", "ApplicationFrameHost.exe", "Draw"), "Draw"),
            new SyntheticAppWindow(203, 43, true, Canaries[0].UnsafeProjection,
                new AppNameInput("Example.Suite_abc123!Write", "ApplicationFrameHost.exe", "Write"), "Write")
        });

        public static IReadOnlyList<SyntheticAppShortcut> Shortcuts() => Array.AsReadOnly(new[]
        {
            new SyntheticAppShortcut(Canaries[2].UnsafeProjection, @"C:\Private\Docs\Code.exe", "--tab-CANARY-L1", "Editors",
                new AppNameInput(ExecutableLeaf: "Code.exe"), "Code"),
            new SyntheticAppShortcut(Canaries[3].UnsafeProjection, @"C:\Private\Docs\unknown.exe", "--tab-CANARY-L1", "Private category",
                new AppNameInput(), "Application"),
            new SyntheticAppShortcut(Canaries[0].UnsafeProjection, "Example.Suite_abc123!Draw", "", "Drawing",
                new AppNameInput("Example.Suite_abc123!Draw", PackagedName: "Draw"), "Draw")
        });

        /// <summary>Checks projected text from any surface, including tooltip and accessibility captures.</summary>
        public static IReadOnlyList<AppNameCanaryKind> FindLeaks(IEnumerable<string> projections)
        {
            if (projections == null) throw new ArgumentNullException(nameof(projections));
            var matches = new HashSet<AppNameCanaryKind>();
            foreach (string text in projections)
            {
                if (text == null) continue;
                foreach (var canary in Canaries)
                    if (text.IndexOf(canary.Token, StringComparison.OrdinalIgnoreCase) >= 0)
                        matches.Add(canary.Kind);
            }
            return Array.AsReadOnly(matches.OrderBy(kind => kind).ToArray());
        }
    }
}
