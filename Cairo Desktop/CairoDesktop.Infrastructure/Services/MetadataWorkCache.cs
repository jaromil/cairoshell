// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CairoDesktop.Infrastructure.Services
{
    // Pending entries occupy capacity until their worker settles, even if every
    // caller cancels. No unbounded queue or eviction of an active native call.
    internal sealed class MetadataWorkCache<TKey, TValue> : IDisposable where TKey : notnull where TValue : class
    {
        private readonly object gate = new object();
        private readonly Dictionary<TKey, Entry> entries = new Dictionary<TKey, Entry>();
        private readonly int capacity;
        private readonly TimeProvider clock;
        private readonly TimeSpan missLifetime;
        private readonly Func<TValue, bool> isMiss;
        private readonly CancellationTokenSource shutdown = new CancellationTokenSource();
        private TaskCompletionSource idle = Completed();
        private int workers;
        private long sequence;
        private bool disposed;

        internal MetadataWorkCache(int capacity, TimeProvider clock, TimeSpan missLifetime, Func<TValue, bool> isMiss)
        {
            if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            this.capacity = capacity; this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
            this.missLifetime = missLifetime; this.isMiss = isMiss ?? throw new ArgumentNullException(nameof(isMiss));
        }
        internal int Count { get { lock (gate) return entries.Count; } }
        internal int WaitingCount { get { lock (gate) return entries.Values.Sum(x => x.Waiters); } }
        internal Task WhenIdle { get { lock (gate) return idle.Task; } }

        internal Task<TValue> GetAsync(TKey key, Func<TValue> read, CancellationToken cancellationToken, bool shortLifetime = false)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Entry entry;
            bool start = false;
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                var now = clock.GetUtcNow();
                foreach (var old in entries.Where(x => x.Value.Settled && x.Value.Expires <= now).Select(x => x.Key).ToArray()) entries.Remove(old);
                if (!entries.TryGetValue(key, out entry))
                {
                    if (entries.Count == capacity)
                    {
                        var victim = entries.Where(x => x.Value.Settled).OrderBy(x => x.Value.Touched).FirstOrDefault();
                        if (victim.Value == null) return Task.FromResult<TValue>(null);
                        entries.Remove(victim.Key);
                    }
                    entry = new Entry { ShortLifetime = shortLifetime }; entries.Add(key, entry); start = true;
                    if (workers++ == 0) idle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                }
                entry.Waiters++; entry.Touched = ++sequence;
            }
            if (start) _ = Task.Run(() => Complete(key, entry, read));
            return Await(entry, cancellationToken);
        }

        private async Task<TValue> Await(Entry entry, CancellationToken token)
        {
            try { return await entry.Result.Task.WaitAsync(token).ConfigureAwait(false); }
            finally { lock (gate) entry.Waiters--; }
        }
        private void Complete(TKey key, Entry entry, Func<TValue> read)
        {
            TValue value = null; Exception failure = null; bool miss = true;
            try { shutdown.Token.ThrowIfCancellationRequested(); value = read(); miss = entry.ShortLifetime || isMiss(value); }
            catch (Exception ex) { failure = ex; }
            lock (gate)
            {
                bool current = !disposed && entries.TryGetValue(key, out var stored) && ReferenceEquals(stored, entry);
                if (current && entry.Waiters > 0)
                {
                    entry.Settled = true;
                    entry.Expires = failure != null || miss ? clock.GetUtcNow() + missLifetime : DateTimeOffset.MaxValue;
                    if (failure != null) entry.Result.TrySetException(failure); else entry.Result.TrySetResult(value);
                }
                else
                {
                    if (current) entries.Remove(key);
                    entry.Result.TrySetCanceled(); // no insertion after abandonment or shutdown
                }
                if (--workers == 0) idle.TrySetResult();
            }
        }
        public void Dispose()
        {
            lock (gate)
            {
                if (disposed) return; disposed = true;
                shutdown.Cancel();
                foreach (var entry in entries.Values) entry.Result.TrySetCanceled(shutdown.Token);
                entries.Clear();
            }
        }
        private static TaskCompletionSource Completed()
        { var result = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); result.SetResult(); return result; }
        private sealed class Entry
        {
            internal readonly TaskCompletionSource<TValue> Result = new TaskCompletionSource<TValue>(TaskCreationOptions.RunContinuationsAsynchronously);
            internal DateTimeOffset Expires = DateTimeOffset.MaxValue;
            internal long Touched;
            internal bool Settled;
            internal bool ShortLifetime;
            internal int Waiters;
        }
    }
}
