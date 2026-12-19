// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace CairoDesktop.Infrastructure.Services
{
    // WindowsImageMetadataSource consumes this call-local native boundary. Tests
    // replace it to prove drive rejection precedes every filesystem operation.
    internal interface IImagePathAccess
    {
        string GetDeviceMapping(string drive);
        SafeFileHandle OpenPath(string path, uint access, uint share);
        string GetVersionPath(SafeFileHandle file);
        bool GetInformation(SafeFileHandle file, out WindowsImageMetadataSource.FileInformation information);
        ImageVersionFields ReadVersion(string path);
    }

    internal sealed class WindowsImageMetadataSource : IImageMetadataSource
    {
        private readonly IImagePathAccess access;
        public WindowsImageMetadataSource() : this(new WindowsImagePathAccess()) { }
        internal WindowsImageMetadataSource(IImagePathAccess access) => this.access = access ?? throw new ArgumentNullException(nameof(access));

        public IImageMetadataLease OpenLocalImage(string path)
        {
            if (!FileMetadataLookup.TryImagePath(path, out _)) return null;
            // Query the DOS mapping before touching its filesystem. Reject redirectors,
            // SUBST aliases and devices: none may cause a network/target resolution.
            string mapping = access.GetDeviceMapping(path.Substring(0, 2));
            if (!FileMetadataLookup.IsLocalDiskMapping(mapping)) return null;
            var handles = new List<SafeFileHandle>();
            bool transferred = false;
            try
            {
                var parts = path.Substring(3).Split('\\');
                // Subsequent opens cannot be redirected by a DOS drive remapping.
                string current = @"\\?\GLOBALROOT" + mapping + @"\";
                for (int index = -1; index < parts.Length; index++)
                {
                    if (index >= 0) current += (current.EndsWith('\\') ? "" : "\\") + parts[index];
                    // Deny WRITE/DELETE on every ancestor as well as the leaf, preventing
                    // a junction/rename race between checks and the path-based version API.
                    // Attribute-only access does not establish read sharing. Probe first
                    // without recalling data, then take an actual read-sharing lease.
                    using var probe = access.OpenPath(current, 0x80, 7);
                    if (probe.IsInvalid || !access.GetInformation(probe, out var initial) ||
                        !FileMetadataLookup.IsEligibleAttributes(initial.Attributes, index < parts.Length - 1)) return null;
                    var handle = access.OpenPath(current, 0x81, 1); // FILE_READ_DATA/LIST_DIRECTORY | READ_ATTRIBUTES
                    handles.Add(handle); // includes failed acquisitions; cleanup is uniform
                    if (handle.IsInvalid || !access.GetInformation(handle, out var data) ||
                        !FileMetadataLookup.IsEligibleAttributes(data.Attributes, index < parts.Length - 1) ||
                        data.VolumeSerial != initial.VolumeSerial || data.IndexHigh != initial.IndexHigh || data.IndexLow != initial.IndexLow) return null;
                }
                string versionPath = access.GetVersionPath(handles[handles.Count - 1]);
                if (versionPath == null || !versionPath.StartsWith(@"\\?\Volume{", StringComparison.Ordinal) ||
                    versionPath.IndexOf(@"}\", StringComparison.Ordinal) < 0) return null;
                var lease = new Lease(versionPath, handles, access);
                transferred = true;
                return lease;
            }
            finally { if (!transferred) DisposeHandles(handles); }
        }

        private static void DisposeHandles(List<SafeFileHandle> handles)
        {
            for (int i = handles.Count - 1; i >= 0; i--) handles[i].Dispose();
        }

        private sealed class Lease : IImageMetadataLease
        {
            private readonly string path;
            private readonly List<SafeFileHandle> handles;
            private readonly IImagePathAccess access;
            private bool disposed;
            internal Lease(string path, List<SafeFileHandle> handles, IImagePathAccess access) { this.path = path; this.handles = handles; this.access = access; }
            public ImageRevision ReadRevision()
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                if (!access.GetInformation(handles[handles.Count - 1], out var data) ||
                    !FileMetadataLookup.IsEligibleAttributes(data.Attributes, false)) return null;
                return new ImageRevision(data.VolumeSerial, ((ulong)data.IndexHigh << 32) | data.IndexLow,
                    ((ulong)data.SizeHigh << 32) | data.SizeLow, ((long)data.LastWriteHigh << 32) | data.LastWriteLow);
            }
            public ImageVersionFields ReadVersion()
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                return access.ReadVersion(path);
            }
            public void Dispose() { if (disposed) return; disposed = true; DisposeHandles(handles); }
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct FileInformation
        {
            internal uint Attributes, CreatedLow, CreatedHigh, LastAccessLow, LastAccessHigh, LastWriteLow, LastWriteHigh;
            internal uint VolumeSerial, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
        }

    }
}
