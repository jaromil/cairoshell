// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CairoDesktop.Common;
using CairoDesktop.Infrastructure.Services;
using Microsoft.Win32.SafeHandles;
using Xunit;

namespace CairoDesktop.Tests
{
    public sealed class FileMetadataLookupTests
    {
        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("Editor.exe")]
        [InlineData(@"C:Editor.exe")]
        [InlineData(@"\Editor.exe")]
        [InlineData(@"\\server\share\Editor.exe")]
        [InlineData(@"\\?\C:\Editor.exe")]
        [InlineData(@"\\.\C:\Editor.exe")]
        [InlineData(@"C:\Apps\..\Editor.exe")]
        [InlineData(@"C:\.\Editor.exe")]
        [InlineData(@"C:\Apps\\Editor.exe")]
        [InlineData(@"C:\Apps \Editor.exe")]
        [InlineData(@"C:\Apps.\Editor.exe")]
        [InlineData(@"C:\Apps\Editor.exe:stream")]
        [InlineData(@"C:\Apps\Editor.lnk")]
        [InlineData(@"C:\Apps\Budget-private-2026.xlsx")]
        [InlineData(@"C:\Apps/Editor.exe")]
        [InlineData(@"C:\Apps\*.exe")]
        [InlineData(@"C:\Apps\CON.exe")]
        [InlineData(@"C:\Apps\NUL .exe")]
        [InlineData(@"C:\Apps\CONIN$.exe")]
        [InlineData(@"C:\CONOUT$\Editor.exe")]
        [InlineData(@"C:\NUL\Editor.exe")]
        [InlineData(@"C:\COM1\Editor.exe")]
        [InlineData(@"C:\LPT²\Editor.exe")]
        [InlineData(@"1:\Editor.exe")]
        [InlineData("C:\\Apps\\tab\nCANARY.exe")]
        [InlineData(@"C:\.exe")]
        public void UnsafeTargetsNeverTouchAdapter(string path)
        {
            var source = new Source();
            Assert.Null(new FileMetadataLookup(source).Read(path));
            Assert.Equal(0, source.Opens);
        }

        [Theory]
        [InlineData(@"C:\Apps\Editor.EXE", "Editor.EXE")]
        [InlineData(@"d:\本地\Editor.exe", "Editor.exe")]
        [InlineData(@"C:\Editor.exe", "Editor.exe")]
        public void OneVersionQueryFeedsIndependentFieldsThroughL1(string path, string leaf)
        {
            var source = new Source();
            var metadata = new FileMetadataLookup(source).Read(path);
            Assert.Equal(leaf, metadata.ExecutableLeaf);
            Assert.Equal("Product", metadata.ProductName);
            Assert.Equal("Description", metadata.FileDescription);
            Assert.Equal("Product", new AppNameResolver().Resolve(metadata.ApplyTo(new AppNameInput())).Label);
            Assert.Equal(1, source.Opens);
            Assert.Equal(1, source.Lease.Versions);
            Assert.Equal(2, source.Lease.Revisions);
            Assert.Equal(1, source.Lease.Disposals);
            Assert.Equal("ImageMetadata", metadata.ToString());
            Assert.Equal("ImageRevision", metadata.Revision.ToString());
            Assert.Equal("ImageVersionFields", source.Lease.Fields.ToString());
        }

        [Fact]
        public void UnsafeOrMissingProductAdvancesToDescriptionThenStem()
        {
            var source = new Source();
            source.Lease.Fields = new ImageVersionFields("Budget-private-2026.xlsx", "Safe description");
            var lookup = new FileMetadataLookup(source);
            Assert.Equal("Safe description", new AppNameResolver().Resolve(lookup.Read(@"C:\Apps\Fallback.exe").ApplyTo(new AppNameInput())).Label);
            source.Lease.Fields = new ImageVersionFields(null, null);
            Assert.Equal("Fallback", new AppNameResolver().Resolve(lookup.Read(@"C:\Apps\Fallback.exe").ApplyTo(new AppNameInput())).Label);
            source.Lease.Fields = null;
            Assert.Null(lookup.Read(@"C:\Apps\Fallback.exe").ProductName);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        public void MissingLockedOrReplacedReadsDiscardMetadataAndDispose(int failure)
        {
            var source = new Source { Failure = failure };
            source.Lease.Failure = failure;
            Assert.Null(new FileMetadataLookup(source).Read(@"C:\Apps\Editor.exe"));
            Assert.Equal(failure == 0 ? 0 : 1, source.Lease.Disposals);
            Assert.True(source.Lease.Versions <= 1);
        }

        [Theory]
        [InlineData(@"\Device\HarddiskVolume12", true)]
        [InlineData(@"\Device\HarddiskVolume", false)]
        [InlineData(@"\Device\HarddiskVolume3\escape", false)]
        [InlineData(@"\Device\Mup\server\share", false)]
        [InlineData(@"\Device\LanmanRedirector\server\share", false)]
        [InlineData(@"\??\C:\MappedFolder", false)]
        [InlineData(null, false)]
        public void DriveMappingsRejectRedirectorsAndAliasesBeforeIo(string mapping, bool expected) =>
            Assert.Equal(expected, FileMetadataLookup.IsLocalDiskMapping(mapping));

        [Theory]
        [InlineData(0x80u, false, true)]
        [InlineData(0x10u, true, true)]
        [InlineData(0x10u, false, false)]
        [InlineData(0x80u, true, false)]
        [InlineData(0x400u, false, false)]
        [InlineData(0x410u, true, false)]
        [InlineData(0x1000u, false, false)]
        [InlineData(0x40000u, false, false)]
        [InlineData(0x400000u, false, false)]
        public void ReparseAndCloudRecallAttributesAreIneligible(uint attributes, bool directory, bool expected) =>
            Assert.Equal(expected, FileMetadataLookup.IsEligibleAttributes(attributes, directory));

        [Fact]
        public async Task WorkerReadReturnsWhileIoIsHeldAndCancelsBeforeAcquisition()
        {
            var source = new Source();
            var lookup = new FileMetadataLookup(source);
            using var cancel = new CancellationTokenSource();
            cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => lookup.ReadAsync(@"C:\Apps\Editor.exe", cancel.Token));
            Assert.Equal(0, source.Opens);
            using var entered = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            source.BeforeOpen = () => { entered.Set(); Assert.True(release.Wait(TimeSpan.FromSeconds(10))); };
            Task<ImageMetadata> read = null;
            try
            {
                read = lookup.ReadAsync(@"C:\Apps\Editor.exe");
                Assert.True(entered.Wait(TimeSpan.FromSeconds(10)));
                Assert.False(read.IsCompleted);
            }
            finally { release.Set(); if (read != null) await read; }
            Assert.NotNull(await read);
            Assert.Equal(1, source.Lease.Disposals);
            Assert.Throws<ArgumentNullException>(() => new FileMetadataLookup(null));
        }

        [Theory]
        [InlineData(@"\Device\Mup\synthetic.invalid\share")]
        [InlineData(@"\Device\LanmanRedirector\synthetic.invalid\share")]
        [InlineData(@"\??\C:\MappedFolder")]
        public void MappedDriveRejectionPrecedesEveryFilesystemCall(string mapping)
        {
            var access = new RedirectedAccess(mapping);
            Assert.Null(new WindowsImageMetadataSource(access).OpenLocalImage(@"Z:\Private\Editor.exe"));
            Assert.Equal(0, access.FileCalls);
        }

        [Fact]
        public void WindowSnapshotReceivesOnlyApprovedFieldsAndFileRevision()
        {
            var fileSource = new Source();
            fileSource.Lease.Fields = new ImageVersionFields("Microsoft Office", "Viewer");
            var window = new WindowSource();
            var lookup = new WindowIdentityLookup(window, new FileMetadataLookup(fileSource));
            var snapshot = lookup.Read((IntPtr)1);
            Assert.Equal("Fallback.exe", snapshot.Name.ExecutableLeaf);
            Assert.Equal("Microsoft Office", snapshot.Name.ProductName);
            Assert.Equal("Viewer", snapshot.Name.FileDescription);
            Assert.Equal(AppNameSource.FileDescription, new AppNameResolver().Resolve(snapshot.Name).Source);
            Assert.Equal(new ImageRevision(1, 2, 3, 4), snapshot.ImageRevision);
            Assert.Equal(1, fileSource.Lease.Versions);
            Assert.DoesNotContain("Private", snapshot.Name.ToString());
        }

        [Fact]
        public void ProcessExitDuringFileReadDiscardsApprovedMetadata()
        {
            var fileSource = new Source();
            var window = new WindowSource();
            fileSource.BeforeOpen = () => window.Current = false;
            var snapshot = new WindowIdentityLookup(window, new FileMetadataLookup(fileSource)).Read((IntPtr)1);
            Assert.Equal(0u, snapshot.ProcessId);
            Assert.Null(snapshot.Name.ProductName);
            Assert.Equal(1, fileSource.Lease.Disposals);
        }

        private sealed class WindowSource : IWindowIdentitySource
        {
            internal bool Current = true;
            public uint GetProcessId(IntPtr window) => 7;
            public string GetWindowAumid(IntPtr window) => null;
            public ProcessIdentity ReadProcess(uint processId) => new ProcessIdentity(null, @"C:\Private\Docs\Fallback.exe", 42);
            public bool IsProcessCurrent(uint processId, long started) => Current;
            public PackagedIdentity FindPackage(string exactAumid) => throw new InvalidOperationException();
        }

        private sealed class RedirectedAccess : IImagePathAccess
        {
            private readonly string mapping;
            internal int FileCalls;
            internal RedirectedAccess(string mapping) => this.mapping = mapping;
            public string GetDeviceMapping(string drive) => mapping;
            public string GetVersionPath(SafeFileHandle file) { FileCalls++; throw new InvalidOperationException("Unexpected filesystem probe"); }
            public SafeFileHandle OpenPath(string path, uint access, uint share) { FileCalls++; throw new InvalidOperationException(); }
            public bool GetInformation(SafeFileHandle file, out WindowsImageMetadataSource.FileInformation information) { FileCalls++; throw new InvalidOperationException(); }
            public ImageVersionFields ReadVersion(string path) { FileCalls++; throw new InvalidOperationException(); }
        }

        private sealed class Source : IImageMetadataSource
        {
            internal int Opens;
            internal int Failure = -1;
            internal Action BeforeOpen;
            internal Lease Lease = new Lease();
            public IImageMetadataLease OpenLocalImage(string path)
            { BeforeOpen?.Invoke(); Opens++; return Failure == 0 ? null : Lease; }
        }
        private sealed class Lease : IImageMetadataLease
        {
            internal int Versions, Revisions, Disposals;
            internal int Failure = -1;
            internal ImageVersionFields Fields = new ImageVersionFields("Product", "Description");
            public ImageRevision ReadRevision()
            {
                Revisions++;
                if (Failure == 1) return null;
                return new ImageRevision(1, Failure == 3 && Revisions == 2 ? 99u : 2u, 3, 4);
            }
            public ImageVersionFields ReadVersion()
            { Versions++; if (Failure == 2) throw new IOException("Synthetic inaccessible image"); return Fields; }
            public void Dispose() { Disposals++; if (Failure == 4) throw new UnauthorizedAccessException(); }
        }
    }
}
