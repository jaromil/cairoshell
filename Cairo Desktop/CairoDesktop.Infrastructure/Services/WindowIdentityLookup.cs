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
        string GetPackageRevision(string exactAumid) => null;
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

    internal sealed record WindowMetadataKey(string ExactAumid, string ImagePath, ImageRevision ImageRevision, string PackageRevision, string Culture)
    {
        public override string ToString() => nameof(WindowMetadataKey);
    }
    internal sealed record WindowMetadataCapture(IntPtr Window, uint ProcessId, long ProcessStarted, string WindowAumid,
        string ProcessAumid, string ImagePath, ImageRevision ImageRevision, string PackageRevision)
    {
        internal WindowMetadataKey Key(string culture) => new WindowMetadataKey(
            string.IsNullOrEmpty(WindowAumid) ? ProcessAumid : WindowAumid, ImagePath, ImageRevision, PackageRevision, culture);
        public override string ToString() => nameof(WindowMetadataCapture);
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
                !string.Equals(windowId, Optional(() => source.GetWindowAumid(window)), StringComparison.Ordinal) ||
                (process != null && !Optional(() => source.IsProcessCurrent(pid, process.Started)))) return Empty();
            // A host basename remains recognizable to the L1 host policy, never a child's name.
            var leaf = path?.Substring(Math.Max(path.LastIndexOf('\\'), path.LastIndexOf('/')) + 1);
            var input = new AppNameInput(id, leaf, name);
            return new WindowIdentitySnapshot(pid, process?.Started ?? 0, path, image?.ApplyTo(input) ?? input, image?.Revision);
        }

        internal WindowMetadataCapture Capture(IntPtr window, CancellationToken token = default)
        {
            token.ThrowIfCancellationRequested();
            uint pid = Optional(() => source.GetProcessId(window));
            token.ThrowIfCancellationRequested();
            if (pid == 0) return null;
            string explicitId = Optional(() => source.GetWindowAumid(window));
            var process = Optional(() => source.ReadProcess(pid));
            token.ThrowIfCancellationRequested();
            string exactId = string.IsNullOrEmpty(explicitId) ? process?.Aumid : explicitId;
            string packageRevision = IsPackageAumid(exactId) ? Optional(() => source.GetPackageRevision(exactId)) : null;
            token.ThrowIfCancellationRequested();
            var imageRevision = files?.ReadRevision(process?.ImagePath);
            token.ThrowIfCancellationRequested();
            if (Optional(() => source.GetProcessId(window)) != pid ||
                !string.Equals(explicitId, Optional(() => source.GetWindowAumid(window)), StringComparison.Ordinal) ||
                process != null && !Optional(() => source.IsProcessCurrent(pid, process.Started))) return null;
            return new WindowMetadataCapture(window, pid, process?.Started ?? 0, explicitId, process?.Aumid,
                process?.ImagePath, imageRevision, packageRevision);
        }

        internal AppNameInput ReadMetadata(WindowMetadataKey key, CancellationToken token = default)
            => ReadMetadata(key, out _, token);

        internal AppNameInput ReadMetadata(WindowMetadataKey key, out bool incomplete, CancellationToken token = default)
        {
            incomplete = false;
            token.ThrowIfCancellationRequested();
            var package = IsPackageAumid(key.ExactAumid) ? Optional(() => source.FindPackage(key.ExactAumid)) : null;
            token.ThrowIfCancellationRequested();
            string packagedName = package?.VerifiedPackage == true && string.Equals(package.Aumid, key.ExactAumid, StringComparison.Ordinal) ? package.DisplayName : null;
            var image = key.ImageRevision != null ? files?.Read(key.ImagePath) : null;
            token.ThrowIfCancellationRequested();
            if (key.ImageRevision != null)
            {
                // A failed optional version query is not evidence that the file
                // changed. Preserve independent identity/name inputs while still
                // discarding an observed replacement and requiring final validation.
                var revision = image?.Revision ?? files?.ReadRevision(key.ImagePath);
                if (revision != null && revision != key.ImageRevision) return null;
                incomplete = image == null;
            }
            if (key.PackageRevision != null)
            {
                string revision = Optional(() => source.GetPackageRevision(key.ExactAumid));
                if (revision != null && !string.Equals(key.PackageRevision, revision, StringComparison.Ordinal)) return null;
                incomplete |= revision == null;
            }
            var path = key.ImagePath;
            string leaf = path?.Substring(Math.Max(path.LastIndexOf('\\'), path.LastIndexOf('/')) + 1);
            var input = new AppNameInput(key.ExactAumid, leaf, packagedName);
            return image?.ApplyTo(input) ?? input;
        }

        internal bool IsCurrent(WindowMetadataCapture capture, CancellationToken token = default) => capture != null && Capture(capture.Window, token) == capture;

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
