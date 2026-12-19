// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using CairoDesktop.Common;
using CairoDesktop.Infrastructure.Services;
using Xunit;
using Xunit.Abstractions;
using static CairoDesktop.Infrastructure.Services.WindowsIdentitySource;

namespace CairoDesktop.Tests
{
    public sealed class WindowsIdentitySampleTests
    {
        private readonly ITestOutputHelper output;
        public WindowsIdentitySampleTests(ITestOutputHelper output) => this.output = output;

        [Fact]
        public void HostedWindowsNativeIdentitySample()
        {
            // This test mutates only its own hidden HWNDs, never the desktop or shell.
            // It is required (no skips) in the approved fresh hosted verification channel.
            if (!string.Equals(Environment.GetEnvironmentVariable("GITHUB_ACTIONS"), "true", StringComparison.Ordinal) ||
                Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT") != "github-hosted" ||
                Environment.GetEnvironmentVariable("GITHUB_REPOSITORY") != "LuganoPlanB/plan-b-windows")
            { output.WriteLine("Native sample not executed: requires fresh GitHub-hosted Windows."); return; }
            Assert.True(OperatingSystem.IsWindows());
            Assert.Equal(Architecture.X64, RuntimeInformation.ProcessArchitecture);
            using var apartment = new ComApartment();
            var source = new WindowsIdentitySource();
            var lookup = new WindowIdentityLookup(source);
            var entries = FindRegisteredEntries(source);
            Assert.Equal(2, entries.Count);
            var windows = new List<IntPtr>();
            try
            {
                foreach (var entry in entries)
                {
                    var window = CreateWindowExW(0, "STATIC", "", 0, 0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                    Assert.NotEqual(IntPtr.Zero, window);
                    windows.Add(window);
                    SetId(window, entry.Aumid);
                    var snapshot = lookup.Read(window);
                    Assert.Equal(entry.Aumid, snapshot.Name.ExactAumid);
                    Assert.Equal(entry.DisplayName, snapshot.Name.PackagedName);
                    Assert.Equal(AppNameSource.PackagedName, new AppNameResolver().Resolve(snapshot.Name).Source);
                    Assert.Equal((uint)Environment.ProcessId, snapshot.ProcessId);
                    Assert.False(string.IsNullOrEmpty(source.GetPackageRevision(entry.Aumid)));
                    var fresh = lookup.Capture(window);
                    Assert.NotNull(fresh);
                    Assert.Equal(entry.DisplayName, lookup.ReadMetadata(fresh.Key(System.Globalization.CultureInfo.CurrentUICulture.Name)).PackagedName);
                    Assert.True(lookup.IsCurrent(fresh));
                }
                Assert.NotEqual(entries[0].Aumid, entries[1].Aumid);
                Assert.NotEqual(entries[0].DisplayName, entries[1].DisplayName);
                output.WriteLine("PASS two genuine registered localized app entries; explicit HWND IDs on one process; exact AppsFolder metadata.");
                output.WriteLine("PASS GetPackagesByPackageFamily fresh revisions and metadata capture/read/revalidation for both genuine entries.");
                SetId(windows[0], null);
                Assert.Null(source.GetWindowAumid(windows[0]));
                var classic = lookup.Read(windows[0]);
                Assert.False(string.IsNullOrEmpty(classic.Name.ExecutableLeaf));
                Assert.Null(classic.Name.PackagedName);
                Assert.Null(classic.Name.ExactAumid);
                output.WriteLine("PASS classic Win32 image and missing explicit identity.");
                using (var denied = Native.OpenProcess(0x100000, false, (uint)Environment.ProcessId)) // SYNCHRONIZE only
                {
                    Assert.False(denied.IsInvalid);
                    Assert.Null(ReadProcess(denied));
                }
                output.WriteLine("PASS native insufficient-rights handle denied process metadata.");
                using (var exiting = Process.Start(new ProcessStartInfo("cmd.exe", "/d /q /c pause")
                    { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true }))
                {
                    try
                    {
                        var during = new ExitingSource(source, exiting);
                        Assert.Equal(0u, new WindowIdentityLookup(during).Read(windows[0]).ProcessId);
                        Assert.True(during.SnapshotRead);
                        Assert.True(exiting.HasExited);
                    }
                    finally
                    {
                        exiting.StandardInput.Close();
                        if (!exiting.HasExited) { exiting.Kill(); Assert.True(exiting.WaitForExit(10000)); }
                    }
                }
                output.WriteLine("PASS owned process exits DURING lookup after native snapshot; stale identity discarded.");
                SetId(windows[0], "NoSuchSyntheticPackage_abc!Missing");
                Assert.Null(lookup.Read(windows[0]).Name.PackagedName);
            }
            finally
            {
                foreach (var window in windows)
                {
                    try { SetId(window, null); }
                    finally { Assert.True(DestroyWindow(window)); }
                }
            }
            Assert.Equal(0u, lookup.Read(IntPtr.Zero).ProcessId);
            output.WriteLine("PASS all owned HWND properties cleared to VT_EMPTY and windows destroyed; no retained native resources.");
        }

        internal List<PackagedIdentity> FindRegisteredEntries(WindowsIdentitySource source)
        {
            var results = new List<PackagedIdentity>();
            int total = 0, eligible = 0, registered = 0, errors = 0;
            var stages = new Dictionary<PackageStage, int>();
            SHCreateItemFromParsingName("shell:AppsFolder", IntPtr.Zero, typeof(IShellItem2).GUID, out var folder);
            object enumerator = null;
            try
            {
                var handler = new Guid("94f60519-2850-4924-aa5a-d15e84868039");
                var iid = typeof(IEnumShellItems).GUID;
                folder.BindToHandler(IntPtr.Zero, ref handler, ref iid, out enumerator);
                var items = (IEnumShellItems)enumerator;
                while (items.Next(1, out var item, out uint count) == 0 && count == 1)
                {
                    total++;
                    try
                    {
                        item.GetDisplayName(0x80018001, out var text); // parent-relative parsing ID
                        string id;
                        try { id = Marshal.PtrToStringUni(text); }
                        finally { Marshal.FreeCoTaskMem(text); }
                        if (!WindowIdentityLookup.IsPackageAumid(id)) continue;
                        eligible++;
                        PackagedIdentity entry;
                        try
                        {
                            entry = source.FindPackage(id, out var stage);
                            stages[stage] = stages.TryGetValue(stage, out int seen) ? seen + 1 : 1;
                        }
                        catch (Exception ex) when (ex is COMException ||
                            (ex is InvalidCastException && ex.HResult == unchecked((int)0x80004002)))
                        { errors++; output.WriteLine("Package lookup HRESULT {0:X8}", ex.HResult); continue; }
                        if (entry?.VerifiedPackage == true) registered++;
                        if (entry?.VerifiedPackage == true && new AppNameResolver().Resolve(new AppNameInput(id, PackagedName: entry.DisplayName)).Source == AppNameSource.PackagedName &&
                            !results.Exists(x => x.Aumid == id || x.DisplayName == entry.DisplayName)) results.Add(entry);
                        if (results.Count == 2) break;
                    }
                    finally { Release(item); }
                }
            }
            finally
            {
                Release(enumerator); Release(folder);
                output.WriteLine("Package inventory total={0} eligible={1} registered={2} safeDistinct={3} errors={4}", total, eligible, registered, results.Count, errors);
                foreach (var stage in stages) output.WriteLine("Package stage {0}: {1}", stage.Key, stage.Value);
            }
            return results;
        }

        private sealed class ExitingSource : IWindowIdentitySource
        {
            private readonly WindowsIdentitySource source;
            private readonly Process process;
            internal bool SnapshotRead;
            internal ExitingSource(WindowsIdentitySource source, Process process) { this.source = source; this.process = process; }
            public uint GetProcessId(IntPtr window) => (uint)process.Id;
            public string GetWindowAumid(IntPtr window) => source.GetWindowAumid(window);
            public ProcessIdentity ReadProcess(uint processId)
            {
                var snapshot = source.ReadProcess(processId);
                Assert.NotNull(snapshot);
                SnapshotRead = true;
                process.StandardInput.WriteLine("x");
                process.StandardInput.Flush();
                process.StandardInput.Close();
                Assert.True(process.WaitForExit(10000));
                return snapshot;
            }
            public bool IsProcessCurrent(uint processId, long started) => source.IsProcessCurrent(processId, started);
            public PackagedIdentity FindPackage(string exactAumid) => source.FindPackage(exactAumid);
        }

        private static void SetId(IntPtr window, string id)
        {
            Native.SHGetPropertyStoreForWindow(window, typeof(IPropertyStore).GUID, out var store);
            var key = new PropertyKey(5);
            var value = new PropVariant { Type = id == null ? (ushort)0 : (ushort)31, Pointer = id == null ? IntPtr.Zero : Marshal.StringToCoTaskMemUni(id) };
            try { store.SetValue(ref key, ref value); }
            finally { Native.PropVariantClear(ref value); Release(store); }
        }

        // AppsFolder is an inventory fixture only, never a production naming source.
        [ComImport, Guid("7e9fb0d3-919f-4307-ab2e-9b1860310c93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem2
        {
            void BindToHandler(IntPtr context, ref Guid handler, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object value);
            void GetParent(out IShellItem2 parent);
            void GetDisplayName(uint kind, out IntPtr name);
            void GetAttributes(uint mask, out uint attributes);
            void Compare(IShellItem2 other, uint hint, out int order);
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        private static extern void SHCreateItemFromParsingName(string name, IntPtr context, [In, MarshalAs(UnmanagedType.LPStruct)] Guid iid, out IShellItem2 item);
        [ComImport, Guid("70629033-e363-4a28-a567-0db78006e6d7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IEnumShellItems
        {
            [PreserveSig] int Next(uint requested, out IShellItem2 item, out uint fetched);
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateWindowExW(uint extended, string className, string name, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr parameter);
        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DestroyWindow(IntPtr window);
    }
}
