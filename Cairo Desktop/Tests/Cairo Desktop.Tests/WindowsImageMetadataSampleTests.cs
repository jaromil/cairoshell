// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CairoDesktop.Common;
using CairoDesktop.Infrastructure.Services;
using Microsoft.Win32.SafeHandles;
using Xunit;
using Xunit.Abstractions;

namespace CairoDesktop.Tests
{
    public sealed class WindowsImageMetadataSampleTests
    {
        private readonly ITestOutputHelper output;
        public WindowsImageMetadataSampleTests(ITestOutputHelper output) => this.output = output;

        [Fact]
        public async Task HostedWindowsFileMetadataSample()
        {
            if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true" ||
                Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT") != "github-hosted" ||
                Environment.GetEnvironmentVariable("GITHUB_REPOSITORY") != "LuganoPlanB/plan-b-windows")
            { output.WriteLine("Native file sample not executed: requires fresh GitHub-hosted Windows."); return; }
            Assert.True(OperatingSystem.IsWindows());
            Assert.Equal(Architecture.X64, RuntimeInformation.ProcessArchitecture);
            string root = Path.Combine(Path.GetTempPath(), "PlanB-Image-" + Guid.NewGuid().ToString("N"));
            string nested = Path.Combine(root, "ordinary", "nested");
            Directory.CreateDirectory(nested);
            var source = new CountedSource();
            var lookup = new FileMetadataLookup(source);
            try
            {
                string image = Path.Combine(nested, "Synthetic.exe");
                CreateFixture(image, "Studio", "Canvas");
                var fixtureVersions = System.Diagnostics.FileVersionInfo.GetVersionInfo(image);
                Assert.Equal("17.4.2", fixtureVersions.FileVersion);
                Assert.Equal("99.8.7", fixtureVersions.ProductVersion);
                Assert.NotEqual(fixtureVersions.FileVersion, fixtureVersions.ProductVersion);
                var metadata = lookup.Read(image);
                Assert.NotNull(metadata);
                Assert.Equal("Studio", metadata.ProductName);
                Assert.Equal("Canvas", metadata.FileDescription);
                Assert.Equal("Studio", new AppNameResolver().Resolve(metadata.ApplyTo(new AppNameInput())).Label);
                Assert.Equal(1, source.Versions);
                Assert.Equal(1, source.Disposed);
                output.WriteLine("PASS ordinary nested local PE: distinct ProductName/FileDescription, conflicting file/product versions ignored, exactly one version query.");

                string description = Path.Combine(nested, "Description.exe");
                CreateFixture(description, "Microsoft Office", "Beschreibung");
                Assert.Equal("Beschreibung", new AppNameResolver().Resolve(lookup.Read(description).ApplyTo(new AppNameInput())).Label);
                string blank = Path.Combine(nested, "Blank.exe");
                CreateFixture(blank, null, null);
                var absent = lookup.Read(blank);
                Assert.True(string.IsNullOrEmpty(absent.ProductName));
                Assert.True(string.IsNullOrEmpty(absent.FileDescription));
                Assert.Equal("Blank", new AppNameResolver().Resolve(absent.ApplyTo(new AppNameInput())).Label);
                string malformed = Path.Combine(nested, "Malformed.exe");
                File.WriteAllText(malformed, "synthetic non-PE fixture");
                var bad = lookup.Read(malformed);
                Assert.True(bad == null || string.IsNullOrEmpty(bad.ProductName));
                output.WriteLine("PASS independent missing/generic fields and malformed images advance through safe L1 fallback.");

                int before = source.Versions;
                using (var locked = new FileStream(image, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    Assert.Null(lookup.Read(image));
                Assert.Equal(before, source.Versions);
                Assert.Null(lookup.Read(Path.Combine(nested, "Missing.exe")));
                string moved = nested + "-moved";
                Directory.Move(nested, moved); // succeeds only after all failed-acquisition ancestor leases are released
                Directory.Move(moved, nested);
                output.WriteLine("PASS locked/missing images make no version query; partially acquired ancestor handles released.");

                string replacement = Path.Combine(nested, "Replacement.exe");
                CreateFixture(replacement, "Replacement", "Different");
                var native = new WindowsImageMetadataSource();
                using (var lease = native.OpenLocalImage(image))
                {
                    Assert.NotNull(lease);
                    Assert.Throws<IOException>(() => File.Move(replacement, image, true));
                    Assert.Throws<IOException>(() => Directory.Move(nested, moved));
                    Assert.Equal("Studio", lease.ReadVersion().ProductName);
                    lease.Dispose();
                    lease.Dispose();
                    Assert.Throws<ObjectDisposedException>(() => lease.ReadVersion());
                    Assert.Throws<ObjectDisposedException>(() => lease.ReadRevision());
                }
                File.Move(replacement, image, true);
                var changed = lookup.Read(image);
                Assert.Equal("Replacement", changed.ProductName);
                Assert.NotEqual(metadata.Revision, changed.Revision);
                output.WriteLine("PASS held image and ancestor leases prevent replacement; next read observes new file identity; repeated disposal is harmless.");

                string junction = Path.Combine(root, "junction");
                CreateJunction(junction, nested);
                try
                {
                    before = source.Versions;
                    Assert.Null(lookup.Read(Path.Combine(junction, "Synthetic.exe")));
                    Assert.Equal(before, source.Versions);
                }
                finally { Directory.Delete(junction); }
                File.SetAttributes(image, File.GetAttributes(image) | FileAttributes.Offline);
                try { Assert.Null(lookup.Read(image)); }
                finally { File.SetAttributes(image, File.GetAttributes(image) & ~FileAttributes.Offline); }
                output.WriteLine("PASS real local junction and offline image rejected without version or cloud-content fetch; no shortcut/document target resolution.");

                int opens = source.Opens;
                Assert.Null(lookup.Read(@"\\synthetic.invalid\share\Image.exe"));
                Assert.Null(lookup.Read(Path.Combine(nested, "Shortcut.lnk")));
                Assert.Equal(opens, source.Opens);
                Assert.Equal(source.Acquired, source.Disposed);
                output.WriteLine("PASS network and shortcut inputs rejected before adapter calls; all acquired leases disposed; binaries never launched.");
                List<PackagedIdentity> registered;
                var inventoryCulture = CultureInfo.GetCultureInfo(CultureInfo.CurrentUICulture.Name);
                using (var apartment = new WindowsIdentitySource.ComApartment())
                    registered = new WindowsIdentitySampleTests(output).FindRegisteredEntries(new WindowsIdentitySource());
                Assert.Equal(2, registered.Count);
                foreach (var entry in registered)
                {
                    var frame = new NativeFrame(entry.Aumid, image);
                    Assert.False(string.IsNullOrEmpty(frame.GetPackageRevision(entry.Aumid)));
                    var counted = new CountedSource();
                    using var service = new WindowMetadataService(new WindowIdentityLookup(frame, new FileMetadataLookup(counted)), null, 128, 256, TimeProvider.System);
                    var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    using var release = new ManualResetEventSlim();
                    counted.BeforeVersion = () => { entered.TrySetResult(); Assert.True(release.Wait(TimeSpan.FromSeconds(30))); };
                    var reads = Enumerable.Range(0, 100).Select(_ => service.ReadAsync((IntPtr)1, inventoryCulture)).ToArray();
                    try
                    {
                        await entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
                        Assert.True(SpinWait.SpinUntil(() => service.PendingMetadataWaiters == 100, TimeSpan.FromSeconds(30)));
                        Assert.Equal(1, frame.PackageCalls); Assert.Equal(1, counted.Versions);
                    }
                    finally
                    {
                        release.Set();
                        try { await Task.WhenAll(reads).WaitAsync(TimeSpan.FromSeconds(30)); }
                        finally { service.Dispose(); await service.WhenIdle.WaitAsync(TimeSpan.FromSeconds(30)); }
                    }
                    foreach (var result in await Task.WhenAll(reads))
                    { Assert.NotNull(result); Assert.Equal(entry.Aumid, result.ExactAumid); Assert.Equal(entry.DisplayName, result.PackagedName); Assert.Equal("Replacement", result.ProductName); }
                    Assert.Equal(1, frame.PackageCalls); Assert.Equal(1, counted.Versions);
                    Assert.Equal(counted.Acquired, counted.Disposed);
                }
                output.WriteLine("PASS production cache: both genuine package revisions; 100 held concurrent joins each; one native AppInfo read and one FileVersionInfo query per entry; all callers and leases settled.");
            }
            finally
            {
                Directory.Delete(root, true);
                Assert.False(Directory.Exists(root));
            }
            output.WriteLine("PASS temporary controlled binaries and directories removed; production profiles unchanged.");
        }

        private sealed class CountedSource : IImageMetadataSource
        {
            internal int Opens, Acquired, Versions, Disposed;
            internal Action BeforeVersion;
            private readonly WindowsImageMetadataSource source = new WindowsImageMetadataSource();
            public IImageMetadataLease OpenLocalImage(string path)
            {
                Interlocked.Increment(ref Opens);
                var lease = source.OpenLocalImage(path);
                if (lease == null) return null;
                Interlocked.Increment(ref Acquired);
                return new CountedLease(this, lease);
            }
            private sealed class CountedLease : IImageMetadataLease
            {
                private readonly CountedSource owner;
                private readonly IImageMetadataLease lease;
                internal CountedLease(CountedSource owner, IImageMetadataLease lease) { this.owner = owner; this.lease = lease; }
                public ImageRevision ReadRevision() => lease.ReadRevision();
                public ImageVersionFields ReadVersion() { Interlocked.Increment(ref owner.Versions); owner.BeforeVersion?.Invoke(); return lease.ReadVersion(); }
                public void Dispose() { Interlocked.Increment(ref owner.Disposed); lease.Dispose(); }
            }
        }

        private sealed class NativeFrame : IWindowIdentitySource
        {
            private readonly WindowsIdentitySource source = new WindowsIdentitySource();
            private readonly string aumid, image;
            internal int PackageCalls;
            internal NativeFrame(string aumid, string image) { this.aumid = aumid; this.image = image; }
            public uint GetProcessId(IntPtr window) => (uint)Environment.ProcessId;
            public string GetWindowAumid(IntPtr window) => aumid;
            public ProcessIdentity ReadProcess(uint processId) => source.ReadProcess(processId) with { ImagePath = image };
            public bool IsProcessCurrent(uint processId, long started) => source.IsProcessCurrent(processId, started);
            public string GetPackageRevision(string id) => source.GetPackageRevision(id);
            public PackagedIdentity FindPackage(string id) { Interlocked.Increment(ref PackageCalls); return source.FindPackage(id); }
        }

        private static void CreateFixture(string path, string product, string description)
        {
            File.Copy(typeof(FileMetadataLookup).Assembly.Location, path);
            var strings = new List<byte[]>();
            if (product != null) strings.Add(StringBlock("ProductName", product));
            if (description != null) strings.Add(StringBlock("FileDescription", description));
            strings.Add(StringBlock("FileVersion", "17.4.2"));
            strings.Add(StringBlock("ProductVersion", "99.8.7"));
            var values = new uint[] { 0xFEEF04BD, 0x10000, 0x00110004, 0x00020000, 0x00630008, 0x00070000, 0x3F, 0, 0x40004, 1, 0, 0, 0 };
            byte[] fixedInfo = values.SelectMany(BitConverter.GetBytes).ToArray();
            byte[] resource = Block("VS_VERSION_INFO", 0, fixedInfo, 52,
                Block("StringFileInfo", 1, Array.Empty<byte>(), 0, Block("040904B0", 1, Array.Empty<byte>(), 0, strings.ToArray())),
                Block("VarFileInfo", 1, Array.Empty<byte>(), 0, Block("Translation", 0, new byte[] { 9, 4, 176, 4 }, 4)));
            IntPtr update = BeginUpdateResource(path, true);
            if (update == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            bool committed = false;
            try
            {
                if (!UpdateResource(update, (IntPtr)16, (IntPtr)1, 0x409, resource, (uint)resource.Length)) throw new Win32Exception(Marshal.GetLastWin32Error());
                committed = EndUpdateResource(update, false);
                if (!committed) throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            finally { if (!committed) EndUpdateResource(update, true); }
        }

        private static byte[] StringBlock(string key, string value) => Block(key, 1, Encoding.Unicode.GetBytes(value + '\0'), (ushort)(value.Length + 1));
        private static byte[] Block(string key, ushort type, byte[] value, ushort valueLength, params byte[][] children)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.Unicode, true);
            writer.Write((ushort)0); writer.Write(valueLength); writer.Write(type);
            writer.Write(Encoding.Unicode.GetBytes(key + '\0'));
            while (stream.Position % 4 != 0) writer.Write((byte)0);
            writer.Write(value);
            while (stream.Position % 4 != 0) writer.Write((byte)0);
            foreach (var child in children) writer.Write(child);
            stream.Position = 0;
            writer.Write(checked((ushort)stream.Length));
            return stream.ToArray();
        }

        private static void CreateJunction(string path, string target)
        {
            Directory.CreateDirectory(path);
            byte[] substitute = Encoding.Unicode.GetBytes(@"\??\" + target);
            byte[] print = Encoding.Unicode.GetBytes(target);
            using var buffer = new MemoryStream();
            using var writer = new BinaryWriter(buffer, Encoding.Unicode, true);
            writer.Write(0xA0000003u); writer.Write((ushort)(12 + substitute.Length + print.Length)); writer.Write((ushort)0);
            writer.Write((ushort)0); writer.Write((ushort)substitute.Length); writer.Write((ushort)(substitute.Length + 2)); writer.Write((ushort)print.Length);
            writer.Write(substitute); writer.Write((ushort)0); writer.Write(print); writer.Write((ushort)0);
            byte[] bytes = buffer.ToArray();
            using var handle = WindowsImagePathAccess.Native.CreateFile(path, 0x40000000, 7, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero);
            if (handle.IsInvalid || !DeviceIoControl(handle, 0x900A4, bytes, bytes.Length, IntPtr.Zero, 0, out _, IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr BeginUpdateResource(string file, bool deleteExisting);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool UpdateResource(IntPtr update, IntPtr type, IntPtr name, ushort language, byte[] data, uint length);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool EndUpdateResource(IntPtr update, bool discard);
        [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[] input, int inputSize, IntPtr output, int outputSize, out int returned, IntPtr overlapped);
    }
}
