// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using CairoDesktop.Common;
using CairoDesktop.Taskbar;
using CairoDesktop.Taskbar.Converters;
using CairoDesktop.Taskbar.SupportingClasses;
using CairoDesktop.Tests.Fixtures;
using ManagedShell.WindowsTasks;
using Xunit;

namespace CairoDesktop.Tests
{
    public class TaskNameBindingTests
    {
        private static string Fallback => new AppNameResolver(genericLabel: CairoDesktop.Common.Localization.DisplayString.sSettings_Taskbar_GroupByApplication).Resolve(new AppNameInput()).Label;
        [Theory]
        [InlineData("tab-CANARY-L1 browsing session")]
        [InlineData("Budget-private-2026.xlsx")]
        [InlineData(@"C:\Private\Docs\")]
        [InlineData("title-CANARY-L1 unrelated window")]
        [InlineData("Editor version 17.4.2")]
        public void BeforeLoadedMissingOwnerCannotProjectWindowText(string canary) => Sta(() =>
        {
            var window = Window(canary);
            var border = new Border { DataContext = window };
            TaskNameBinding.SetEnabled(border, true);
            Assert.Empty(AppNamePrivacyFixtures.FindLeaks(new[] { TaskNameBinding.GetDisplayName(border), AutomationProperties.GetName(border) }));
            Assert.Equal(Fallback, TaskNameBinding.GetDisplayName(border));
            var unknown = new UnsafeStringification(canary);
            border.DataContext = unknown;
            Assert.Equal(Fallback, AutomationProperties.GetName(border));
            Assert.Equal(0, unknown.Reads);
            TaskNameBinding.SetEnabled(border, false);
            window.OnPropertyChanged("Title");
            Assert.Empty(AppNamePrivacyFixtures.FindLeaks(new[] { AutomationProperties.GetName(border) }));
        });

        [Fact]
        public void CategoryModeTransitionDoesNotTrustPreviousPathOrOpaqueGroupKey() => Sta(() =>
        {
            var categories = new TaskCategoryNames(new[] { "制作", "Editors", "Windows" });
            var element = new GroupItem();
            TaskNameBinding.SetCategories(element, categories); TaskNameBinding.SetEnabled(element, true);
            element.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            var converter = new TaskGroupNameConverter { Settings = new Settings { TaskbarGroupingStyle = 0 }, Categories = categories };
            foreach (var key in new object[] { @"C:\Private\Docs\Code.exe", "Example_abc!Draw", "Budget-private-2026.xlsx", "", new UnsafeStringification("tab-CANARY") })
            {
                var group = new Group(key, Window("tab-CANARY-L1")); element.DataContext = group;
                TaskNameBinding.SetCategoryMode(element, false);
                TaskNameBinding.SetCategoryMode(element, true); // Old grouping key remains while provider regroups.
                Assert.Equal(Fallback, TaskNameBinding.GetDisplayName(element));
                Assert.Equal(Fallback, converter.Convert(group, typeof(string), null, null));
                var peer = UIElementAutomationPeer.CreatePeerForElement(element);
                Assert.Equal(Fallback, peer.GetName());
            }
            var explicitGroup = new Group("制作", Window("Budget-private-2026.xlsx")); element.DataContext = explicitGroup;
            Assert.Equal("制作", TaskNameBinding.GetDisplayName(element));
            Assert.Equal("制作", UIElementAutomationPeer.FromElement(element).GetName());
            Assert.Equal("制作", converter.Convert(explicitGroup, typeof(string), null, null));
            categories.Update(new[] { "Editors" });
            Assert.Equal(Fallback, TaskNameBinding.GetDisplayName(element));
            explicitGroup.Add(Window("tab-CANARY-L1"));
            Assert.Equal(Fallback, TaskNameBinding.GetDisplayName(element));
            element.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
            TaskNameBinding.SetEnabled(element, false);
        });

        [Fact]
        public void LoadedOwnerRebindingAndUnloadUseCurrentSafeNameOnly() => Sta(() =>
        {
            using var rig = new MetadataCacheRig(); rig.State.PackageNameOverride = "Draw"; var ui = new QueuedNameContext();
            var window = Window("Budget-private-2026.xlsx");
            var windows = new System.Collections.ObjectModel.ObservableCollection<object> { window };
            using var names = new TaskDisplayNames(windows, rig.Service, _ => new IntPtr(7), ui, new AppNameResolver(genericLabel: Fallback));
            var element = new Button { DataContext = window };
            TaskNameBinding.SetOwner(element, names); TaskNameBinding.SetEnabled(element, true);
            Assert.Equal(Fallback, TaskNameBinding.GetDisplayName(element));
            // These events exercise subscription state only; the hosted scenario uses real Loaded/Unloaded.
            element.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            Assert.True(names.WhenIdle.Wait(TimeSpan.FromSeconds(10))); ui.Drain();
            Assert.Equal("Draw", TaskNameBinding.GetDisplayName(element));
            Assert.Equal("Draw · 1", AutomationProperties.GetName(element));
            var peer = UIElementAutomationPeer.CreatePeerForElement(element);
            Assert.Equal("Draw · 1", peer.GetName());
            element.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
            windows.Clear(); ui.Drain();
            Assert.Equal("Draw", TaskNameBinding.GetDisplayName(element)); // No unloaded owner subscription.
            TaskNameBinding.SetOwner(element, null);
            Assert.Equal(Fallback, TaskNameBinding.GetDisplayName(element));
            element.DataContext = new Group("tab-CANARY");
            TaskNameBinding.SetCategoryMode(element, true);
            Assert.Equal(Fallback, peer.GetName());
            element.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            element.DataContext = null;
            Assert.Equal(Fallback, peer.GetName());
            TaskNameBinding.SetEnabled(element, false);
        });

        [Fact]
        public void ItemPeerWithoutContainerHasSafeNameInsteadOfToStringFallback() => Sta(() =>
        {
            var canary = Window("tab-CANARY-L1 browsing session");
            var resources = new ResourceDictionary { Source = new Uri("pack://application:,,,/CairoDesktop;component/Themes/Cairo.xaml") };
            var list = new TaskWindowList(resources);
            var parent = UIElementAutomationPeer.CreatePeerForElement(list);
            var method = parent.GetType().GetMethod("CreateItemAutomationPeer", BindingFlags.NonPublic | BindingFlags.Instance);
            var child = (AutomationPeer)method.Invoke(parent, new object[] { canary });
            Assert.Equal(Fallback, child.GetName());
            Assert.Empty(AppNamePrivacyFixtures.FindLeaks(new[] { child.GetName() }));
            var thumbnails = new TaskThumbnailItems();
            var thumbnailParent = UIElementAutomationPeer.CreatePeerForElement(thumbnails);
            var thumbnailMethod = thumbnailParent.GetType().GetMethod("CreateItemAutomationPeer", BindingFlags.NonPublic | BindingFlags.Instance);
            var thumbnailItem = (AutomationPeer)thumbnailMethod.Invoke(thumbnailParent, new object[] { canary });
            Assert.Equal(Fallback, thumbnailItem.GetName());
            Assert.Equal(nameof(TaskThumbnail), thumbnailItem.GetClassName());
            Assert.Equal(AutomationControlType.ListItem, thumbnailItem.GetAutomationControlType());
        });

        [Fact]
        public void CombinedGroupPeerMatchesButtonForOneManyAndDuplicateFallbacks() => Sta(() =>
        {
            var first = Window("tab-CANARY-L1"); var second = Window("Budget-private-2026.xlsx");
            var windows = new System.Collections.ObjectModel.ObservableCollection<object> { first, second };
            using var names = new TaskDisplayNames(windows, null, _ => new IntPtr(7), new QueuedNameContext());
            var collection = new Group("PlanB.Fixture.Missing", first);
            var element = new GroupItem { DataContext = collection };
            TaskNameBinding.SetOwner(element, names); TaskNameBinding.SetEnabled(element, true);
            element.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            var peer = UIElementAutomationPeer.CreatePeerForElement(element);
            string firstName = Fallback + " · " + names.GetOrdinal(first);
            Assert.Equal(firstName, peer.GetName());
            element.DataContext = new Group("PlanB.Fixture.MissingProcess", second);
            Assert.Equal(Fallback + " · " + names.GetOrdinal(second), peer.GetName());
            Assert.NotEqual(firstName, peer.GetName());
            element.DataContext = collection;
            collection.Add(second);
            Assert.Equal(Fallback + " · 2", peer.GetName());
            using var tasks = new TaskGroup(new System.Collections.ObjectModel.ReadOnlyObservableCollection<object>(windows), names);
            Assert.Equal(TaskNameBinding.Describe(tasks, names, false).Accessible, peer.GetName());
            collection.RemoveAt(1);
            Assert.Equal(firstName, peer.GetName());
            collection.RemoveAt(0);
            Assert.Equal(Fallback, peer.GetName());
            collection.Add(first);
            TaskNameBinding.SetCategories(element, new TaskCategoryNames(new[] { "Editors" }));
            TaskNameBinding.SetCategoryMode(element, true);
            Assert.Equal(firstName, peer.GetName()); // An old opaque key is still untrusted.
            element.DataContext = new Group("Editors", first, second);
            Assert.Equal("Editors", peer.GetName()); // Explicit category headings have no task suffix.
            element.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
            TaskNameBinding.SetEnabled(element, false);
        });

        [Fact]
        public void GroupedPresentationTracksMembershipAndItsSubscriptions() => Sta(() =>
        {
            using var rig = new MetadataCacheRig(); rig.State.PackageNameOverride = "Draw";
            var ui = new QueuedNameContext(); var first = Window("tab-CANARY-L1"); var second = Window("Budget-private-2026.xlsx");
            var members = new System.Collections.ObjectModel.ObservableCollection<object> { first };
            var readOnly = new System.Collections.ObjectModel.ReadOnlyObservableCollection<object>(members);
            using var names = new TaskDisplayNames(members, rig.Service, _ => new IntPtr(7), ui);
            using var group = new TaskGroup(readOnly, names);
            var element = new GroupItem { DataContext = group };
            TaskNameBinding.SetOwner(element, names); TaskNameBinding.SetEnabled(element, true);
            Assert.True(TaskNameBinding.GetEnabled(element));
            element.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            Assert.True(names.WhenIdle.Wait(TimeSpan.FromSeconds(10))); ui.Drain();
            Assert.Equal("Draw", TaskNameBinding.GetDisplayName(element));
            members.Add(second);
            Assert.True(names.WhenIdle.Wait(TimeSpan.FromSeconds(10))); ui.Drain();
            Assert.Equal("Draw · 2", TaskNameBinding.GetAccessibleName(element));
            members.RemoveAt(0);
            Assert.Equal("Draw", TaskNameBinding.GetDisplayName(element));
            members.Clear(); Assert.Equal("Application", TaskNameBinding.GetDisplayName(element));
            element.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
            TaskNameBinding.SetEnabled(element, false);
            TaskNameBinding.SetEnabled(new DependencyObject(), true); // Unsupported targets are inert.
        });

        private static ApplicationWindow Window(string title)
        {
            var result = new ApplicationWindow(null, new IntPtr(7));
            typeof(ApplicationWindow).GetField("_title", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(result, title);
            var image = System.Windows.Media.Imaging.BitmapSource.Create(1, 1, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, new byte[4], 4);
            image.Freeze(); result.Icon = image;
            return result;
        }
        private static void Sta(Action action)
        {
            Exception failure = null;
            var thread = new Thread(() => { try { action(); } catch (Exception error) { failure = error; } });
            thread.SetApartmentState(ApartmentState.STA); thread.IsBackground = true; thread.Start();
            Assert.True(thread.Join(TimeSpan.FromSeconds(15)));
            if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
        private sealed class Group : CollectionViewGroup
        {
            internal Group(object name, params object[] items) : base(name) { foreach (var item in items) Add(item); }
            internal void Add(object item) { ProtectedItems.Add(item); ProtectedItemCount = ProtectedItems.Count; }
            internal void RemoveAt(int index) { ProtectedItems.RemoveAt(index); ProtectedItemCount = ProtectedItems.Count; }
            public override bool IsBottomLevel => true;
        }
        private sealed class UnsafeStringification
        {
            private readonly string canary;
            internal int Reads;
            internal UnsafeStringification(string canary) => this.canary = canary;
            public override string ToString() { Reads++; return canary; }
        }
    }
}
