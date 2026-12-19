// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using CairoDesktop.Common;
using CairoDesktop.Tests.Fixtures;
using Xunit;

namespace CairoDesktop.Tests
{
    public sealed class AppNamePrivacyTests
    {
        public static IEnumerable<object[]> CanaryExamples => AppNamePrivacyFixtures.Canaries.Select(c => new object[] { c.Kind, c.UnsafeProjection });

        [Theory]
        [MemberData(nameof(CanaryExamples))]
        public void MatcherDetectsEachDeliberatelyUnsafeProjection(AppNameCanaryKind expected, string unsafeText)
        {
            Assert.Equal(new[] { expected }, AppNamePrivacyFixtures.FindLeaks(new[] { unsafeText }));
            Assert.Equal(new[] { expected }, AppNamePrivacyFixtures.FindLeaks(new[] { unsafeText.ToUpperInvariant() }));
        }

        [Theory]
        [InlineData("7-Zip")]
        [InlineData("1Password")]
        [InlineData("Code")]
        [InlineData("应用程序")]
        [InlineData("محرر")]
        public void MatcherPermitsSafeNumericAndLocalizedBrands(string brand)
        {
            Assert.Empty(AppNamePrivacyFixtures.FindLeaks(new[] { brand }));
            Assert.Equal(brand, new AppNameResolver().Resolve(new AppNameInput(ProductName: brand)).Label);
        }

        [Fact]
        public void SameAppWindowsHaveUnrelatedTitlesAndStableNamesAcrossActivityAndGroupSize()
        {
            var windows = AppNamePrivacyFixtures.SameApplicationWindows();
            Assert.Equal(5, windows.Select(w => w.WindowTitle).Distinct().Count());
            Assert.Contains(windows, w => w.IsActive);
            Assert.Contains(windows, w => !w.IsActive);
            Assert.Single(windows.Select(w => w.ProcessId).Distinct());
            foreach (int count in new[] { 1, 2, windows.Count })
            {
                var subset = windows.Take(count).ToArray();
                var labels = ProjectWindows(subset);
                Assert.Empty(AppNamePrivacyFixtures.FindLeaks(labels));
                Assert.Equal(subset.Select(w => w.ExpectedLabel), labels);
            }
        }

        [Fact]
        public void ShortcutTextAndLaunchActionsCannotBecomeApplicationLabels()
        {
            var shortcuts = AppNamePrivacyFixtures.Shortcuts();
            var labels = ProjectShortcuts(shortcuts);
            Assert.Empty(AppNamePrivacyFixtures.FindLeaks(labels));
            Assert.Equal(shortcuts.Select(s => s.ExpectedLabel), labels);
            Assert.Equal(@"C:\Private\Docs\Code.exe", shortcuts[0].LaunchTarget);
            Assert.Equal("--tab-CANARY-L1", shortcuts[0].Arguments);
            Assert.Equal("Private category", shortcuts[1].Category);
        }

        [Fact]
        public void MissingIdentityAndUnsafeMetadataRemainSafeWithoutAProcess()
        {
            var resolver = new AppNameResolver();
            foreach (var window in AppNamePrivacyFixtures.MissingMetadataWindows())
            {
                var result = resolver.Resolve(window.NamingInput);
                Assert.Equal(window.ExpectedLabel, result.Label);
                Assert.Empty(AppNamePrivacyFixtures.FindLeaks(new[] { result.Label, window.NamingInput.ToString() }));
            }
        }

        [Fact]
        public void MatcherCoversAllLeaksAcrossSurfacesWithoutDuplicateReports()
        {
            var unsafeSurfaces = AppNamePrivacyFixtures.Canaries.Select(c => c.UnsafeProjection).ToArray();
            Assert.Equal(Enum.GetValues<AppNameCanaryKind>(), AppNamePrivacyFixtures.FindLeaks(unsafeSurfaces.Concat(unsafeSurfaces)));
            Assert.Empty(AppNamePrivacyFixtures.FindLeaks(new string[] { null, "", "Application" }));
            Assert.Throws<ArgumentNullException>(() => AppNamePrivacyFixtures.FindLeaks(null));
        }

        private static string[] ProjectWindows(IEnumerable<SyntheticAppWindow> windows)
        {
            var resolver = new AppNameResolver();
            return windows.Select(w => resolver.Resolve(w.NamingInput).Label).ToArray();
        }

        private static string[] ProjectShortcuts(IEnumerable<SyntheticAppShortcut> shortcuts)
        {
            var resolver = new AppNameResolver();
            return shortcuts.Select(s => resolver.Resolve(s.NamingInput).Label).ToArray();
        }
    }
}
