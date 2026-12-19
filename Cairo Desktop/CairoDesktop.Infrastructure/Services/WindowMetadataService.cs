// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using CairoDesktop.Common;
using Microsoft.Extensions.Hosting;

namespace CairoDesktop.Infrastructure.Services
{
    /// <summary>Bounded native work and immutable revision-keyed application metadata.
    /// No window object, alias table or UI callback is held by this singleton.</summary>
    public sealed class WindowMetadataService : IDisposable
    {
        private readonly object gate = new object();
        private readonly WindowIdentityLookup lookup;
        private readonly MetadataWorkCache<WindowMetadataKey, CachedMetadata> cache;
        private readonly CancellationTokenSource shutdown = new CancellationTokenSource();
        private readonly CancellationTokenRegistration stopping;
        private readonly int admissionLimit;
        private TaskCompletionSource idle = Completed();
        private TaskCompletionSource requestIdle = Completed();
        private int probes, requests;
        private bool disposed;

        public WindowMetadataService(WindowIdentityLookup lookup, IHostApplicationLifetime lifetime)
            : this(lookup, lifetime, 128, 256, TimeProvider.System) { }
        internal WindowMetadataService(WindowIdentityLookup lookup, IHostApplicationLifetime lifetime, int capacity, int admissionLimit, TimeProvider clock)
        {
            this.lookup = lookup ?? throw new ArgumentNullException(nameof(lookup));
            if (admissionLimit <= 0) throw new ArgumentOutOfRangeException(nameof(admissionLimit));
            this.admissionLimit = admissionLimit;
            cache = new MetadataWorkCache<WindowMetadataKey, CachedMetadata>(capacity, clock, TimeSpan.FromSeconds(2), IsMiss);
            // Host.StopAsync signals this before waiting for services. This remains
            // effective when GracefullyExit cannot safely dispose a stuck host.
            stopping = lifetime?.ApplicationStopping.Register(Stop) ?? default;
        }
        internal bool IsStopping { get { lock (gate) return disposed; } }
        internal int CachedCount => cache.Count;
        internal int PendingMetadataWaiters => cache.WaitingCount;
        internal Task WhenIdle { get { lock (gate) return Task.WhenAll(requestIdle.Task, idle.Task, cache.WhenIdle); } }
        internal void Publish(ApplicationNameState target, long generation, long ticket, AppNameResult name)
        {
            Action notify;
            lock (gate) { if (disposed) return; notify = target.Commit(generation, ticket, name); }
            notify?.Invoke(); // arbitrary UI subscribers run outside service/session/state locks
        }

        public WindowLabelSession CreateSession(ApplicationNameState target, IntPtr window, SynchronizationContext dispatcher,
            AppNameResolver resolver = null) => new WindowLabelSession(this, target, window, dispatcher, resolver ?? new AppNameResolver());

        public async Task<AppNameInput> ReadAsync(IntPtr window, CultureInfo culture, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(culture);
            cancellationToken.ThrowIfCancellationRequested();
            lock (gate)
            {
                if (disposed) throw new OperationCanceledException();
                if (requests >= admissionLimit) return null;
                if (requests++ == 0) requestIdle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, shutdown.Token);
            try
            {
                var capture = await Probe(() => lookup.Capture(window, linked.Token), linked.Token).ConfigureAwait(false);
                if (capture == null) return null;
                var key = capture.Key(culture.Name);
                var cached = await cache.GetAsync(key, () => ReadMetadata(key), linked.Token,
                    WindowIdentityLookup.IsPackageAumid(key.ExactAumid) && key.PackageRevision == null).ConfigureAwait(false);
                var result = cached?.Name;
                if (result == null || !await Probe(() => lookup.IsCurrent(capture, linked.Token), linked.Token).ConfigureAwait(false)) return null;
                return result;
            }
            finally { lock (gate) if (--requests == 0) requestIdle.TrySetResult(); }
        }
        private CachedMetadata ReadMetadata(WindowMetadataKey key)
        {
            var oldCulture = CultureInfo.CurrentCulture; var oldUi = CultureInfo.CurrentUICulture;
            try
            {
                var culture = CultureInfo.GetCultureInfo(key.Culture);
                CultureInfo.CurrentCulture = culture; CultureInfo.CurrentUICulture = culture;
                var name = lookup.ReadMetadata(key, out bool incomplete, shutdown.Token);
                return name == null ? null : new CachedMetadata(name, incomplete);
            }
            finally { CultureInfo.CurrentCulture = oldCulture; CultureInfo.CurrentUICulture = oldUi; }
        }
        private async Task<T> Probe<T>(Func<T> read, CancellationToken token)
        {
            lock (gate)
            {
                if (disposed) throw new OperationCanceledException();
                if (probes >= admissionLimit) return default;
                if (probes++ == 0) idle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            var work = Task.Run(() =>
            {
                try { token.ThrowIfCancellationRequested(); return read(); }
                finally { lock (gate) if (--probes == 0) idle.TrySetResult(); }
            });
            _ = work.ContinueWith(task => { _ = task.Exception; }, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return await work.WaitAsync(token).ConfigureAwait(false);
        }
        private static bool IsMiss(CachedMetadata metadata)
        {
            if (metadata == null || metadata.Incomplete) return true;
            var input = metadata.Name;
            bool Usable(string text) => AppNameText.TryNormalize(text, out var safe) && !string.Equals(safe, input.ExactAumid, StringComparison.Ordinal);
            return WindowIdentityLookup.IsPackageAumid(input.ExactAumid) && !Usable(input.PackagedName) ||
                !Usable(input.PackagedName) && !Usable(input.ProductName) && !Usable(input.FileDescription);
        }
        private void Stop()
        {
            lock (gate)
            {
                if (disposed) return; disposed = true;
                shutdown.Cancel(); cache.Dispose();
            }
        }
        public void Dispose() { Stop(); stopping.Dispose(); }
        private static TaskCompletionSource Completed()
        { var result = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); result.SetResult(); return result; }
        private sealed record CachedMetadata(AppNameInput Name, bool Incomplete)
        {
            public override string ToString() => nameof(CachedMetadata);
        }
    }
}
