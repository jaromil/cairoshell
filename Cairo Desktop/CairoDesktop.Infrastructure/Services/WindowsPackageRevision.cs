// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;

namespace CairoDesktop.Infrastructure.Services
{
    internal static class WindowsPackageRevision
    {
        internal static string Read(string aumid)
        {
            if (!WindowIdentityLookup.IsPackageAumid(aumid)) return null;
            string family = aumid.Substring(0, aumid.IndexOf('!'));
            uint count = 0, characters = 0;
            int status = GetPackagesByPackageFamily(family, ref count, IntPtr.Zero, ref characters, IntPtr.Zero);
            if (status != 122 || count == 0 || count > 64 || characters == 0 || characters > 32768) return null;
            uint capacity = count;
            IntPtr names = Marshal.AllocHGlobal(checked((int)count * IntPtr.Size));
            IntPtr buffer = IntPtr.Zero;
            try
            {
                buffer = Marshal.AllocHGlobal(checked((int)characters * 2));
                if (GetPackagesByPackageFamily(family, ref count, names, ref characters, buffer) != 0 || count == 0 || count > capacity) return null;
                var packages = new string[count];
                for (int i = 0; i < count; i++)
                {
                    packages[i] = Marshal.PtrToStringUni(Marshal.ReadIntPtr(names, i * IntPtr.Size));
                    if (string.IsNullOrEmpty(packages[i])) return null;
                }
                Array.Sort(packages, StringComparer.Ordinal);
                return string.Join("|", packages); // opaque revision, never display metadata
            }
            finally { Marshal.FreeHGlobal(buffer); Marshal.FreeHGlobal(names); }
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int GetPackagesByPackageFamily(string family, ref uint count, IntPtr names, ref uint bufferLength, IntPtr buffer);
    }
}
