// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CairoDesktop.Common;
using CairoDesktop.Infrastructure.Services;

namespace CairoDesktop.Taskbar.SupportingClasses
{
    /// <summary>One UI owner's presentation lifetimes. Members are keyed by reference,
    /// never by label; the original window collection remains the command source.</summary>
    public sealed class TaskDisplayNames : INotifyPropertyChanged, IDisposable
    {
        private readonly IEnumerable windows;
        private readonly INotifyCollectionChanged changes;
        private readonly WindowMetadataService metadata;
        private readonly Func<object, IntPtr> handle;
        private readonly SynchronizationContext dispatcher;
        private readonly AppNameResolver resolver;
        private readonly Dictionary<object, Entry> entries = new Dictionary<object, Entry>(ReferenceEqualityComparer.Instance);
        private bool disposed;
        private long nextOrdinal;
        private readonly SemaphoreSlim readers;
        private readonly HashSet<Task> pending = new HashSet<Task>();

        public TaskDisplayNames(IEnumerable windows, WindowMetadataService metadata,
            Func<object, IntPtr> handle, SynchronizationContext dispatcher, AppNameResolver resolver = null)
            : this(windows, metadata, handle, dispatcher, resolver, 16) { }

        internal TaskDisplayNames(IEnumerable windows, WindowMetadataService metadata,
            Func<object, IntPtr> handle, SynchronizationContext dispatcher, AppNameResolver resolver, int concurrency)
        {
            if (concurrency < 1 || concurrency > 16) throw new ArgumentOutOfRangeException(nameof(concurrency));
            readers = new SemaphoreSlim(concurrency);
            this.windows = windows ?? throw new ArgumentNullException(nameof(windows));
            changes = windows as INotifyCollectionChanged ?? throw new ArgumentException("Observable windows required.", nameof(windows));
            this.metadata = metadata;
            this.handle = handle ?? throw new ArgumentNullException(nameof(handle));
            this.dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
            this.resolver = resolver ?? new AppNameResolver();
            changes.CollectionChanged += CollectionChanged;
            Reconcile();
        }

        public event PropertyChangedEventHandler PropertyChanged;
        public string DisplayName
        {
            get
            {
                return GetDisplayName(windows.Cast<object>());
            }
        }
        public string GetDisplayName(IEnumerable<object> members)
        {
            string fallback = resolver.Resolve(new AppNameInput()).Label;
            var labels = members.Select(window => GetName(window)?.Name.Label ?? fallback).Distinct(StringComparer.Ordinal).ToArray();
            return labels.Length == 1 ? labels[0] : fallback;
        }
        public ApplicationNameState GetName(object window) => window != null && entries.TryGetValue(window, out var entry) ? entry.State : null;
        public long GetOrdinal(object window) => window != null && entries.TryGetValue(window, out var entry) ? entry.Ordinal : 0;
        // Observable completion for deterministic owner/lifetime checks; no blocking UI wait.
        internal Task WhenIdle { get { lock (pending) return Task.WhenAll(pending.ToArray()); } }
        public void RefreshIdentities()
        {
            if (disposed) return;
            foreach (var entry in entries.Values)
                if (entry.Pending.IsCompleted) Refresh(entry, false);
        }
        private void CollectionChanged(object sender, NotifyCollectionChangedEventArgs args) => Reconcile();
        private void Reconcile()
        {
            if (disposed) return;
            var current = new HashSet<object>(windows.Cast<object>(), ReferenceEqualityComparer.Instance);
            foreach (var removed in entries.Keys.Where(key => !current.Contains(key)).ToArray()) Remove(removed);
            foreach (var window in current)
            {
                if (entries.ContainsKey(window)) continue;
                var state = new ApplicationNameState(resolver);
                var entry = new Entry(state, metadata?.CreateSession(state, handle(window), dispatcher, resolver), ++nextOrdinal);
                entries.Add(window, entry);
                state.PropertyChanged += NameChanged;
                if (window is INotifyPropertyChanged observable) observable.PropertyChanged += WindowChanged;
                Refresh(entry);
            }
            NameChanged(this, null);
        }
        private void WindowChanged(object sender, PropertyChangedEventArgs args)
        {
            // Title, activation, minimization, monitor, badges and overlay descriptions
            // do not identify an application and must never schedule metadata work.
            if (args.PropertyName is "AppUserModelID" or "WinFileName" or "IsUWP" or "ProcessId")
            {
                if (!entries.TryGetValue(sender, out var entry)) return;
                entry.State.Invalidate();
                Refresh(entry);
            }
        }
        private void Refresh(Entry entry, bool resetPlaceholder = true)
        {
            if (entry.Session == null) return;
            var culture = CultureInfo.CurrentUICulture;
            long request = Interlocked.Increment(ref entry.Request);
            var token = entry.Closed.Token;
            var task = Read();
            entry.Pending = task;
            lock (entry.Reads) entry.Reads.Add(task);
            lock (pending) pending.Add(task);
            _ = task.ContinueWith(done =>
            {
                _ = done.Exception;
                lock (pending) pending.Remove(done);
                lock (entry.Reads) entry.Reads.Remove(done);
            }, TaskScheduler.Default);
            async Task Read()
            {
                try
                {
                    await readers.WaitAsync(token);
                    try
                    {
                        Task read;
                        lock (entry)
                        {
                            if (token.IsCancellationRequested || request != entry.Request) return;
                            read = entry.Session.RefreshAsync(culture, resetPlaceholder);
                        }
                        await read;
                    }
                    finally { readers.Release(); }
                }
                catch (OperationCanceledException) { }
            }
        }
        private void NameChanged(object sender, PropertyChangedEventArgs args) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DisplayName)));
        private void Remove(object window)
        {
            var entry = entries[window];
            entries.Remove(window);
            if (window is INotifyPropertyChanged observable) observable.PropertyChanged -= WindowChanged;
            entry.State.PropertyChanged -= NameChanged;
            lock (entry)
            {
                entry.Closed.Cancel();
                entry.Session?.Dispose();
            }
            Task settled;
            lock (entry.Reads) settled = Task.WhenAll(entry.Reads.ToArray());
            _ = settled.ContinueWith(_ => entry.Closed.Dispose(), TaskScheduler.Default);
            entry.State.Invalidate();
        }
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            changes.CollectionChanged -= CollectionChanged;
            foreach (var window in entries.Keys.ToArray()) Remove(window);
            NameChanged(this, null);
            _ = WhenIdle.ContinueWith(_ => readers.Dispose(), TaskScheduler.Default);
        }
        private sealed class Entry
        {
            internal Entry(ApplicationNameState state, WindowLabelSession session, long ordinal) { State = state; Session = session; Ordinal = ordinal; }
            internal readonly ApplicationNameState State;
            internal readonly WindowLabelSession Session;
            internal readonly long Ordinal;
            internal Task Pending = Task.CompletedTask;
            internal readonly CancellationTokenSource Closed = new CancellationTokenSource();
            internal long Request;
            internal readonly HashSet<Task> Reads = new HashSet<Task>();
        }
    }
}
