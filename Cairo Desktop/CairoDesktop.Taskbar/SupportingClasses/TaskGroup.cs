using CairoDesktop.Common;
using ManagedShell.Interop;
using ManagedShell.WindowsTasks;
using System;
using System.Collections.Specialized;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using ManagedShell.Common.Enums;
using ManagedShell.Common.Helpers;
using System.Threading;
using System.Threading.Tasks;

namespace CairoDesktop.Taskbar.SupportingClasses
{
    public class TaskGroup : INotifyPropertyChanged, IDisposable
    {
        private readonly TaskDisplayNames _names;
        private readonly HashSet<ApplicationWindow> _subscribed = new HashSet<ApplicationWindow>(ReferenceEqualityComparer.Instance);
        private bool _active;
        private readonly Settings _settings;
        private readonly SynchronizationContext _dispatcher;
        private readonly Func<ApplicationWindow, string> _imagePath;
        private readonly Func<string, IconSize, ImageSource> _loadIcon;
        private long _iconGeneration;
        internal Task IconWork { get; private set; } = Task.CompletedTask;

        public delegate void GetButtonRectEventHandler(ref NativeMethods.ShortRect rect);

        public event GetButtonRectEventHandler GetButtonRect;

        public string DisplayName => _names?.GetDisplayName(Windows) ?? new AppNameResolver().Resolve(new AppNameInput()).Label;
        // Compatibility for existing templates; no window title enters this value.
        public string Title => DisplayName;

        private ImageSource _icon;

        public ImageSource Icon
        {
            get
            {
                return _icon;
            }
            set
            {
                _icon = value;
                OnPropertyChanged();
            }
        }

        public ApplicationWindow.WindowState State
        {
            get
            {
                return getState();
            }
        }

        public ImageSource OverlayIcon
        {
            get
            {
                return getOverlayIcon();
            }
        }

        public string OverlayIconDescription
        {
            get
            {
                return getOverlayIconDescription();
            }
        }

        public NativeMethods.TBPFLAG ProgressState
        {
            get
            {
                return getProgressState();
            }
        }

        public int ProgressValue
        {
            get
            {
                return getProgressValue();
            }
        }

        public ReadOnlyObservableCollection<object> Windows { get; }

        public TaskGroup(ReadOnlyObservableCollection<object> windows) : this(windows, null) { }

        internal TaskGroup(ReadOnlyObservableCollection<object> windows, TaskDisplayNames names, bool activate = true,
            Settings settings = null, SynchronizationContext dispatcher = null,
            Func<ApplicationWindow, string> imagePath = null, Func<string, IconSize, ImageSource> loadIcon = null)
        {
            Windows = windows ?? new ReadOnlyObservableCollection<object>(new ObservableCollection<object>());
            _names = names;
            _settings = settings;
            _dispatcher = dispatcher ?? SynchronizationContext.Current;
            _imagePath = imagePath ?? (window => window.WinFileName);
            _loadIcon = loadIcon ?? ((path, size) => IconImageConverter.GetImageFromAssociatedIcon(path, size));
            if (activate) Activate();
        }
        public void Activate()
        {
            if (_active) return;
            _active = true;
            ((INotifyCollectionChanged)Windows).CollectionChanged += TaskGroup_CollectionChanged;
            if (_names != null) _names.PropertyChanged += NamesChanged;
            if (_settings != null) _settings.PropertyChanged += SettingsChanged;
            ReconcileWindows();
        }
        private void NamesChanged(object sender, PropertyChangedEventArgs args)
        {
            OnPropertyChanged(nameof(DisplayName));
            OnPropertyChanged(nameof(Title));
        }
        private void ReconcileWindows()
        {
            var current = new HashSet<ApplicationWindow>(Windows.OfType<ApplicationWindow>(), ReferenceEqualityComparer.Instance);
            foreach (var removed in _subscribed.Where(window => !current.Contains(window)).ToArray())
            {
                removed.GetButtonRect -= ApplicationWindow_GetButtonRect;
                removed.PropertyChanged -= ApplicationWindow_PropertyChanged;
                _subscribed.Remove(removed);
            }
            foreach (var window in current.Where(window => !_subscribed.Contains(window)))
            {
                window.GetButtonRect += ApplicationWindow_GetButtonRect;
                window.PropertyChanged += ApplicationWindow_PropertyChanged;
                _subscribed.Add(window);
            }
            RefreshIcon();
            NamesChanged(this, null);
        }
        private void SettingsChanged(object sender, PropertyChangedEventArgs args)
        { if (args.PropertyName == nameof(Settings.TaskbarIconSize)) RefreshIcon(); }
        private void RefreshIcon()
        {
            long generation = ++_iconGeneration;
            var window = Windows.FirstOrDefault() as ApplicationWindow;
            if (window == null) { Icon = null; return; }
            if (Windows.Count <= 1 || _settings == null || window.IsUWP) { Icon = window.Icon; return; }
            string path = _imagePath(window);
            var size = _settings.TaskbarIconSize == IconSize.Small ? IconSize.Small : IconSize.Large;
            var weak = new WeakReference<TaskGroup>(this);
            var dispatcher = _dispatcher;
            var load = _loadIcon;
            IconWork = Task.Factory.StartNew(() =>
            {
                ImageSource image;
                try { image = load(path, size); }
                catch (Exception) { return; } // Optional icon failure cannot publish metadata or exception text.
                try
                {
                    dispatcher?.Post(_ =>
                    {
                        if (weak.TryGetTarget(out var owner) && owner._active && owner._iconGeneration == generation)
                            owner.Icon = image;
                    }, null);
                }
                catch (Exception ex) when (ex is InvalidOperationException || ex is OperationCanceledException) { }
            }, CancellationToken.None, TaskCreationOptions.None, IconHelper.IconScheduler);
        }

        private ApplicationWindow.WindowState getState()
        {
            if (Windows.Any(win =>
            {
                if (win is ApplicationWindow window)
                {
                    return window.State == ApplicationWindow.WindowState.Flashing;
                }

                return false;
            }))
            {
                return ApplicationWindow.WindowState.Flashing;
            }

            if (Windows.Any(win =>
            {
                if (win is ApplicationWindow window)
                {
                    return window.State == ApplicationWindow.WindowState.Active;
                }

                return false;
            }))
            {
                return ApplicationWindow.WindowState.Active;
            }
            
            return ApplicationWindow.WindowState.Inactive;
        }

        private ImageSource getOverlayIcon()
        {
            return getOverlayIconWindow()?.OverlayIcon;
        }

        private string getOverlayIconDescription()
        {
            return getOverlayIconWindow()?.OverlayIconDescription;
        }

        private ApplicationWindow getOverlayIconWindow()
        {
            ApplicationWindow windowWithOverlay = (ApplicationWindow)Windows.FirstOrDefault(win =>
            {
                if (win is ApplicationWindow window)
                {
                    return window.OverlayIcon != null;
                }

                return false;
            });

            if (windowWithOverlay != null && windowWithOverlay.OverlayIcon != null)
            {
                return windowWithOverlay;
            }

            return null;
        }

        private NativeMethods.TBPFLAG getProgressState()
        {
            if (Windows.Any(win =>
            {
                if (win is ApplicationWindow window)
                {
                    return window.ProgressState == NativeMethods.TBPFLAG.TBPF_INDETERMINATE;
                }

                return false;
            }))
            {
                return NativeMethods.TBPFLAG.TBPF_INDETERMINATE;
            }

            if (Windows.Any(win =>
            {
                if (win is ApplicationWindow window)
                {
                    return window.ProgressState == NativeMethods.TBPFLAG.TBPF_NORMAL;
                }

                return false;
            }))
            {
                return NativeMethods.TBPFLAG.TBPF_NORMAL;
            }

            return NativeMethods.TBPFLAG.TBPF_NOPROGRESS;
        }

        private int getProgressValue()
        {
            int count = Windows.Count(win =>
            {
                if (win is ApplicationWindow window)
                {
                    return window.ProgressValue > 0;
                }

                return false;
            });

            if (count < 1)
            {
                return 0;
            }

            int total = Windows.Sum(win => {
                if (win is ApplicationWindow window)
                {
                    return window.ProgressValue > 0 ? window.ProgressValue : 0;
                }
                return 0;
            });

            if (total < 1)
            {
                return 0;
            }

            return total / count;
        }

        private void ApplicationWindow_GetButtonRect(ref NativeMethods.ShortRect rect)
        {
            GetButtonRect?.Invoke(ref rect);
        }

        private void ApplicationWindow_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case "State":
                    OnPropertyChanged("State");
                    break;
                case "OverlayIcon":
                    OnPropertyChanged("OverlayIcon");
                    break;
                case "OverlayIconDescription":
                    OnPropertyChanged("OverlayIconDescription");
                    break;
                case "ProgressState":
                    OnPropertyChanged("ProgressState");
                    break;
                case "ProgressValue":
                    OnPropertyChanged("ProgressValue");
                    break;
                case "Icon":
                    if (Windows.Count > 0 && Windows[0] is ApplicationWindow iconWindow && (Windows.Count <= 1 || _settings == null || iconWindow.IsUWP))
                    {
                        Icon = iconWindow.Icon;
                    }
                    break;
            }
        }

        private void TaskGroup_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            ReconcileWindows();
            OnPropertyChanged("ProgressState");
            OnPropertyChanged("ProgressValue");
            OnPropertyChanged("OverlayIcon");
            OnPropertyChanged("OverlayIconDescription");
            OnPropertyChanged("State");
        }

        public void Dispose()
        {
            if (!_active) return;
            _active = false;
            ++_iconGeneration;
            ((INotifyCollectionChanged)Windows).CollectionChanged -= TaskGroup_CollectionChanged;
            if (_names != null) _names.PropertyChanged -= NamesChanged;
            if (_settings != null) _settings.PropertyChanged -= SettingsChanged;
            foreach (var window in _subscribed)
            {
                window.GetButtonRect -= ApplicationWindow_GetButtonRect;
                window.PropertyChanged -= ApplicationWindow_PropertyChanged;
            }
            _subscribed.Clear();
        }

        #region INotifyPropertyChanged
        public event PropertyChangedEventHandler PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string propertyName = "")
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
        #endregion
    }
}
