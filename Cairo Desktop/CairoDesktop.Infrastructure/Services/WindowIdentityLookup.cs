// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using CairoDesktop.Common;

namespace CairoDesktop.Infrastructure.Services
{
    // This boundary is consumed by WindowIdentityLookup. Implementations own and release
    // their native resources within each call; no COM object or process escapes to a caller.
    internal interface IWindowIdentitySource
    {
        uint GetProcessId(IntPtr window);
        string GetWindowAumid(IntPtr window);
        ProcessIdentity ReadProcess(uint processId);
        bool IsProcessCurrent(uint processId, long started);
        PackagedIdentity FindPackage(string exactAumid);
    }

    internal sealed record ProcessIdentity(string Aumid, string ImagePath, long Started)
    {
        public override string ToString() => nameof(ProcessIdentity);
    }

    internal sealed record PackagedIdentity(string Aumid, string DisplayName, bool VerifiedPackage)
    {
        public override string ToString() => nameof(PackagedIdentity);
    }

    public sealed record WindowIdentitySnapshot(uint ProcessId, long ProcessStarted, string ImagePath, AppNameInput Name, ImageRevision ImageRevision = null)
    {
        public override string ToString() => nameof(WindowIdentitySnapshot);
    }

    /// <summary>Reads optional metadata on a worker. It never reads window text.
    /// The caller must still check its window lifetime before publishing a result.</summary>
    public sealed class WindowIdentityLookup
    {
        private readonly IWindowIdentitySource source;
        private readonly FileMetadataLookup files;
        public WindowIdentityLookup() : this(new FileMetadataLookup()) { }
        public WindowIdentityLookup(FileMetadataLookup files) : this(new WindowsIdentitySource(), files) { }
        internal WindowIdentityLookup(IWindowIdentitySource source, FileMetadataLookup files = null)
        { this.source = source ?? throw new ArgumentNullException(nameof(source)); this.files = files; }

        public Task<WindowIdentitySnapshot> ReadAsync(IntPtr window, CancellationToken cancellationToken = default) =>
            Task.Run(() => { cancellationToken.ThrowIfCancellationRequested(); return Read(window); }, cancellationToken);

        internal WindowIdentitySnapshot Read(IntPtr window)
        {
            var pid = Optional(() => source.GetProcessId(window));
            if (pid == 0) return Empty();
            // Explicit window IDs also apply to packaged desktop apps. Never gate on IsUWP.
            var windowId = Optional(() => source.GetWindowAumid(window));
            var process = Optional(() => source.ReadProcess(pid));
            var id = string.IsNullOrEmpty(windowId) ? process?.Aumid : windowId;
            PackagedIdentity package = null;
            if (IsPackageAumid(id)) package = Optional(() => source.FindPackage(id));
            var name = package?.VerifiedPackage == true && string.Equals(package.Aumid, id, StringComparison.Ordinal)
                ? package.DisplayName : null;
            var path = process?.ImagePath;
            var image = files?.Read(path);
            if (Optional(() => source.GetProcessId(window)) != pid ||
                (process != null && !Optional(() => source.IsProcessCurrent(pid, process.Started)))) return Empty();
            // A host basename remains recognizable to the L1 host policy, never a child's name.
            var leaf = path?.Substring(Math.Max(path.LastIndexOf('\\'), path.LastIndexOf('/')) + 1);
            var input = new AppNameInput(id, leaf, name);
            return new WindowIdentitySnapshot(pid, process?.Started ?? 0, path, image?.ApplyTo(input) ?? input, image?.Revision);
        }

        internal static bool IsPackageAumid(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length > 130) return false;
            int bang = id.IndexOf('!');
            if (bang <= 0 || bang == id.Length - 1 || bang != id.LastIndexOf('!')) return false;
            // Reject parsing paths before passing opaque package keys to Shell.
            foreach (char c in id)
                if (!(char.IsAsciiLetterOrDigit(c) || c == '.' || c == '_' || c == '-' || c == '!')) return false;
            return true;
        }

        private static WindowIdentitySnapshot Empty() => new WindowIdentitySnapshot(0, 0, null, new AppNameInput());
        private static T Optional<T>(Func<T> read)
        {
            try { return read(); }
            catch (Exception ex) when (ex is Win32Exception || ex is COMException || ex is IOException ||
                ex is UnauthorizedAccessException || ex is InvalidOperationException || ex is ArgumentException ||
                ex is NotSupportedException || ex is EntryPointNotFoundException || ex is DllNotFoundException ||
                (ex is InvalidCastException && ex.HResult == unchecked((int)0x80004002)))
            { return default; } // Never log optional metadata or third-party exception messages.
        }
    }
}
