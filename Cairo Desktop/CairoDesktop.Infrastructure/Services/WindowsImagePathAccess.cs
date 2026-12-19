// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace CairoDesktop.Infrastructure.Services
{
    // Thin native adapter. Eligibility, lease ownership and revision decisions
    // remain in the registered deterministic WindowsImageMetadataSource.
    internal sealed class WindowsImagePathAccess : IImagePathAccess
    {
        public string GetDeviceMapping(string drive)
        {
            var mapping = new StringBuilder(32768);
            return Native.QueryDosDevice(drive, mapping, mapping.Capacity) == 0 ? null : mapping.ToString();
        }
        public SafeFileHandle OpenPath(string path, uint access, uint share) =>
            Native.CreateFile(path, access, share, IntPtr.Zero, 3, 0x02300000, IntPtr.Zero); // OPEN_REPARSE_POINT | BACKUP_SEMANTICS | OPEN_NO_RECALL
        public string GetVersionPath(SafeFileHandle file)
        {
            var path = new StringBuilder(32768);
            uint size = Native.GetFinalPathNameByHandle(file, path, path.Capacity, 1); // VOLUME_NAME_GUID, normalized
            return size > 0 && size < path.Capacity ? path.ToString() : null;
        }
        public bool GetInformation(SafeFileHandle file, out WindowsImageMetadataSource.FileInformation information) => Native.GetFileInformationByHandle(file, out information);
        public ImageVersionFields ReadVersion(string path)
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            return new ImageVersionFields(info.ProductName, info.FileDescription);
        }

        internal static class Native
        {
            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] internal static extern uint QueryDosDevice(string drive, StringBuilder target, int length);
            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] internal static extern uint GetFinalPathNameByHandle(SafeFileHandle file, StringBuilder path, int capacity, uint flags);
            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] internal static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
            [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool GetFileInformationByHandle(SafeFileHandle file, out WindowsImageMetadataSource.FileInformation information);
        }
    }
}
