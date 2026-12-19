// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using CairoDesktop.Infrastructure.Services;
using Microsoft.Win32.SafeHandles;
using Xunit;

namespace CairoDesktop.Tests
{
    public sealed class WindowsImageMetadataOrchestrationTests
    {
        [Fact]
        public void ValidOrchestrationPinsAncestorsUsesCanonicalPathAndClosesEveryHandle()
        {
            var access = new Access();
            var metadata = new FileMetadataLookup(new WindowsImageMetadataSource(access)).Read(@"C:\Apps\Editor.exe");
            Assert.NotNull(metadata);
            Assert.Equal("Product", metadata.ProductName);
            Assert.Equal("Description", metadata.FileDescription);
            Assert.Equal(1, access.Versions);
            Assert.Equal(6, access.Opened.Count);
            Assert.All(access.Opened, x => Assert.True(x.Handle.IsClosed));
            Assert.All(access.Opened, x => Assert.StartsWith(@"\\?\GLOBALROOT\Device\HarddiskVolume12\", x.Path));
            Assert.Equal(@"\\?\Volume{11111111-1111-1111-1111-111111111111}\Apps\Editor.exe", access.VersionPath);
            for (int i = 0; i < access.Opened.Count; i++)
            {
                Assert.Equal(i % 2 == 0 ? 0x80u : 0x81u, access.Opened[i].Rights);
                Assert.Equal(i % 2 == 0 ? 7u : 1u, access.Opened[i].Share);
            }
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        [InlineData(6)]
        [InlineData(7)]
        [InlineData(8)]
        [InlineData(9)]
        [InlineData(10)]
        [InlineData(11)]
        [InlineData(12)]
        [InlineData(13)]
        [InlineData(14)]
        [InlineData(15)]
        [InlineData(16)]
        [InlineData(17)]
        [InlineData(18)]
        public void PartialAcquisitionReplacementAndReadFailuresReleaseActualOrchestrationHandles(int fault)
        {
            var access = new Access { Fault = fault };
            Assert.Null(new FileMetadataLookup(new WindowsImageMetadataSource(access)).Read(@"C:\Apps\Editor.exe"));
            Assert.NotEmpty(access.Opened);
            Assert.All(access.Opened, x => Assert.True(x.Handle.IsClosed));
            Assert.Equal(fault is 14 or 16 or 17 ? 1 : 0, access.Versions);
        }

        [Fact]
        public void LeaseRepeatedDisposalAndCallsAfterDisposalUseProductionOwnership()
        {
            var access = new Access();
            var lease = new WindowsImageMetadataSource(access).OpenLocalImage(@"C:\Apps\Editor.exe");
            Assert.NotNull(lease.ReadRevision());
            Assert.Equal("Product", lease.ReadVersion().ProductName);
            lease.Dispose(); lease.Dispose();
            Assert.Throws<ObjectDisposedException>(() => lease.ReadRevision());
            Assert.Throws<ObjectDisposedException>(() => lease.ReadVersion());
            Assert.All(access.Opened, x => Assert.True(x.Handle.IsClosed));
            Assert.Throws<ArgumentNullException>(() => new WindowsImageMetadataSource(null));
            Assert.NotNull(new WindowsImageMetadataSource()); // constructor itself performs no native operation
            var untouched = new Access();
            Assert.Null(new WindowsImageMetadataSource(untouched).OpenLocalImage(@"\\synthetic.invalid\share\Editor.exe"));
            Assert.Empty(untouched.Opened);
        }

        private sealed record Opened(SafeFileHandle Handle, string Path, uint Rights, uint Share);
        private sealed class Access : IImagePathAccess
        {
            internal int Fault = -1, Versions;
            internal string VersionPath;
            internal readonly List<Opened> Opened = new List<Opened>();
            public string GetDeviceMapping(string drive) => @"\Device\HarddiskVolume12";
            public SafeFileHandle OpenPath(string path, uint access, uint share)
            {
                int number = Opened.Count + 1;
                if (Fault == 12 && number == 3) throw new IOException("Synthetic acquisition failure");
                bool invalid = Fault == 0 && number == 3 || Fault == 1 && number == 4;
                // Non-owning synthetic values exercise SafeHandle disposal without OS handles.
                var handle = new SafeFileHandle(invalid ? (IntPtr)(-1) : (IntPtr)number, false);
                Assert.Equal(invalid, handle.IsInvalid); // zero is a valid Unix descriptor; -1 is invalid on both targets
                Opened.Add(new Opened(handle, path, access, share));
                return handle;
            }
            public string GetVersionPath(SafeFileHandle file)
            {
                if (Fault == 13) throw new IOException("Synthetic version path failure");
                return Fault switch
                {
                    9 => null,
                    10 => @"\\synthetic.invalid\share\Editor.exe",
                    11 => @"\\?\Volume{unclosed",
                    _ => @"\\?\Volume{11111111-1111-1111-1111-111111111111}\Apps\Editor.exe"
                };
            }
            public bool GetInformation(SafeFileHandle file, out WindowsImageMetadataSource.FileInformation information)
            {
                int number = Opened.FindIndex(x => ReferenceEquals(x.Handle, file)) + 1;
                bool image = Opened[number - 1].Path.EndsWith("Editor.exe", StringComparison.Ordinal);
                information = new WindowsImageMetadataSource.FileInformation
                {
                    Attributes = image ? 0x80u : 0x10u, VolumeSerial = 1,
                    IndexLow = (uint)Opened[number - 1].Path.Length, SizeLow = 64, LastWriteLow = 42
                };
                if (Fault == 18 && number == 4) throw new IOException("Synthetic information failure");
                if (Fault == 2 && number == 3 || Fault == 3 && number == 4 || Fault == 15 && number == 6) return false;
                if (Fault == 4 && number == 3) information.Attributes |= 0x400;
                if (Fault == 5 && number == 4) information.Attributes |= 0x1000;
                if (Fault == 6 && number == 4) information.VolumeSerial++;
                if (Fault == 7 && number == 4) information.IndexHigh++;
                if (Fault == 8 && number == 4) information.IndexLow++;
                if (Fault == 16 && Versions > 0) information.SizeLow++;
                if (Fault == 17 && Versions > 0) information.Attributes |= 0x400000;
                return true;
            }
            public ImageVersionFields ReadVersion(string path)
            {
                VersionPath = path; Versions++;
                Assert.Equal(3, Opened.FindAll(x => !x.Handle.IsClosed).Count);
                if (Fault == 14) throw new IOException("Synthetic resource failure");
                return new ImageVersionFields("Product", "Description");
            }
        }
    }
}
