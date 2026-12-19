using ManagedShell.Common.Helpers;
using ManagedShell.Interop;
using ManagedShell.WindowsTasks;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CairoDesktop.Taskbar.SupportingClasses;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;

namespace CairoDesktop.Taskbar
{
    /// <summary>
    /// Interaction logic for TaskThumbnail.xaml
    /// </summary>
    public partial class TaskThumbnail : UserControl
    {
        private ApplicationWindow _window;
        private bool _isLoaded;
        private IntPtr _taskbarHwnd;
        private long _actionGeneration;

        public static DependencyProperty ThumbWindowProperty = DependencyProperty.Register("ThumbWindow", typeof(TaskThumbWindow), typeof(TaskThumbnail), new PropertyMetadata(null, ThumbOwnerChanged));

        public TaskThumbWindow ThumbWindow
        {
            get { return (TaskThumbWindow)GetValue(ThumbWindowProperty); }
            set { SetValue(ThumbWindowProperty, value); }
        }

        public TaskThumbnail()
        {
            InitializeComponent();
            DataContextChanged += (_, _) => { ++_actionGeneration; _window = DataContext as ApplicationWindow; if (_isLoaded) SetupThumbnail(); };
            IsEnabledChanged += (_, _) => ++_actionGeneration;
        }
        private static void ThumbOwnerChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
        {
            if (sender is TaskThumbnail thumbnail)
            {
                ++thumbnail._actionGeneration;
                if (thumbnail.ThumbWindow != null) TaskNameBinding.SetOwner(thumbnail, TaskNameBinding.GetOwner(thumbnail.ThumbWindow));
                else thumbnail.ClearValue(TaskNameBinding.OwnerProperty);
            }
        }

        private void UserControl_Loaded(object sender, RoutedEventArgs e)
        {
            ++_actionGeneration;
            _window = DataContext as ApplicationWindow;
            if (_isLoaded || ThumbWindow == null || ThumbWindow.TaskButton == null || ThumbWindow.TaskButton.ParentTaskbar == null)
            {
                return;
            }

            _window = DataContext as ApplicationWindow;
            _taskbarHwnd = ThumbWindow.TaskButton.ParentTaskbar.Handle;

            SetupThumbnail();

            ThumbWindow.PropertyChanged += ThumbWindow_PropertyChanged;

            _isLoaded = true;
        }

        private void SetupThumbnail()
        {
            if (!ThumbWindow.ShowThumbnails)
            {
                DisableThumbnail();
            }
            else
            {
                EnableThumbnail();
            }
        }

        private void EnableThumbnail()
        {
            // show thumbnail placeholder
            dwmThumbnail.Visibility = Visibility.Visible;

            if (_window == null || ThumbWindow == null || ThumbWindow.TaskButton == null || ThumbWindow.TaskButton.ParentTaskbar == null)
            {
                return;
            }

            // set up thumbnail
            dwmThumbnail.DpiScale = ThumbWindow.TaskButton.ParentTaskbar.DpiScale;
            dwmThumbnail.SourceWindowHandle = _window.Handle;

            if (ThumbWindow.IsAnimating)
            {
                // set up animation
                dwmThumbnail.ThumbnailOpacity = 0;
                CompositionTarget.Rendering += CompositionTarget_Rendering;
            }
            else
            {
                dwmThumbnail.ThumbnailOpacity = 255;
            }
        }

        private void DisableThumbnail()
        {
            // hide the thumbnail placeholder if thumbnails are not being used
            dwmThumbnail.Visibility = Visibility.Collapsed;
        }

        private void CloseWindow()
        {
            bool closeThumbWindow = true;

            if (ThumbWindow?.TaskButton?.WindowGroup?.Count > 1)
            {
                closeThumbWindow = false;
            }

            _window?.Close();

            if (closeThumbWindow)
            {
                ThumbWindow?.Close();
            }
        }

        private void ThumbWindow_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            SetupThumbnail();
        }

        private void UserControl_Unloaded(object sender, RoutedEventArgs e)
        {
            ++_actionGeneration;
            _window = null;
            CompositionTarget.Rendering -= CompositionTarget_Rendering;
            if (!_isLoaded)
            {
                return;
            }

            if (ThumbWindow != null)
            {
                if (ThumbWindow.IsDwmEnabled)
                {
                    dwmThumbnail.SourceWindowHandle = IntPtr.Zero;
                }

                ThumbWindow.PropertyChanged -= ThumbWindow_PropertyChanged;
            }

            _isLoaded = false;
        }

        private void CompositionTarget_Rendering(object sender, EventArgs e)
        {
            // runs once per frame for the duration of the animation
            if (ThumbWindow.IsAnimating)
            {
                dwmThumbnail.ThumbnailOpacity = Convert.ToByte(ThumbWindow.bdrThumb.Opacity * 255);
                dwmThumbnail.Refresh();
            }
            else
            {
                // refresh one last time to get the final frame's updates
                dwmThumbnail.ThumbnailOpacity = 255;
                dwmThumbnail.Refresh();
                CompositionTarget.Rendering -= CompositionTarget_Rendering;
            }
        }

        private void bdrThumbInner_MouseUp(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left)
            {
                SelectWindow();
            }
            else if (e.ChangedButton == MouseButton.Middle)
            {
                CloseWindow();
            }
        }

        public void SelectWindow()
        {
                if (!IsLoaded || !IsEnabled || _window == null)
                {
                    return;
                }

                if (Keyboard.IsKeyDown(Key.LeftShift) ||
                    Keyboard.IsKeyDown(Key.RightShift))
                {
                    ShellHelper.StartProcess(_window.IsUWP ? "appx:" + _window.AppUserModelID : _window.WinFileName);
                    return;
                }

                if (_window.State == ApplicationWindow.WindowState.Active && _window.CanMinimize)
                {
                    _window.Minimize();
                }
                else
                {
                    _window.BringToFront();
                }

                ThumbWindow?.Close();
        }

        protected override AutomationPeer OnCreateAutomationPeer() => new ThumbnailPeer(this);
        private sealed class ThumbnailPeer : FrameworkElementAutomationPeer, IInvokeProvider
        {
            internal ThumbnailPeer(TaskThumbnail owner) : base(owner) { }
            protected override string GetNameCore() => TaskNameBinding.GetAccessibleName(Owner);
            public override object GetPattern(PatternInterface patternInterface) => patternInterface == PatternInterface.Invoke ? this : base.GetPattern(patternInterface);
            public void Invoke()
            {
                if (!Owner.IsEnabled) throw new ElementNotEnabledException();
                var thumbnail = (TaskThumbnail)Owner;
                if (!thumbnail.IsLoaded || thumbnail._window == null) throw new ElementNotAvailableException();
                long generation = thumbnail._actionGeneration;
                IntPtr handle = thumbnail._window.Handle;
                var weakOwner = new WeakReference<TaskThumbnail>(thumbnail);
                var weakWindow = new WeakReference<ApplicationWindow>(thumbnail._window);
                Owner.Dispatcher.BeginInvoke(() =>
                {
                    if (weakOwner.TryGetTarget(out var current) && weakWindow.TryGetTarget(out var window) &&
                        current.IsLoaded && current.IsEnabled && current._actionGeneration == generation &&
                        ReferenceEquals(current._window, window) && ReferenceEquals(current.DataContext, window) && window.Handle == handle)
                        current.SelectWindow();
                });
            }
        }

        #region Context menu
        private void UserControl_ContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            if (ThumbWindow != null) ThumbWindow.IsContextMenuOpen = true;

            if (_window == null)
            {
                return;
            }

            NativeMethods.WindowShowStyle wss = _window.ShowStyle;
            int ws = _window.WindowStyles;

            miMaximize.IsEnabled = wss != NativeMethods.WindowShowStyle.ShowMaximized && (ws & (int)NativeMethods.WindowStyles.WS_MAXIMIZEBOX) != 0;
            miMinimize.IsEnabled = wss != NativeMethods.WindowShowStyle.ShowMinimized && _window.CanMinimize;
            miRestore.IsEnabled = wss != NativeMethods.WindowShowStyle.ShowNormal;
            miMove.IsEnabled = wss == NativeMethods.WindowShowStyle.ShowNormal;
            miSize.IsEnabled = wss == NativeMethods.WindowShowStyle.ShowNormal && (ws & (int)NativeMethods.WindowStyles.WS_MAXIMIZEBOX) != 0;
        }

        private void ContextMenu_Closed(object sender, RoutedEventArgs e)
        {
            if (ThumbWindow != null) { ThumbWindow.IsContextMenuOpen = false; ThumbWindow.Close(); }
        }

        private void miRestore_Click(object sender, RoutedEventArgs e)
        {
            _window?.Restore();
        }

        private void miMove_Click(object sender, RoutedEventArgs e)
        {
            _window?.Move();
        }

        private void miSize_Click(object sender, RoutedEventArgs e)
        {
            _window?.Size();
        }

        private void miMinimize_Click(object sender, RoutedEventArgs e)
        {
            _window?.Minimize();
        }

        private void miMaximize_Click(object sender, RoutedEventArgs e)
        {
            _window?.Maximize();
        }

        private void miClose_Click(object sender, RoutedEventArgs e)
        {
            _window?.Close();
        }
        #endregion

        private void bdrThumbInner_OnMouseEnter(object sender, MouseEventArgs e)
        {
            if (closeButton.Visibility != Visibility.Visible)
            {
                closeButton.Visibility = Visibility.Visible;
            }

            if (ThumbWindow?.IsDwmEnabled == true && _window != null)
            {
                WindowHelper.PeekWindow(true, _window.Handle, _taskbarHwnd);
            }
        }

        private void bdrThumbInner_OnMouseLeave(object sender, MouseEventArgs e)
        {
            if (closeButton.Visibility == Visibility.Visible)
            {
                closeButton.Visibility = Visibility.Hidden;
            }

            if (ThumbWindow?.IsDwmEnabled == true && _window != null)
            {
                WindowHelper.PeekWindow(false, _window.Handle, _taskbarHwnd);
            }
        }

        private void Button_Click(object sender, RoutedEventArgs e)
        {
            CloseWindow();
        }
    }
}
