// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using CairoDesktop.Common;
using CairoDesktop.Infrastructure.Services;
using Xunit;

namespace CairoDesktop.Tests
{
    public sealed class WindowIdentityLookupTests
    {
        [Theory]
        [InlineData("Example_abc!Draw", "Draw")]
        [InlineData("Example_abc!Write", "Write")]
        public void ExactWindowIdentityWinsEvenForDesktopPackages(string id, string label)
        {
            var source = new Source { WindowId = id, Process = new ProcessIdentity("Other_abc!App", @"C:\Windows\ApplicationFrameHost.exe", 42) };
            source.Package = new PackagedIdentity(id, label, true);
            var snapshot = new WindowIdentityLookup(source).Read((IntPtr)1);
            Assert.Equal(id, source.RequestedId);
            Assert.Equal(id, snapshot.Name.ExactAumid);
            Assert.Equal(label, new AppNameResolver().Resolve(snapshot.Name).Label);
            Assert.Equal(42, snapshot.ProcessStarted);
            Assert.DoesNotContain(id, snapshot.ToString());
            Assert.Equal("ProcessIdentity", source.Process.ToString());
            Assert.Equal("PackagedIdentity", source.Package.ToString());
        }

        [Fact]
        public void ProcessFallbackAndClassicWin32KeepOnlyExecutableLeaf()
        {
            var source = new Source { Process = new ProcessIdentity("Example_abc!App", @"C:\Private\Docs\Code.exe", 1), Package = new PackagedIdentity("Example_abc!App", "Editor", true) };
            var lookup = new WindowIdentityLookup(source);
            Assert.Equal("Example_abc!App", lookup.Read((IntPtr)1).Name.ExactAumid);
            source.Process = source.Process with { Aumid = null };
            var input = lookup.Read((IntPtr)1).Name;
            Assert.Equal("Code.exe", input.ExecutableLeaf);
            Assert.Null(input.PackagedName);
            Assert.Equal("Code", new AppNameResolver().Resolve(input).Label);
        }

        [Theory]
        [InlineData(false, "Example_abc!Draw", "Deceptive shortcut")]
        [InlineData(true, "Example_abc!Other", "Wrong entry")]
        [InlineData(true, "Example_abc!Draw", "Budget-private-2026.xlsx")]
        public void ShortcutMismatchedAndUnsafeMetadataNeverBecomeLabels(bool verified, string returnedId, string name)
        {
            var source = new Source { WindowId = "Example_abc!Draw", Package = new PackagedIdentity(returnedId, name, verified) };
            Assert.Equal("Application", new AppNameResolver().Resolve(new WindowIdentityLookup(source).Read((IntPtr)1).Name).Label);
        }

        [Theory]
        [InlineData("Example!App!Extra")]
        [InlineData("shell:AppsFolder\\Example!App")]
        [InlineData("C:\\Private\\Docs\\Example!App")]
        [InlineData("Example!../App")]
        [InlineData("Example!")]
        [InlineData("!App")]
        [InlineData("Classic.Explicit.Id")]
        public void OpaqueOrMalformedIdsNeverReachPackageParsing(string id)
        {
            var source = new Source { WindowId = id };
            new WindowIdentityLookup(source).Read((IntPtr)1);
            Assert.Null(source.RequestedId);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        public void OptionalFailuresAdvanceToSafePolicy(int stage)
        {
            var source = new Source { WindowId = "Example_abc!Draw", FailureStage = stage };
            Assert.Equal("Application", new AppNameResolver().Resolve(new WindowIdentityLookup(source).Read((IntPtr)1).Name).Label);
        }

        [Fact]
        public void DisappearedWindowDiscardsAlreadyReadMetadata()
        {
            var source = new Source { Replaced = true, WindowId = "Example_abc!Draw", Package = new PackagedIdentity("Example_abc!Draw", "Draw", true) };
            Assert.Equal(0u, new WindowIdentityLookup(source).Read((IntPtr)1).ProcessId);
        }

        [Fact]
        public async Task WorkerLookupHonorsCancellationAndDoesNotRunInline()
        {
            using var cancel = new CancellationTokenSource();
            cancel.Cancel();
            var source = new Source();
            var lookup = new WindowIdentityLookup(source);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => lookup.ReadAsync((IntPtr)1, cancel.Token));
            using var entered = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            source.BeforeProcess = () => { entered.Set(); Assert.True(release.Wait(TimeSpan.FromSeconds(10))); };
            Task<WindowIdentitySnapshot> read = null;
            try
            {
                read = lookup.ReadAsync((IntPtr)1);
                Assert.True(entered.Wait(TimeSpan.FromSeconds(10)));
                Assert.False(read.IsCompleted); // worker is held, caller has already returned
            }
            finally { release.Set(); if (read != null) await read; }
            Assert.Equal(7u, (await read).ProcessId);
            Assert.Throws<ArgumentNullException>(() => new WindowIdentityLookup((IWindowIdentitySource)null));
        }

        [Fact]
        public void ExitedOrReusedProcessDiscardsSnapshot()
        {
            var source = new Source { Current = false, Process = new ProcessIdentity(null, @"C:\Apps\Code.exe", 42) };
            var snapshot = new WindowIdentityLookup(source).Read((IntPtr)1);
            Assert.Equal(0u, snapshot.ProcessId);
            Assert.Null(snapshot.Name.ExecutableLeaf);
            Assert.Equal(42, source.CheckedStart);
        }

        [Fact]
        public void MappedUnsupportedWinRtInterfaceIsOptional()
        {
            var failure = Marshal.GetExceptionForHR(unchecked((int)0x80004002));
            Assert.IsType<InvalidCastException>(failure);
            var source = new Source { WindowId = "Example_abc!Draw", PackageFailure = failure };
            var snapshot = new WindowIdentityLookup(source).Read((IntPtr)1);
            Assert.Equal("Example_abc!Draw", snapshot.Name.ExactAumid);
            Assert.Null(snapshot.Name.PackagedName);
            Assert.Equal(AppNameSource.Generic, new AppNameResolver().Resolve(snapshot.Name).Source);
        }

        private sealed class Source : IWindowIdentitySource
        {
            internal string WindowId;
            internal ProcessIdentity Process;
            internal PackagedIdentity Package;
            internal string RequestedId;
            internal bool Replaced;
            internal int FailureStage = -1;
            internal Action BeforeProcess;
            internal bool Current = true;
            internal long CheckedStart;
            internal Exception PackageFailure;
            private int reads;
            public uint GetProcessId(IntPtr window) { Fail(0); return ++reads > 1 && Replaced ? 8u : 7u; }
            public string GetWindowAumid(IntPtr window) { Fail(1); return WindowId; }
            public ProcessIdentity ReadProcess(uint processId) { BeforeProcess?.Invoke(); Fail(2); return Process; }
            public bool IsProcessCurrent(uint processId, long started) { CheckedStart = started; return Current; }
            public PackagedIdentity FindPackage(string exactAumid) { RequestedId = exactAumid; if (PackageFailure != null) throw PackageFailure; Fail(3); if (FailureStage == 4) throw new EntryPointNotFoundException(); return Package; }
            private void Fail(int stage) { if (FailureStage == stage) throw new Win32Exception(5); }
        }
    }
}
