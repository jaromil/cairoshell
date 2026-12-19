// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.ComponentModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CairoDesktop.Common;

namespace CairoDesktop.Infrastructure.Services
{
    public sealed record ImageRevision(uint Volume, ulong FileId, ulong Length, long LastWrite)
    {
        public override string ToString() => nameof(ImageRevision);
    }

    internal sealed record ImageVersionFields(string ProductName, string FileDescription)
    {
        public override string ToString() => nameof(ImageVersionFields);
    }

    public sealed record ImageMetadata(string ExecutableLeaf, string ProductName, string FileDescription, ImageRevision Revision)
    {
        public AppNameInput ApplyTo(AppNameInput input) => input with
        { ExecutableLeaf = ExecutableLeaf, ProductName = ProductName, FileDescription = FileDescription };
        public override string ToString() => nameof(ImageMetadata);
    }

    // Consumed by FileMetadataLookup. A lease holds the image and all ancestors
    // stable through one query. No handles leave the owning worker call.
    internal interface IImageMetadataSource
    {
        IImageMetadataLease OpenLocalImage(string path);
    }
    internal interface IImageMetadataLease : IDisposable
    {
        ImageRevision ReadRevision();
        ImageVersionFields ReadVersion();
    }

    public sealed class FileMetadataLookup
    {
        private readonly IImageMetadataSource source;
        public FileMetadataLookup() : this(new WindowsImageMetadataSource()) { }
        internal FileMetadataLookup(IImageMetadataSource source) => this.source = source ?? throw new ArgumentNullException(nameof(source));

        public Task<ImageMetadata> ReadAsync(string path, CancellationToken cancellationToken = default) =>
            Task.Run(() => { cancellationToken.ThrowIfCancellationRequested(); return Read(path); }, cancellationToken);

        internal ImageRevision ReadRevision(string path)
        {
            if (!TryImagePath(path, out _)) return null;
            try { using var lease = source.OpenLocalImage(path); return lease?.ReadRevision(); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is Win32Exception ||
                ex is ArgumentException || ex is NotSupportedException || ex is EntryPointNotFoundException || ex is DllNotFoundException)
            { return null; }
        }

        internal ImageMetadata Read(string path)
        {
            if (!TryImagePath(path, out var leaf)) return null;
            try
            {
                using var lease = source.OpenLocalImage(path);
                if (lease == null) return null;
                var before = lease.ReadRevision();
                if (before == null) return null;
                var version = lease.ReadVersion(); // exactly one FileVersionInfo call per accepted lease
                if (before != lease.ReadRevision()) return null;
                return new ImageMetadata(leaf, version?.ProductName, version?.FileDescription, before);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is Win32Exception ||
                ex is ArgumentException || ex is NotSupportedException || ex is EntryPointNotFoundException || ex is DllNotFoundException)
            { return null; } // Metadata and third-party exception messages are never diagnostic text.
        }

        internal static bool TryImagePath(string path, out string leaf)
        {
            leaf = null;
            if (string.IsNullOrEmpty(path) || path.Length < 7 || path.Length > 32760 ||
                !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\') return false;
            var parts = path.Substring(3).Split('\\');
            foreach (var part in parts)
            {
                if (part.Length == 0 || part.Length > 255 || part.EndsWith(' ') || part.EndsWith('.') || part == "." || part == "..") return false;
                foreach (char c in part)
                    if (char.IsControl(c) || c is '/' or ':' or '<' or '>' or '"' or '|' or '?' or '*') return false;
                var stem = part.Split('.')[0].TrimEnd(' ');
                if (stem.Equals("CON", StringComparison.OrdinalIgnoreCase) || stem.Equals("PRN", StringComparison.OrdinalIgnoreCase) ||
                    stem.Equals("CONIN$", StringComparison.OrdinalIgnoreCase) || stem.Equals("CONOUT$", StringComparison.OrdinalIgnoreCase) ||
                    stem.Equals("AUX", StringComparison.OrdinalIgnoreCase) || stem.Equals("NUL", StringComparison.OrdinalIgnoreCase) ||
                    (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase) || stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) &&
                        (stem[3] is >= '0' and <= '9' or '¹' or '²' or '³'))) return false;
            }
            var last = parts[parts.Length - 1];
            if (!last.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || last.Length <= 4) return false;
            leaf = last;
            return true;
        }

        internal static bool IsLocalDiskMapping(string device)
        {
            const string prefix = @"\Device\HarddiskVolume";
            if (device == null || !device.StartsWith(prefix, StringComparison.Ordinal) || device.Length == prefix.Length) return false;
            foreach (char c in device.Substring(prefix.Length)) if (!char.IsAsciiDigit(c)) return false;
            return true;
        }

        internal static bool IsEligibleAttributes(uint attributes, bool directory)
        {
            const uint avoid = 0x400 | 0x1000 | 0x40000 | 0x400000; // reparse, offline, recall on open/data access
            return (attributes & avoid) == 0 && ((attributes & 0x10) != 0) == directory;
        }
    }
}
