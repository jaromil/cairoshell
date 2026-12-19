// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using CairoDesktop.Common;
using CairoDesktop.Infrastructure.Services;
using CairoDesktop.Tests.Fixtures;
using Xunit;

namespace CairoDesktop.Tests
{
    public sealed class WindowMetadataCacheTests
    {
        private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task VersionFailureWithStableRevisionRetainsPackageAliasAndLeafAndRetries(bool win32)
        {
            using var rig = new MetadataCacheRig();
            var revision = rig.State.Image;
            rig.State.VersionFailure = win32 ? new System.ComponentModel.Win32Exception(5) : new System.IO.IOException("Synthetic version read denied");
            var result = await rig.Service.ReadAsync((IntPtr)1, English).WaitAsync(TimeSpan.FromSeconds(10));
            Assert.NotNull(result);
            Assert.Equal("Draw", result.PackagedName);
            Assert.Equal("Editor.exe", result.ExecutableLeaf);
            Assert.Equal("Pending alias", Aliases("Pending alias").Resolve(result).Label);
            Assert.Null(result.ProductName); Assert.Equal(revision, rig.State.Image);
            rig.State.VersionFailure = null;
            Assert.Null((await rig.Service.ReadAsync((IntPtr)1, English)).ProductName);
            Assert.Equal(1, rig.State.VersionCalls);
            rig.Time.Advance(TimeSpan.FromSeconds(3));
            Assert.Equal("Product", (await rig.Service.ReadAsync((IntPtr)1, English)).ProductName);
            Assert.Equal(2, rig.State.VersionCalls);
            await rig.Service.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10));
        }

        [Fact]
        public async Task VersionFailureWithStableRevisionRetainsStemFallbackAndRetries()
        {
            using var rig = new MetadataCacheRig(); rig.State.Aumid = null;
            rig.State.VersionFailure = new System.IO.IOException("Synthetic version read denied");
            var result = await rig.Service.ReadAsync((IntPtr)1, English).WaitAsync(TimeSpan.FromSeconds(10));
            Assert.NotNull(result);
            var label = new AppNameResolver().Resolve(result);
            Assert.Equal("Editor", label.Label); Assert.Equal(AppNameSource.ExecutableStem, label.Source);
            rig.State.VersionFailure = null; rig.Time.Advance(TimeSpan.FromSeconds(3));
            Assert.Equal(AppNameSource.ProductName, new AppNameResolver().Resolve(await rig.Service.ReadAsync((IntPtr)1, English)).Source);
            Assert.Equal(2, rig.State.VersionCalls);
        }

        [Fact]
        public async Task TransientPackageRevisionFailureRetainsIndependentMetadataWhenFinalProbeMatches()
        {
            using var rig = new MetadataCacheRig(); rig.State.MissingPackageRevisionAt = 2;
            var result = await rig.Service.ReadAsync((IntPtr)1, English).WaitAsync(TimeSpan.FromSeconds(10));
            Assert.NotNull(result); Assert.Equal("Draw", result.PackagedName); Assert.Equal("Product", result.ProductName);
            Assert.Equal("Alias", Aliases("Alias").Resolve(result).Label);
            Assert.True(rig.State.PackageRevisionReads >= 3);
            rig.Time.Advance(TimeSpan.FromSeconds(3));
            Assert.NotNull(await rig.Service.ReadAsync((IntPtr)1, English));
            Assert.Equal(2, rig.State.PackageCalls);
        }

        [Fact]
        public async Task HundredProductionRequestsCoalesceHeldPackageAndVersionWork()
        {
            using var rig = new MetadataCacheRig();
            using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
            rig.State.BeforeVersion = _ => { entered.Set(); Assert.True(release.Wait(TimeSpan.FromSeconds(10))); };
            var requests = Enumerable.Range(0, 100).Select(_ => rig.Service.ReadAsync((IntPtr)1, English)).ToArray();
            try
            {
                Assert.True(entered.Wait(TimeSpan.FromSeconds(10)));
                Assert.True(SpinWait.SpinUntil(() => rig.Service.PendingMetadataWaiters == 100, TimeSpan.FromSeconds(10)));
                Assert.Equal(1, rig.State.PackageCalls); Assert.Equal(1, rig.State.VersionCalls);
                Assert.Equal(1, rig.Service.CachedCount);
            }
            finally
            {
                release.Set();
                try { await Task.WhenAll(requests).WaitAsync(TimeSpan.FromSeconds(10)); }
                finally { await rig.Service.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10)); }
            }
            Assert.All(await Task.WhenAll(requests), result => Assert.Equal("Draw", result.PackagedName));
            Assert.Equal(1, rig.State.PackageCalls); Assert.Equal(1, rig.State.VersionCalls);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public async Task FreshFilePackageCultureAndWindowIdentityPreventReuse(int change)
        {
            using var rig = new MetadataCacheRig();
            Assert.NotNull(await rig.Service.ReadAsync((IntPtr)1, English));
            var culture = English;
            if (change == 0) rig.State.Image = rig.State.Image with { FileId = 99 };
            if (change == 1) rig.State.PackageRevision = "package-two";
            if (change == 2) culture = CultureInfo.GetCultureInfo("de-DE");
            if (change == 3) rig.State.Aumid = "Example_abc!Write";
            var result = await rig.Service.ReadAsync((IntPtr)1, culture);
            Assert.NotNull(result);
            Assert.Equal(change == 2 ? "Zeichnen" : change == 3 ? "Write" : "Draw", result.PackagedName);
            Assert.Equal(2, rig.State.PackageCalls); Assert.Equal(2, rig.State.VersionCalls);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        public async Task IdentityOrRevisionChangingDuringHeldReadDiscardsIt(int change)
        {
            using var rig = new MetadataCacheRig();
            using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
            rig.State.BeforeVersion = _ => { entered.Set(); Assert.True(release.Wait(TimeSpan.FromSeconds(10))); };
            var read = rig.Service.ReadAsync((IntPtr)1, English);
            AppNameInput result = null;
            try
            {
                Assert.True(entered.Wait(TimeSpan.FromSeconds(10)));
                if (change == 0) rig.State.Pid++;
                if (change == 1) rig.State.Started++;
                if (change == 2) rig.State.Aumid = "Example_abc!Write";
                if (change == 3) rig.State.PackageRevision = "package-two";
                if (change == 4) rig.State.Image = rig.State.Image with { FileId = 99 };
            }
            finally
            {
                release.Set();
                try { result = await read.WaitAsync(TimeSpan.FromSeconds(10)); }
                finally { await rig.Service.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10)); }
            }
            Assert.Null(result);
        }

        [Fact]
        public async Task MissingPackageNameExpiresDespitePresentFileMetadata()
        {
            using var rig = new MetadataCacheRig(); rig.State.MissingPackage = true;
            Assert.Equal("Product", (await rig.Service.ReadAsync((IntPtr)1, English)).ProductName);
            rig.State.MissingPackage = false;
            Assert.Null((await rig.Service.ReadAsync((IntPtr)1, English)).PackagedName);
            Assert.Equal(1, rig.State.PackageCalls);
            rig.Time.Advance(TimeSpan.FromSeconds(3));
            Assert.Equal("Draw", (await rig.Service.ReadAsync((IntPtr)1, English)).PackagedName);
            Assert.Equal(2, rig.State.PackageCalls);
        }

        [Theory]
        [InlineData("  ")]
        [InlineData("Budget-private-2026.xlsx")]
        [InlineData("Example_abc!Draw")]
        public async Task UnusablePackagedNamesExpireUsingTheSharedL1Validator(string unusable)
        {
            using var rig = new MetadataCacheRig(); rig.State.PackageNameOverride = unusable;
            Assert.NotNull(await rig.Service.ReadAsync((IntPtr)1, English));
            rig.State.PackageNameOverride = null; rig.Time.Advance(TimeSpan.FromSeconds(3));
            Assert.Equal("Draw", (await rig.Service.ReadAsync((IntPtr)1, English)).PackagedName);
            Assert.Equal(2, rig.State.PackageCalls);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task CancellationAndHostStoppingCompleteBeforeBlockedNativeCapture(bool stopping)
        {
            using var rig = new MetadataCacheRig(); using var cancel = new CancellationTokenSource();
            using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
            rig.State.BeforeCapture = () => { entered.Set(); Assert.True(release.Wait(TimeSpan.FromSeconds(10))); };
            var read = rig.Service.ReadAsync((IntPtr)1, English, cancel.Token);
            try
            {
                Assert.True(entered.Wait(TimeSpan.FromSeconds(10)));
                if (stopping) rig.Host.StopApplication(); else cancel.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read.WaitAsync(TimeSpan.FromSeconds(2)));
                if (stopping) Assert.True(rig.Service.IsStopping); // host has NOT been disposed
            }
            finally { release.Set(); await rig.Service.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10)); }
            Assert.Equal(0, rig.State.PackageCalls);
        }

        [Fact]
        public async Task NativeWorkRemainsCapacityBoundedAfterEveryWaiterCancels()
        {
            using var cache = new MetadataWorkCache<int, string>(1, TimeProvider.System, TimeSpan.FromSeconds(1), value => value == null);
            using var cancel = new CancellationTokenSource(); using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
            int calls = 0;
            var read = cache.GetAsync(1, () => { Interlocked.Increment(ref calls); entered.Set(); Assert.True(release.Wait(TimeSpan.FromSeconds(10))); return "first"; }, cancel.Token);
            try
            {
                Assert.True(entered.Wait(TimeSpan.FromSeconds(10))); cancel.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
                Assert.Null(await cache.GetAsync(2, () => "unbounded", CancellationToken.None));
                Assert.Equal(1, cache.Count);
            }
            finally { release.Set(); await cache.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10)); }
            Assert.Equal(0, cache.Count); // abandoned completion did not insert an entry
            Assert.Equal("second", await cache.GetAsync(2, () => "second", CancellationToken.None));
            Assert.Equal(1, calls);
        }

        [Fact]
        public async Task CacheEvictsCompletedEntriesAndExpiresFailuresWithoutStaleInsertion()
        {
            var clock = new MetadataCacheRig.Clock();
            using var cache = new MetadataWorkCache<int, string>(1, clock, TimeSpan.FromSeconds(1), value => value == null);
            Assert.Equal("one", await cache.GetAsync(1, () => "one", CancellationToken.None));
            Assert.Equal("two", await cache.GetAsync(2, () => "two", CancellationToken.None));
            Assert.Equal("new", await cache.GetAsync(1, () => "new", CancellationToken.None));
            await Assert.ThrowsAsync<InvalidOperationException>(() => cache.GetAsync(3, () => throw new InvalidOperationException(), CancellationToken.None));
            clock.Advance(TimeSpan.FromSeconds(2));
            Assert.Equal("recovered", await cache.GetAsync(3, () => "recovered", CancellationToken.None));
            cache.Dispose(); cache.Dispose();
            await Assert.ThrowsAsync<ObjectDisposedException>(() => cache.GetAsync(4, () => "late", CancellationToken.None));
            Assert.Throws<ArgumentOutOfRangeException>(() => new MetadataWorkCache<int, string>(0, clock, TimeSpan.Zero, _ => false));
        }

        [Fact]
        public async Task AliasOnlyRefreshIncludingPendingAndReversePostsCannotOverwriteFinal()
        {
            using var rig = new MetadataCacheRig(); var target = new ApplicationNameState(); var ui = new QueuedNameContext();
            using var session = rig.Service.CreateSession(target, (IntPtr)1, ui);
            using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
            rig.State.BeforeVersion = _ => { entered.Set(); Assert.True(release.Wait(TimeSpan.FromSeconds(10))); };
            var read = session.RefreshAsync(English);
            try
            {
                Assert.True(entered.Wait(TimeSpan.FromSeconds(10)));
                session.UpdateAliases(Aliases("Pending alias"), 1);
            }
            finally
            {
                release.Set();
                try { await read.WaitAsync(TimeSpan.FromSeconds(10)); }
                finally { await rig.Service.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10)); }
            }
            ui.Drain(true); Assert.Equal("Pending alias", target.Name.Label);
            int probes = rig.State.RevisionReads;
            session.UpdateAliases(Aliases("Newest alias"), 3);
            session.UpdateAliases(Aliases("Obsolete alias"), 2);
            ui.Drain(true); Assert.Equal("Newest alias", target.Name.Label);
            Assert.Equal(probes, rig.State.RevisionReads); Assert.Equal(1, rig.State.VersionCalls);
            Assert.Equal(1, rig.State.PackageCalls);
        }

        [Fact]
        public async Task ReusedTargetInvalidatesImmediatelyAndRejectsQueuedOldWindowResult()
        {
            using var rig = new MetadataCacheRig(); var state = new ApplicationNameState(new AppNameResolver(genericLabel: "Anwendung"));
            var ui = new QueuedNameContext(); using var session = rig.Service.CreateSession(state, (IntPtr)1, ui);
            await session.RefreshAsync(English); ui.Drain(); Assert.Equal("Draw", state.Name.Label);
            await session.RefreshAsync(English);
            state.Invalidate(); Assert.Equal("Anwendung", state.Name.Label);
            session.UpdateAliases(Aliases("Stale"), 1); ui.Drain(true);
            Assert.Equal("Anwendung", state.Name.Label);
            state.Invalidate(); Assert.Equal("Anwendung", state.Name.Label);
        }

        [Fact]
        public async Task QueuedResultsLoseToNewerIdentityAndShutdownAndDisposedSession()
        {
            using var rig = new MetadataCacheRig(); var state = new ApplicationNameState(); var ui = new QueuedNameContext();
            using var session = rig.Service.CreateSession(state, (IntPtr)1, ui);
            await session.RefreshAsync(English);
            rig.State.Aumid = "Example_abc!Write";
            await session.RefreshAsync(English); ui.Drain(true); Assert.Equal("Write", state.Name.Label);
            await session.RefreshAsync(English); rig.Host.StopApplication(); ui.Drain(); Assert.Equal("Write", state.Name.Label);
            session.Dispose(); session.Dispose();
            await Assert.ThrowsAsync<ObjectDisposedException>(() => session.RefreshAsync(English));
        }

        [Fact]
        public async Task DispatcherShutdownAndReentrantSubscribersDoNotRunUnderPublicationLocks()
        {
            using var rig = new MetadataCacheRig(); var state = new ApplicationNameState(); var ui = new QueuedNameContext { Reject = true };
            using var session = rig.Service.CreateSession(state, (IntPtr)1, ui);
            await session.RefreshAsync(English); Assert.Equal("Application", state.Name.Label);
            ui.Reject = false;
            var threads = new List<Thread>(); var signals = new List<ManualResetEventSlim>();
            var acquired = new List<bool>(); var failures = new System.Collections.Concurrent.ConcurrentQueue<Exception>();
            state.PropertyChanged += (_, _) =>
            {
                var completed = new ManualResetEventSlim(); signals.Add(completed);
                var thread = new Thread(() =>
                {
                    try { session.UpdateAliases(Aliases("Reentrant"), 1); }
                    catch (Exception ex) { failures.Enqueue(ex); }
                    finally { completed.Set(); }
                });
                threads.Add(thread); thread.Start();
                acquired.Add(completed.Wait(TimeSpan.FromSeconds(2)));
            };
            try
            {
                await session.RefreshAsync(English); ui.Drain(true);
                for (int i = 0; i < 3 && ui.Count > 0; i++) ui.Drain(true);
            }
            finally
            {
                foreach (var thread in threads) Assert.True(thread.Join(TimeSpan.FromSeconds(10)));
                foreach (var signal in signals) signal.Dispose();
            }
            Assert.All(acquired, Assert.True); Assert.Empty(failures);
            Assert.Equal(0, ui.Count); Assert.Equal("Reentrant", state.Name.Label);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task TargetCollectsWhileNativeReadOrUiPostIsHeld(bool heldRead)
        {
            using var rig = new MetadataCacheRig(); var ui = new QueuedNameContext();
            using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
            if (heldRead) rig.State.BeforeVersion = _ => { entered.Set(); Assert.True(release.Wait(TimeSpan.FromSeconds(10))); };
            var fixture = BeginCollectible(rig.Service, ui);
            try
            {
                if (heldRead) Assert.True(entered.Wait(TimeSpan.FromSeconds(10))); else await fixture.Read;
                for (int i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
                Assert.False(fixture.Target.IsAlive);
                Assert.True(fixture.Session.RefreshAsync(English).IsCompletedSuccessfully);
            }
            finally
            {
                release.Set();
                try { await fixture.Read.WaitAsync(TimeSpan.FromSeconds(10)); }
                finally { ui.Drain(); fixture.Session.Dispose(); await rig.Service.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10)); }
            }
        }

        [Fact]
        public async Task HeldOlderReadCannotOverwriteNewerReadAndDoesNotInsertAbandonedMetadata()
        {
            using var rig = new MetadataCacheRig(); var target = new ApplicationNameState(); var ui = new QueuedNameContext();
            using var session = rig.Service.CreateSession(target, (IntPtr)1, ui);
            using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
            rig.State.BeforeVersion = revision => { if (revision.FileId == 2) { entered.Set(); Assert.True(release.Wait(TimeSpan.FromSeconds(10))); } };
            var old = session.RefreshAsync(English);
            try
            {
                Assert.True(entered.Wait(TimeSpan.FromSeconds(10)));
                rig.State.Image = rig.State.Image with { FileId = 99 };
                rig.State.Aumid = "Example_abc!Write";
                await session.RefreshAsync(English).WaitAsync(TimeSpan.FromSeconds(10));
                ui.Drain(true); Assert.Equal("Write", target.Name.Label);
            }
            finally
            {
                release.Set();
                try { await old.WaitAsync(TimeSpan.FromSeconds(10)); }
                finally { await rig.Service.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10)); }
            }
            ui.Drain(true); Assert.Equal("Write", target.Name.Label);
            Assert.Equal(1, rig.Service.CachedCount);
        }

        [Fact]
        public async Task CancelledWaiterDoesNotCancelItsConcurrentSurvivor()
        {
            using var cache = new MetadataWorkCache<int, string>(1, TimeProvider.System, TimeSpan.FromSeconds(1), value => value == null);
            using var cancel = new CancellationTokenSource(); using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
            int calls = 0;
            var cancelled = cache.GetAsync(1, () => { calls++; entered.Set(); Assert.True(release.Wait(TimeSpan.FromSeconds(10))); return "shared"; }, cancel.Token);
            var survivor = cache.GetAsync(1, () => throw new InvalidOperationException("Second factory must not run"), CancellationToken.None);
            try
            {
                Assert.True(entered.Wait(TimeSpan.FromSeconds(10))); Assert.Equal(2, cache.WaitingCount);
                cancel.Cancel(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);
                Assert.False(survivor.IsCompleted);
            }
            finally
            {
                release.Set();
                try { await survivor.WaitAsync(TimeSpan.FromSeconds(10)); }
                finally { await cache.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10)); }
            }
            Assert.Equal("shared", await survivor); Assert.Equal(1, calls);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task StopOrDisposeCancelsBlockedMetadataWithoutWaitingForNativeRead(bool hostStop)
        {
            using var rig = new MetadataCacheRig();
            using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
            rig.State.BeforeVersion = _ => { entered.Set(); Assert.True(release.Wait(TimeSpan.FromSeconds(10))); };
            var read = rig.Service.ReadAsync((IntPtr)1, English);
            try
            {
                Assert.True(entered.Wait(TimeSpan.FromSeconds(10)));
                if (hostStop) rig.Host.StopApplication(); else rig.Service.Dispose();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read.WaitAsync(TimeSpan.FromSeconds(2)));
                Assert.Equal(0, rig.Service.CachedCount); Assert.False(rig.Service.WhenIdle.IsCompleted);
            }
            finally { release.Set(); await rig.Service.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10)); }
            Assert.Equal(0, rig.Service.CachedCount);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => rig.Service.ReadAsync((IntPtr)1, English));
        }

        [Fact]
        public async Task CaptureAdmissionRemainsBoundedAcrossCancelledCallers()
        {
            using var rig = new MetadataCacheRig(admission: 1); using var cancel = new CancellationTokenSource();
            using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim(); int calls = 0;
            rig.State.BeforeCapture = () => { Interlocked.Increment(ref calls); entered.Set(); Assert.True(release.Wait(TimeSpan.FromSeconds(10))); };
            var read = rig.Service.ReadAsync((IntPtr)1, English, cancel.Token);
            try
            {
                Assert.True(entered.Wait(TimeSpan.FromSeconds(10)));
                Assert.Null(await rig.Service.ReadAsync((IntPtr)2, English));
                cancel.Cancel(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
                Assert.Null(await rig.Service.ReadAsync((IntPtr)3, English));
                Assert.Equal(1, calls);
            }
            finally { release.Set(); await rig.Service.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10)); }
        }

        [Fact]
        public async Task UnknownRevisionAndInaccessibleFileAreOptionalAndDoNotCreatePermanentEntries()
        {
            using var rig = new MetadataCacheRig(); rig.State.Denied = true; rig.State.PackageRevision = null;
            Assert.Equal("Draw", (await rig.Service.ReadAsync((IntPtr)1, English)).PackagedName);
            Assert.Equal(0, rig.State.VersionCalls);
            rig.Time.Advance(TimeSpan.FromSeconds(3));
            Assert.NotNull(await rig.Service.ReadAsync((IntPtr)1, English)); Assert.Equal(2, rig.State.PackageCalls);
            rig.State.Denied = false;
            Assert.NotNull(await rig.Service.ReadAsync((IntPtr)1, English)); Assert.Equal(1, rig.State.VersionCalls);
            await Assert.ThrowsAsync<ArgumentNullException>(() => rig.Service.ReadAsync((IntPtr)1, null));
            using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => rig.Service.ReadAsync((IntPtr)1, English, cancelled.Token));
            Assert.Throws<ArgumentNullException>(() => new WindowMetadataService(null, rig.Host));
            Assert.Throws<ArgumentOutOfRangeException>(() => new WindowMetadataService(new WindowIdentityLookup(), rig.Host, 1, 0, TimeProvider.System));
        }

        [Fact]
        public async Task UnexpectedMetadataFailurePublishesOnlySafeFallback()
        {
            using var rig = new MetadataCacheRig(); var target = new ApplicationNameState(); var ui = new QueuedNameContext();
            using var session = rig.Service.CreateSession(target, (IntPtr)1, ui);
            rig.State.BeforeVersion = _ => throw new InvalidOperationException("Budget-private-2026.xlsx");
            await session.RefreshAsync(English).WaitAsync(TimeSpan.FromSeconds(10)); ui.Drain(true);
            Assert.Equal("Application", target.Name.Label); Assert.Equal(0, ui.Count);
            await rig.Service.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10));
        }

        [Fact]
        public async Task LowLevelLookupAlsoRejectsSamePidAumidChangeDuringRead()
        {
            using var rig = new MetadataCacheRig();
            using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
            rig.State.BeforeVersion = _ => { entered.Set(); Assert.True(release.Wait(TimeSpan.FromSeconds(10))); };
            var read = rig.Lookup.ReadAsync((IntPtr)1);
            WindowIdentitySnapshot result = null;
            try { Assert.True(entered.Wait(TimeSpan.FromSeconds(10))); rig.State.Aumid = "Example_abc!Write"; }
            finally { release.Set(); result = await read.WaitAsync(TimeSpan.FromSeconds(10)); }
            Assert.Equal(0u, result.ProcessId);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static (WeakReference Target, WindowLabelSession Session, Task Read) BeginCollectible(WindowMetadataService service, QueuedNameContext ui)
        {
            var target = new ApplicationNameState();
            var session = service.CreateSession(target, (IntPtr)1, ui);
            return (new WeakReference(target), session, session.RefreshAsync(English));
        }
        private static AppNameResolver Aliases(string label) => new AppNameResolver(new AppNameAliases(aumids:
            new Dictionary<string, string> { ["Example_abc!Draw"] = label }));
    }
}
