// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Threading.Channels;
using CairoDesktop.Common;
using CairoDesktop.Taskbar.SupportingClasses;
using CairoDesktop.Tests.Fixtures;
using Xunit;

namespace CairoDesktop.Tests
{
    public class TaskDisplayNamesTests
    {
        [Fact]
        public async Task MembershipZeroOneManyOneZeroPreservesIdentityAndOrder()
        {
            using var rig = new MetadataCacheRig();
            var ui = new QueuedNameContext();
            var windows = new ObservableCollection<object>();
            using var names = new TaskDisplayNames(windows, rig.Service, _ => new IntPtr(7), ui);
            var notices = new List<string>();
            names.PropertyChanged += (_, e) => notices.Add(e.PropertyName);
            var first = new Window(7); var second = new Window(7);
            Assert.Equal("Application", names.DisplayName);
            windows.Add(first);
            Assert.Equal("Application", names.GetName(first).Name.Label);
            await names.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10)); ui.Drain();
            Assert.Equal("Draw", names.DisplayName);
            windows.Add(second);
            await names.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10)); ui.Drain();
            Assert.NotSame(names.GetName(first), names.GetName(second));
            Assert.Equal(new object[] { first, second }, windows);
            Assert.Equal("Draw", names.DisplayName);
            windows.Remove(first);
            Assert.Null(names.GetName(first));
            Assert.Equal("Draw", names.DisplayName);
            var last = names.GetName(second);
            windows.Clear();
            Assert.Equal("Application", names.DisplayName);
            Assert.Equal("Application", last.Name.Label);
            Assert.Equal(0, first.Subscribers); Assert.Equal(0, second.Subscribers);
            Assert.Contains("DisplayName", notices);
        }

        [Fact]
        public async Task TitleStateMonitorAndOverlayChurnNeverReadsMetadataOrPrivateText()
        {
            using var rig = new MetadataCacheRig();
            var ui = new QueuedNameContext(); var window = new Window(7);
            var windows = new ObservableCollection<object> { window };
            using var names = new TaskDisplayNames(windows, rig.Service, _ => new IntPtr(7), ui);
            await names.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10)); ui.Drain();
            int calls = rig.State.PackageRevisionReads;
            foreach (var canary in AppNamePrivacyFixtures.Canaries)
            {
                window.PrivateText = canary.UnsafeProjection;
                foreach (string property in new[] { "Title", "Icon", "State", "OverlayIconDescription", "HMonitor", "ShowInTaskbar", "", null }) window.Change(property);
                Assert.Empty(AppNamePrivacyFixtures.FindLeaks(new[] { names.DisplayName, names.GetName(window).Name.Label }));
            }
            Assert.Equal(calls, rig.State.PackageRevisionReads);
            Assert.Equal(0, window.PrivateReads);
            Assert.Equal("Draw", names.DisplayName);
        }

        [Fact]
        public async Task MinimizedAndOrphanMonitorTasksKeepNamesAndCommandSource()
        {
            using var rig = new MetadataCacheRig(); var ui = new QueuedNameContext();
            var window = new Window(7);
            var windows = new ObservableCollection<object> { window };
            using var names = new TaskDisplayNames(windows, rig.Service, _ => new IntPtr(7), ui);
            await names.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10)); ui.Drain();
            int calls = rig.State.PackageRevisionReads;
            window.Minimized = true; window.MonitorPresent = false;
            window.Change("State"); window.Change("HMonitor");
            Assert.Same(window, windows[0]); Assert.Equal("Draw", names.DisplayName);
            Assert.Equal(calls, rig.State.PackageRevisionReads);
            // Existing primary-monitor fallback decides visibility, independent of names.
            Assert.True(CairoDesktop.Taskbar.TaskbarFilter.MatchesScreen(true, false, false));
            Assert.True(window.Minimized); Assert.False(window.MonitorPresent);
        }

        [Fact]
        public async Task IndependentNativeRecheckRefreshesCachedManagedShellIdentityWithoutTitleEvents()
        {
            using var rig = new MetadataCacheRig();
            var ui = new QueuedNameContext(); var window = new Window(7);
            using var names = new TaskDisplayNames(new ObservableCollection<object> { window }, rig.Service, _ => new IntPtr(7), ui);
            await names.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10)); ui.Drain();
            rig.State.Aumid = "Example_abc!Write";
            names.RefreshIdentities();
            Assert.Equal("Draw", names.DisplayName); // Last safe name survives a periodic recheck.
            await names.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10)); ui.Drain();
            Assert.Equal("Write", names.DisplayName);
            rig.State.Aumid = "Example_abc!Draw";
            window.Change("AppUserModelID");
            Assert.Equal("Application", names.DisplayName); // Explicit invalidation clears immediately.
            await names.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10)); ui.Drain();
            Assert.Equal("Draw", names.DisplayName);
        }

        [Fact]
        public async Task MixedGroupsUseSafeFallbackWithoutRegroupingEqualDisplayNames()
        {
            using var rig = new MetadataCacheRig(); var ui = new QueuedNameContext();
            var windows = new ObservableCollection<object>();
            using var names = new TaskDisplayNames(windows, rig.Service, _ => new IntPtr(7), ui);
            var first = new Window(1); windows.Add(first);
            await names.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10)); ui.Drain();
            rig.State.Aumid = "Example_abc!Write";
            var second = new Window(2); windows.Add(second);
            await names.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10)); ui.Drain();
            Assert.Equal("Application", names.DisplayName);
            Assert.Equal("Draw", names.GetDisplayName(new[] { first }));
            Assert.Equal("Write", names.GetDisplayName(new[] { second }));
            rig.State.PackageNameOverride = "Draw"; rig.State.PackageRevision = "changed";
            second.Change("WinFileName");
            await names.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10)); ui.Drain();
            Assert.Equal("Draw", names.DisplayName);
            Assert.Equal(new object[] { first, second }, windows);
            Assert.NotSame(names.GetName(first), names.GetName(second));
        }

        [Fact]
        public async Task ClosureResetAndReplacementRejectQueuedCallbacksAndUnsubscribe()
        {
            using var rig = new MetadataCacheRig(); var ui = new QueuedNameContext();
            var first = new Window(7); var second = new Window(7);
            var windows = new ObservableCollection<object> { first };
            using var names = new TaskDisplayNames(windows, rig.Service, _ => new IntPtr(7), ui);
            await names.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10));
            var old = names.GetName(first);
            windows[0] = second;
            await names.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10)); ui.Drain(reverse: true);
            Assert.Equal("Application", old.Name.Label);
            Assert.Equal(0, first.Subscribers); Assert.Equal(1, second.Subscribers);
            Assert.Equal("Draw", names.DisplayName);
            windows.Clear(); // Reset has no OldItems.
            Assert.Equal(0, second.Subscribers);
            windows.Add(first);
            names.Dispose(); names.Dispose(); names.RefreshIdentities();
            await names.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10)); ui.Drain();
            first.Change("AppUserModelID");
            Assert.Null(names.GetName(first));
            Assert.Equal("Application", names.DisplayName);
            Assert.Equal(0, first.Subscribers);
        }

        [Fact]
        public async Task BoundedRechecksDoNotRestartHeldReadsOrStarveLargeMembership()
        {
            using var rig = new MetadataCacheRig(); var ui = new QueuedNameContext();
            using var held = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
            int active = 0, maximum = 0;
            rig.State.BeforeCapture = () =>
            {
                int now = Interlocked.Increment(ref active);
                int observed;
                do { observed = maximum; } while (now > observed && Interlocked.CompareExchange(ref maximum, now, observed) != observed);
                held.Set();
                try { if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException(); }
                finally { Interlocked.Decrement(ref active); }
            };
            var windows = new ObservableCollection<object>(Enumerable.Range(1, 300).Select(i => (object)new Window(i)));
            using var names = new TaskDisplayNames(windows, rig.Service, _ => new IntPtr(7), ui);
            try
            {
                Assert.True(held.Wait(TimeSpan.FromSeconds(10)));
                var pending = names.WhenIdle;
                for (int tick = 0; tick < 10; tick++) names.RefreshIdentities();
                var removed = (Window)windows.Last();
                windows.Remove(removed);
                Assert.Equal(0, removed.Subscribers);
                var replacement = new Window(removed.Handle); windows.Add(replacement);
                replacement.Change("AppUserModelID"); replacement.Change("WinFileName");
                Assert.InRange(maximum, 1, 16);
                release.Set();
                await pending.WaitAsync(TimeSpan.FromSeconds(30));
                await names.WhenIdle.WaitAsync(TimeSpan.FromSeconds(30)); ui.Drain();
                Assert.All(windows, window => Assert.Equal("Draw", names.GetName(window).Name.Label));
                Assert.InRange(maximum, 1, 16);
            }
            finally
            {
                release.Set(); names.Dispose();
                await names.WhenIdle.WaitAsync(TimeSpan.FromSeconds(30));
                await rig.Service.WhenIdle.WaitAsync(TimeSpan.FromSeconds(30));
            }
            Assert.Equal(0, active);
            Assert.All(windows.Cast<Window>(), window => Assert.Equal(0, window.Subscribers));
        }

        [Fact]
        public async Task RemovalAfterAdmissionGrantBeforeQueuedStartDoesNotTouchDisposedSession()
        {
            using var rig = new MetadataCacheRig(); var ui = new QueuedNameContext();
            var scheduler = new AdmissionContext();
            using var held = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
            rig.State.BeforeCapture = () => { held.Set(); if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException(); };
            var windows = new ObservableCollection<object> { new Window(1), new Window(2) };
            TaskDisplayNames names;
            var oldContext = SynchronizationContext.Current;
            try
            {
                SynchronizationContext.SetSynchronizationContext(scheduler);
                names = new TaskDisplayNames(windows, rig.Service, _ => new IntPtr(7), ui, null, 1);
            }
            finally { SynchronizationContext.SetSynchronizationContext(oldContext); }
            try
            {
                Assert.True(held.Wait(TimeSpan.FromSeconds(10)));
                release.Set();
                // Finish one admitted operation: this grants the second's semaphore
                // slot and posts its continuation, but does not execute that continuation.
                (await scheduler.Next())();
                var next = await scheduler.Next();
                var removed = windows.Last();
                windows.Remove(removed);
                next();
                await scheduler.PumpUntil(names.WhenIdle);
                Assert.Null(names.GetName(removed));
                Assert.Equal(0, ((Window)removed).Subscribers);
            }
            finally
            {
                release.Set(); names.Dispose();
                await scheduler.PumpUntil(names.WhenIdle);
                await rig.Service.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10)); ui.Drain();
            }
        }

        [Fact]
        public async Task MissingDeniedAndInvalidMetadataStaySafeAndClosureDuringLookupSettles()
        {
            using var rig = new MetadataCacheRig(); var ui = new QueuedNameContext();
            rig.State.Pid = 0;
            var window = new Window(7); var windows = new ObservableCollection<object> { window };
            using var names = new TaskDisplayNames(windows, rig.Service, _ => new IntPtr(7), ui);
            await names.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10)); ui.Drain();
            Assert.Equal("Application", names.DisplayName);
            rig.State.Pid = 7; rig.State.Denied = true; rig.State.MissingPackage = true;
            window.Change("ProcessId");
            await names.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10)); ui.Drain();
            Assert.Equal("Editor", names.DisplayName); // Independent safe leaf remains usable.
            rig.State.PackageNameOverride = "Budget-private-2026.xlsx";
            using var held = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
            rig.State.BeforeCapture = () => { held.Set(); if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException(); };
            try
            {
                names.RefreshIdentities(); Assert.True(held.Wait(TimeSpan.FromSeconds(10)));
                windows.Clear(); ui.Drain();
                Assert.Equal("Application", names.DisplayName);
            }
            finally
            {
                release.Set();
                await names.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10));
                await rig.Service.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10)); ui.Drain();
            }
            Assert.Equal("Application", names.DisplayName); Assert.Equal(0, window.Subscribers);
        }

        [Fact]
        public void InvalidInputsAndUnavailableServiceHaveSafePlaceholders()
        {
            var ui = new QueuedNameContext(); var windows = new ObservableCollection<object>();
            Assert.Throws<ArgumentNullException>(() => new TaskDisplayNames(null, null, _ => IntPtr.Zero, ui));
            Assert.Throws<ArgumentException>(() => new TaskDisplayNames(Array.Empty<object>(), null, _ => IntPtr.Zero, ui));
            Assert.Throws<ArgumentNullException>(() => new TaskDisplayNames(windows, null, null, ui));
            Assert.Throws<ArgumentNullException>(() => new TaskDisplayNames(windows, null, _ => IntPtr.Zero, null));
            var window = new Window(7); windows.Add(window);
            using var names = new TaskDisplayNames(windows, null, _ => IntPtr.Zero, ui, new AppNameResolver(genericLabel: "Anwendung"));
            names.RefreshIdentities(); window.Change("IsUWP");
            Assert.Equal("Anwendung", names.DisplayName);
        }

        [Fact]
        public void AccessibilityOrdinalsStayStableWithoutBecomingWindowIdentity()
        {
            var first = new Window(7); var second = new Window(7);
            var windows = new ObservableCollection<object> { first };
            using var names = new TaskDisplayNames(windows, null, _ => IntPtr.Zero, new QueuedNameContext());
            long firstOrdinal = names.GetOrdinal(first);
            windows.Add(second); long secondOrdinal = names.GetOrdinal(second);
            Assert.NotEqual(firstOrdinal, secondOrdinal);
            windows.Move(0, 1);
            Assert.Equal(firstOrdinal, names.GetOrdinal(first)); Assert.Equal(secondOrdinal, names.GetOrdinal(second));
            Assert.Same(first, windows[1]); windows.RemoveAt(1);
            Assert.Equal(0, names.GetOrdinal(first)); Assert.Equal(0, names.GetOrdinal(null));
            Assert.Null(names.GetName(null));
            var replacement = new Window(7); windows.Add(replacement);
            Assert.True(names.GetOrdinal(replacement) > secondOrdinal);
            Assert.Equal(new object[] { second, replacement }, windows);
        }

        private sealed class Window : INotifyPropertyChanged
        {
            internal Window(int handle) => Handle = handle;
            internal readonly int Handle;
            internal string PrivateText;
            internal int PrivateReads, Subscribers;
            internal bool Minimized, MonitorPresent = true;
            public string Title { get { PrivateReads++; return PrivateText; } }
            private PropertyChangedEventHandler changed;
            public event PropertyChangedEventHandler PropertyChanged
            { add { changed += value; Subscribers++; } remove { changed -= value; Subscribers--; } }
            internal void Change(string property) => changed?.Invoke(this, new PropertyChangedEventArgs(property));
            public override bool Equals(object obj) => obj is Window other && other.Handle == Handle;
            public override int GetHashCode() => Handle;
        }
        private sealed class AdmissionContext : SynchronizationContext
        {
            private readonly Channel<Action> posts = Channel.CreateUnbounded<Action>();
            public override void Post(SendOrPostCallback callback, object state) => posts.Writer.TryWrite(() => callback(state));
            internal async Task<Action> Next() => await posts.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
            internal async Task PumpUntil(Task task)
            {
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                while (!task.IsCompleted)
                {
                    var ready = posts.Reader.WaitToReadAsync(deadline.Token).AsTask();
                    if (await Task.WhenAny(task, ready) == task) break;
                    while (posts.Reader.TryRead(out var action)) action();
                }
                await task;
            }
        }
    }
}
