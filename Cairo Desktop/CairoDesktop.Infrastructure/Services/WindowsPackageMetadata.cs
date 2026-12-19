// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace CairoDesktop.Infrastructure.Services
{
    // The target has no public WinRT projection. Use the stable Windows Runtime ABI
    // without importing internal ManagedShell projections or adding an SDK package.
    internal static class WindowsPackageMetadata
    {
        internal static PackagedIdentity Find(string exactAumid, string packageFamily, out WindowsIdentitySource.PackageStage stage)
        {
            stage = WindowsIdentitySource.PackageStage.InvalidKey;
            int initialized = RoInitialize(Thread.CurrentThread.GetApartmentState() == ApartmentState.STA ? 0u : 1u);
            Marshal.ThrowExceptionForHR(initialized);
            IntPtr className = IntPtr.Zero, key = IntPtr.Zero;
            IAppInfoStatics factory = null;
            IAppInfo app = null;
            IAppDisplayInfo display = null;
            try
            {
                const string runtimeClass = "Windows.ApplicationModel.AppInfo";
                WindowsCreateString(runtimeClass, (uint)runtimeClass.Length, out className);
                RoGetActivationFactory(className, typeof(IAppInfoStatics).GUID, out factory);
                stage = WindowsIdentitySource.PackageStage.ApiReady;
                WindowsCreateString(exactAumid, (uint)exactAumid.Length, out key);
                factory.GetFromAppUserModelId(key, out app);
                if (app == null) return null;
                app.GetAppUserModelId(out var id);
                if (!string.Equals(TakeString(id), exactAumid, StringComparison.Ordinal)) return null;
                stage = WindowsIdentitySource.PackageStage.ExactEntry;
                app.GetPackageFamilyName(out var family);
                if (!string.Equals(TakeString(family), packageFamily, StringComparison.Ordinal)) return null;
                stage = WindowsIdentitySource.PackageStage.PackageFamily;
                app.GetDisplayInfo(out display);
                if (display == null) return null;
                display.GetDisplayName(out var label);
                stage = WindowsIdentitySource.PackageStage.Registered;
                return new PackagedIdentity(exactAumid, TakeString(label), true);
            }
            finally
            {
                WindowsIdentitySource.Release(display);
                WindowsIdentitySource.Release(app);
                WindowsIdentitySource.Release(factory);
                WindowsDeleteString(key);
                WindowsDeleteString(className);
                RoUninitialize();
            }
        }

        private static string TakeString(IntPtr value)
        {
            try { return Marshal.PtrToStringUni(WindowsGetStringRawBuffer(value, out uint length), checked((int)length)); }
            finally { WindowsDeleteString(value); }
        }

        // IInspectable's three slots follow IUnknown. Declare them explicitly: .NET
        // built-in COM interop cannot marshal InterfaceIsIInspectable on this target.
        [ComImport, Guid("cf1f782a-e48b-4f0c-9b0b-79c3f8957dd7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAppInfoStatics
        {
            void GetIids(out uint count, out IntPtr iids);
            void GetRuntimeClassName(out IntPtr name);
            void GetTrustLevel(out int level);
            void GetCurrent(out IAppInfo value);
            void GetFromAppUserModelId(IntPtr id, out IAppInfo value);
        }
        [ComImport, Guid("cf7f59b3-6a09-4de8-a6c0-5792d56880d1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAppInfo
        {
            void GetIids(out uint count, out IntPtr iids);
            void GetRuntimeClassName(out IntPtr name);
            void GetTrustLevel(out int level);
            void GetId(out IntPtr value);
            void GetAppUserModelId(out IntPtr value);
            void GetDisplayInfo(out IAppDisplayInfo value);
            void GetPackageFamilyName(out IntPtr value);
        }
        [ComImport, Guid("1aeb1103-e4d4-41aa-a4f6-c4a276e79eac"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAppDisplayInfo
        {
            void GetIids(out uint count, out IntPtr iids);
            void GetRuntimeClassName(out IntPtr name);
            void GetTrustLevel(out int level);
            void GetDisplayName(out IntPtr value);
        }

        [DllImport("combase.dll")] private static extern int RoInitialize(uint type);
        [DllImport("combase.dll")] private static extern void RoUninitialize();
        [DllImport("combase.dll", PreserveSig = false)] private static extern void RoGetActivationFactory(IntPtr className, [In, MarshalAs(UnmanagedType.LPStruct)] Guid iid, out IAppInfoStatics factory);
        [DllImport("combase.dll", CharSet = CharSet.Unicode, ExactSpelling = true, PreserveSig = false)] private static extern void WindowsCreateString(string value, uint length, out IntPtr result);
        [DllImport("combase.dll")] private static extern int WindowsDeleteString(IntPtr value);
        [DllImport("combase.dll")] private static extern IntPtr WindowsGetStringRawBuffer(IntPtr value, out uint length);
    }
}
