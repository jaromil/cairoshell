// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.ObjectModel;
using System.Reflection;
using System.Threading.Tasks;
using System.Threading;
using System.Collections.Generic;
using CairoDesktop.Common;
using ManagedShell.Common.Enums;
using CairoDesktop.Taskbar.SupportingClasses;
using CairoDesktop.Tests.Fixtures;
using ManagedShell.WindowsTasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Xunit;

namespace CairoDesktop.Tests
{
    public class TaskGroupStateTests
    {
        [Fact]
        public void EmptyGroupHasSafePlaceholder()
        {
            var windows = new ObservableCollection<object>();
            using var group = new TaskGroup(new ReadOnlyObservableCollection<object>(windows));
            Assert.Equal("Application", group.Title);
        }

        [Fact]
        public void SingleGroupNeverCopiesWindowText()
        {
            var windows = new ObservableCollection<object>();
            using var group = new TaskGroup(new ReadOnlyObservableCollection<object>(windows));
            var window = new ApplicationWindow(null, new IntPtr(123));
            var image = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[4], 4);
            image.Freeze();
            window.Icon = image;
            foreach (var canary in AppNamePrivacyFixtures.Canaries)
            {
                typeof(ApplicationWindow).GetField("_title", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(window, canary.UnsafeProjection);
                if (windows.Count == 0) windows.Add(window);
                window.OnPropertyChanged("Title");
                Assert.Empty(AppNamePrivacyFixtures.FindLeaks(new[] { group.Title }));
                Assert.Equal("Application", group.Title);
                Assert.Same(image, group.Icon);
            }
            windows.Clear();
            Assert.Equal("Application", group.Title);
            Assert.Null(group.Icon);
        }

        [Fact]
        public async Task GroupUsesSharedNamesAndPreservesOverlayStateThroughResetAndReactivation()
        {
            using var rig = new MetadataCacheRig(); var ui = new QueuedNameContext();
            var first = Window(1); var second = Window(2);
            var windows = new ObservableCollection<object>();
            var readOnly = new ReadOnlyObservableCollection<object>(windows);
            using var names = new TaskDisplayNames(readOnly, rig.Service, value => ((ApplicationWindow)value).Handle, ui);
            using var group = new TaskGroup(readOnly, names);
            windows.Add(first);
            await names.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10)); ui.Drain();
            Assert.Equal("Draw", group.DisplayName);
            windows.Add(second);
            await names.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10)); ui.Drain();
            Assert.Equal("Draw", group.Title);
            Assert.Equal(new object[] { first, second }, group.Windows);
            first.State = ApplicationWindow.WindowState.Active;
            Assert.Equal(ApplicationWindow.WindowState.Active, group.State);
            second.State = ApplicationWindow.WindowState.Flashing;
            Assert.Equal(ApplicationWindow.WindowState.Flashing, group.State);
            second.ProgressState = ManagedShell.Interop.NativeMethods.TBPFLAG.TBPF_NORMAL;
            second.ProgressValue = 50;
            Assert.Equal(ManagedShell.Interop.NativeMethods.TBPFLAG.TBPF_NORMAL, group.ProgressState);
            Assert.Equal(50, group.ProgressValue);
            typeof(ApplicationWindow).GetProperty(nameof(ApplicationWindow.OverlayIcon)).SetValue(second, second.Icon);
            typeof(ApplicationWindow).GetProperty(nameof(ApplicationWindow.OverlayIconDescription)).SetValue(second, "Budget-private-2026.xlsx");
            Assert.Same(second.Icon, group.OverlayIcon);
            Assert.Equal("Budget-private-2026.xlsx", group.OverlayIconDescription); // Existing badge state is separate from application names.
            Assert.Equal("Draw", group.Title);
            windows.Remove(first);
            Assert.Same(second.Icon, group.Icon);
            windows.Clear();
            int notices = 0;
            group.PropertyChanged += (_, _) => notices++;
            second.OnPropertyChanged("State");
            Assert.Equal(0, notices);
            Assert.Equal(0, group.ProgressValue);
            Assert.Null(group.OverlayIcon);
            group.Dispose(); group.Dispose();
            windows.Add(first);
            Assert.Null(group.Icon);
            group.Activate(); group.Activate();
            Assert.Same(first.Icon, group.Icon);
            await names.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10)); ui.Drain();
            Assert.Equal("Draw", group.Title);
        }

        private static ApplicationWindow Window(int handle)
        {
            var window = new ApplicationWindow(null, new IntPtr(handle));
            typeof(ApplicationWindow).GetField("_isUWP", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(window, false);
            typeof(ApplicationWindow).GetField("_winFileName", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(window, @"C:\Synthetic\Code.exe");
            var image = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[4], 4);
            image.Freeze(); window.Icon = image;
            return window;
        }

        [Fact]
        public async Task ClassicGroupKeepsAssociatedIconAndRejectsLateIconAfterMembershipChange()
        {
            var first = Window(1); var second = Window(2);
            var windows = new ObservableCollection<object> { first, second };
            var ui = new QueuedNameContext(); var settings = new Settings { TaskbarIconSize = IconSize.Small };
            using var held = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
            var associated = first.Icon;
            var requests = new List<IconSize>();
            using var group = new TaskGroup(new ReadOnlyObservableCollection<object>(windows), null, settings: settings,
                dispatcher: ui, loadIcon: (_, size) =>
                {
                    lock (requests) requests.Add(size);
                    held.Set();
                    if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
                    return associated;
                });
            var oldWork = group.IconWork;
            try
            {
                Assert.True(held.Wait(TimeSpan.FromSeconds(10)));
                windows.Remove(first);
                Assert.Same(second.Icon, group.Icon);
                release.Set(); await oldWork.WaitAsync(TimeSpan.FromSeconds(10)); ui.Drain();
                Assert.Same(second.Icon, group.Icon);
                windows.Insert(0, first);
                await group.IconWork.WaitAsync(TimeSpan.FromSeconds(10)); ui.Drain();
                Assert.Same(associated, group.Icon);
                settings.TaskbarIconSize = IconSize.Large;
                await group.IconWork.WaitAsync(TimeSpan.FromSeconds(10)); ui.Drain();
                Assert.Contains(IconSize.Small, requests);
                Assert.Contains(IconSize.Large, requests);
                group.Dispose();
                settings.TaskbarIconSize = IconSize.Small;
                ui.Drain();
                Assert.Same(associated, group.Icon);
            }
            finally { release.Set(); await oldWork.WaitAsync(TimeSpan.FromSeconds(10)); await group.IconWork.WaitAsync(TimeSpan.FromSeconds(10)); }
        }
    }
}
