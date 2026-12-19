// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using CairoDesktop.Taskbar.SupportingClasses;
using Xunit;

namespace CairoDesktop.Tests
{
    public class TaskCategoryNamesTests
    {
        [Fact]
        public void OnlyKnownExactExplicitHeadingsHaveCategoryProvenance()
        {
            var names = new TaskCategoryNames(new[] { "Editors", "制作", "محرر", "Windows", "Plan-B Windows", "Uncategorized", "", "  ", null });
            foreach (var heading in new[] { "Editors", "制作", "محرر", "Windows", "Plan-B Windows", "Uncategorized" })
            { Assert.True(names.TryGetLabel(heading, out var label)); Assert.Equal(heading, label); }
            foreach (object key in new object[] { @"C:\Private\Docs\Code.exe", "Example_abc!Draw", "Budget-private-2026.xlsx", "editors", "", "  ", null, new object() })
            { Assert.False(names.TryGetLabel(key, out var label)); Assert.Null(label); }
        }

        [Fact]
        public void SnapshotsDoNotInheritCallerMutationsAndReloadRemovesOldAuthority()
        {
            var input = new[] { "Before" }; var names = new TaskCategoryNames(input);
            input[0] = "Forged";
            Assert.False(names.TryGetLabel("Forged", out _));
            int changes = 0; names.PropertyChanged += (_, _) => changes++;
            names.Update(new[] { "Before", "Before" }); Assert.Equal(0, changes);
            names.Update(new[] { "After" }); Assert.Equal(1, changes);
            Assert.False(names.TryGetLabel("Before", out _));
            Assert.True(names.TryGetLabel("After", out _));
            names.Update(Array.Empty<string>());
            Assert.False(names.TryGetLabel("After", out _));
            Assert.Throws<ArgumentNullException>(() => names.Update(null));
        }
    }
}
