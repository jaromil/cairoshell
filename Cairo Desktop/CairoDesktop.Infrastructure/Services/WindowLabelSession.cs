// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.ComponentModel;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using CairoDesktop.Common;

namespace CairoDesktop.Infrastructure.Services
{
    /// <summary>Presentation state owned by one window lifetime. L3 owners invalidate
    /// it before replacing a window or identity. Publication is atomic with this token.</summary>
    public sealed class ApplicationNameState : INotifyPropertyChanged
    {
        private readonly object gate = new object();
        private long generation, publication;
        private AppNameResult name;
        private AppNameResult placeholder;
        public ApplicationNameState(AppNameResolver resolver = null) => name = placeholder = (resolver ?? new AppNameResolver()).Resolve(new AppNameInput());
        public event PropertyChangedEventHandler PropertyChanged;
        public AppNameResult Name { get { lock (gate) return name; } }
        internal long Generation { get { lock (gate) return generation; } }
        public void Invalidate()
        {
            PropertyChangedEventHandler handler;
            lock (gate)
            {
                generation++; publication++; handler = name == placeholder ? null : PropertyChanged; name = placeholder;
            }
            handler?.Invoke(this, new PropertyChangedEventArgs(nameof(Name)));
        }
        internal void SetPlaceholder(long expected, AppNameResult value) { lock (gate) if (generation == expected) placeholder = value; }
        internal long Reserve(long expected) { lock (gate) return generation == expected ? ++publication : -1; }
        internal void Cancel(long ticket) { lock (gate) if (publication == ticket) publication++; }
        internal Action Commit(long expected, long ticket, AppNameResult result)
        {
            lock (gate)
            {
                if (generation != expected || publication != ticket) return null;
                if (name == result) return null;
                name = result;
                var handler = PropertyChanged;
                return handler == null ? null : () => handler(this, new PropertyChangedEventArgs(nameof(Name)));
            }
        }
    }

    /// <summary>No native work or blocking wait occurs in a UI callback. Pending work
    /// and queued UI posts hold only a weak reference to the presentation target.</summary>
    public sealed class WindowLabelSession : IDisposable
    {
        private readonly object gate = new object();
        private readonly WindowMetadataService service;
        private readonly WeakReference<ApplicationNameState> target;
        private readonly IntPtr window;
        private readonly SynchronizationContext dispatcher;
        private AppNameResolver resolver;
        private AppNameInput metadata;
        private CancellationTokenSource pending;
        private long epoch, view, aliasRevision, ownerGeneration, ticket;
        private bool disposed;

        internal WindowLabelSession(WindowMetadataService service, ApplicationNameState target, IntPtr window,
            SynchronizationContext dispatcher, AppNameResolver resolver)
        {
            this.service = service ?? throw new ArgumentNullException(nameof(service));
            ArgumentNullException.ThrowIfNull(target);
            this.target = new WeakReference<ApplicationNameState>(target); this.window = window;
            ownerGeneration = target.Generation;
            this.dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher)); this.resolver = resolver;
        }
        public Task RefreshAsync(CultureInfo culture, bool resetPlaceholder = true)
        {
            SendOrPostCallback post;
            long request, generation;
            CancellationToken token;
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                if (!target.TryGetTarget(out var state)) return Task.CompletedTask;
                pending?.Cancel(); pending?.Dispose(); pending = new CancellationTokenSource();
                request = ++epoch; generation = state.Generation;
                ownerGeneration = generation;
                metadata = null; ++view;
                post = resetPlaceholder ? Prepare(request, view, generation, resolver.Resolve(new AppNameInput())) : null;
                token = pending.Token;
            }
            Dispatch(post);
            return Read(request, generation, culture, token);
        }
        public void UpdateAliases(AppNameResolver aliases, long revision)
        {
            ArgumentNullException.ThrowIfNull(aliases);
            SendOrPostCallback post;
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                if (revision <= aliasRevision) return;
                resolver = aliases; aliasRevision = revision; ++view;
                if (target.TryGetTarget(out var state)) state.SetPlaceholder(ownerGeneration, resolver.Resolve(new AppNameInput()));
                post = Prepare(epoch, view, ownerGeneration, resolver.Resolve(metadata ?? new AppNameInput()));
            }
            Dispatch(post);
        }
        private async Task Read(long request, long generation, CultureInfo culture, CancellationToken token)
        {
            AppNameInput result;
            try { result = await service.ReadAsync(window, culture, token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            catch (Exception) { result = null; } // optional metadata failure, never an exception message label
            SendOrPostCallback post;
            lock (gate)
            {
                if (disposed || request != epoch || token.IsCancellationRequested || service.IsStopping) return;
                metadata = result;
                post = Prepare(request, ++view, generation, resolver.Resolve(result ?? new AppNameInput()));
            }
            Dispatch(post);
        }
        private SendOrPostCallback Prepare(long request, long version, long generation, AppNameResult name)
        {
            if (!target.TryGetTarget(out var state)) return null;
            long reserved = ticket = state.Reserve(generation);
            if (reserved < 0) return null;
            var weak = new WeakReference<WindowLabelSession>(this);
            return _ =>
            {
                if (!weak.TryGetTarget(out var session)) return;
                ApplicationNameState current;
                lock (session.gate)
                {
                    if (session.disposed || session.epoch != request || session.view != version || session.service.IsStopping) return;
                    if (!session.target.TryGetTarget(out current)) return;
                }
                session.service.Publish(current, generation, reserved, name);
            };
        }
        private void Dispatch(SendOrPostCallback post)
        {
            if (post == null) return;
            try { dispatcher.Post(post, null); }
            catch (Exception ex) when (ex is InvalidOperationException || ex is OperationCanceledException)
            { /* a dispatcher already shutting down cannot receive another label */ }
        }
        public void Dispose()
        {
            lock (gate)
            {
                if (disposed) return; disposed = true; ++epoch; ++view;
                pending?.Cancel(); pending?.Dispose(); pending = null; metadata = null; resolver = null;
                if (target.TryGetTarget(out var state)) state.Cancel(ticket);
            }
        }
    }
}
