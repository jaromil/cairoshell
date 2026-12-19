// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace CairoDesktop.Infrastructure.Services
{
    // Native adapter: all RCWs, PROPVARIANTs and process handles have call-local ownership.
    internal sealed class WindowsIdentitySource : IWindowIdentitySource
    {
        public uint GetProcessId(IntPtr window) { Native.GetWindowThreadProcessId(window, out uint pid); return pid; }

        public string GetWindowAumid(IntPtr window)
        {
            using var apartment = new ComApartment();
            Native.SHGetPropertyStoreForWindow(window, typeof(IPropertyStore).GUID, out var store);
            try { return ReadString(store, new PropertyKey(5)); }
            finally { Release(store); }
        }

        public ProcessIdentity ReadProcess(uint processId)
        {
            using var handle = Native.OpenProcess(0x101000, false, processId); // QUERY_LIMITED_INFORMATION | SYNCHRONIZE
            if (handle.IsInvalid) return null;
            return ReadProcess(handle);
        }

        internal static ProcessIdentity ReadProcess(SafeProcessHandle handle)
        {
            if (Native.WaitForSingleObject(handle, 0) != 0x102 ||
                !Native.GetProcessTimes(handle, out long started, out _, out _, out _)) return null;
            int length = 32768;
            var path = new StringBuilder(length);
            string image = Native.QueryFullProcessImageName(handle, 0, path, ref length) ? path.ToString() : null;
            uint size = 0;
            string id = null;
            if (Native.GetApplicationUserModelId(handle, ref size, null) == 122 && size > 1 && size <= 131)
            {
                var buffer = new StringBuilder((int)size);
                if (Native.GetApplicationUserModelId(handle, ref size, buffer) == 0) id = buffer.ToString();
            }
            return new ProcessIdentity(id, image, started);
        }

        public bool IsProcessCurrent(uint processId, long started)
        {
            using var handle = Native.OpenProcess(0x101000, false, processId);
            return !handle.IsInvalid && Native.GetProcessTimes(handle, out long current, out _, out _, out _) &&
                current == started && Native.WaitForSingleObject(handle, 0) == 0x102; // WAIT_TIMEOUT: still live
        }

        internal enum PackageStage { InvalidKey, ApiReady, ExactEntry, PackageFamily, Registered }

        public PackagedIdentity FindPackage(string exactAumid) => FindPackage(exactAumid, out _);
        public string GetPackageRevision(string exactAumid) => WindowsPackageRevision.Read(exactAumid);

        internal PackagedIdentity FindPackage(string exactAumid, out PackageStage stage)
        {
            stage = PackageStage.InvalidKey;
            if (!WindowIdentityLookup.IsPackageAumid(exactAumid)) return null;
            return WindowsPackageMetadata.Find(exactAumid, exactAumid.Substring(0, exactAumid.IndexOf('!')), out stage);
        }

        internal static string ReadString(IPropertyStore store, PropertyKey key)
        {
            store.GetValue(ref key, out var value);
            try { return value.Type == 31 ? Marshal.PtrToStringUni(value.Pointer) : null; }
            finally { Native.PropVariantClear(ref value); }
        }

        internal static void Release(object value) { if (value != null && Marshal.IsComObject(value)) Marshal.ReleaseComObject(value); }

        internal sealed class ComApartment : IDisposable
        {
            private readonly int result = Native.CoInitializeEx(IntPtr.Zero, 0); // worker MTA, or existing STA
            public ComApartment() { if (result < 0 && result != unchecked((int)0x80010106)) Marshal.ThrowExceptionForHR(result); }
            public void Dispose() { if (result >= 0) Native.CoUninitialize(); }
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct PropertyKey
        {
            internal Guid Format;
            internal uint Id;
            internal PropertyKey(uint id) { Format = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"); Id = id; }
        }
        [StructLayout(LayoutKind.Explicit, Size = 24)]
        internal struct PropVariant
        {
            [FieldOffset(0)] internal ushort Type;
            [FieldOffset(8)] internal IntPtr Pointer;
        }
        [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IPropertyStore
        {
            void GetCount(out uint count);
            void GetAt(uint index, out PropertyKey key);
            void GetValue(ref PropertyKey key, out PropVariant value);
            void SetValue(ref PropertyKey key, ref PropVariant value);
            void Commit();
        }
        internal static class Native
        {
            [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
            [DllImport("kernel32.dll", SetLastError = true)] internal static extern SafeProcessHandle OpenProcess(uint access, bool inherit, uint pid);
            [DllImport("kernel32.dll", SetLastError = true)] internal static extern uint WaitForSingleObject(SafeProcessHandle handle, uint milliseconds);
            [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool GetProcessTimes(SafeProcessHandle process, out long creation, out long exit, out long kernel, out long user);
            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, StringBuilder path, ref int length);
            [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] internal static extern int GetApplicationUserModelId(SafeProcessHandle process, ref uint length, StringBuilder id);
            [DllImport("shell32.dll", PreserveSig = false)] internal static extern void SHGetPropertyStoreForWindow(IntPtr window, [In, MarshalAs(UnmanagedType.LPStruct)] Guid iid, out IPropertyStore store);
            [DllImport("ole32.dll")] internal static extern int PropVariantClear(ref PropVariant value);
            [DllImport("ole32.dll")] internal static extern int CoInitializeEx(IntPtr reserved, uint flags);
            [DllImport("ole32.dll")] internal static extern void CoUninitialize();
        }
    }
}
