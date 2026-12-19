using CairoDesktop.Common;
using ManagedShell.Interop;
using CairoDesktop.Taskbar.SupportingClasses;
using System;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using CairoDesktop.AppGrabber;
using CairoDesktop.Application.Interfaces;
using CairoDesktop.Infrastructure.ObjectModel;
using ManagedShell;
using ManagedShell.AppBar;
using ManagedShell.Common.Helpers;
using ManagedShell.WindowsTasks;

namespace CairoDesktop.Taskbar
{
    /// <summary>
    /// Interaction logic for Taskbar.xaml
    /// </summary>
    public partial class Taskbar : CairoAppBarWindow
    {
        #region Properties
        // Item sources
        internal readonly IAppGrabber _appGrabber;
        private readonly ShellManager _shellManager;
        internal readonly ICommandService _commandService;
        private readonly Settings _settings;
        internal Settings TaskbarSettings => _settings;
        internal TaskDisplayNames TaskNames { get; }
        private ICollectionView _taskbarItems;

        // display properties
        private int baseButtonWidth;
        private bool isCondensed;

        private bool useFullWidthAppearance => _settings.FullWidthTaskBar || isCondensed;

        public static DependencyProperty ButtonWidthProperty = DependencyProperty.Register("ButtonWidth", typeof(double), typeof(Taskbar), new PropertyMetadata(new double()));
        public double ButtonWidth
        {
            get { return (double)GetValue(ButtonWidthProperty); }
            set { SetValue(ButtonWidthProperty, value); }
        }

        private readonly IDesktopManager _desktopManager;

        private bool _disableAutoHide;
        public bool DisableAutoHide
        {
            get { return _disableAutoHide; }
            set
            {
                _disableAutoHide = value;
                OnPropertyChanged("AllowAutoHide");
            }
        }

        private bool _isPopupOpen;
        public bool IsPopupOpen
        {
            get { return _isPopupOpen; }
            set
            {
                _isPopupOpen = value;
                OnPropertyChanged("AllowAutoHide");
            }
        }
        #endregion

        public Taskbar(ICairoApplication cairoApplication, 
            ShellManager shellManager, 
            IWindowManager windowManager, 
            IDesktopManager desktopManager,
            IAppGrabber appGrabber,
            ICommandService commandService,
            Settings settings,
            AppBarScreen screen,
            AppBarEdge edge,
            int modeSetting,
            TaskDisplayNames names = null,
            TaskCategoryNames categories = null)
            : base(cairoApplication, shellManager, windowManager, screen, edge, modeSetting, 0)
        {
            object taskBarWindowAllowsTransparencyResource = TryFindResource("TaskBarWindowAllowsTransparency");
            if (taskBarWindowAllowsTransparencyResource is bool resourceValue)
                AllowsTransparency = resourceValue;

            InitializeComponent();
            TaskNames = names;
            TasksList.Names = TasksList2.Names = names;
            TasksList.Settings = TasksList2.Settings = settings;
            TasksList.Categories = TasksList2.Categories = categories;
            _appGrabber = appGrabber;
            _desktopManager = desktopManager;
            _shellManager = shellManager;
            _commandService = commandService;
            _settings = settings;

            AutoHideShowDelayMs = _settings.AutoHideShowDelayMs;
            if (!Screen.Primary && !_settings.EnableMenuBarMultiMon)
            {
                ProcessScreenChanges = true;
            }
            else
            {
                ProcessScreenChanges = false;
            }

            setupTaskbar();
            setDesiredHeight();
        }

        #region Startup and shutdown
        private void setupTaskbar()
        {
            // setup app bar settings
            AutoHideElement = bdrMain;

            // setup taskbar item source

            _taskbarItems = _shellManager.Tasks.CreateGroupedWindowsCollection();
            _taskbarItems.Filter = Tasks_Filter;

            TasksList.ItemsSource = _taskbarItems;
            TasksList2.ItemsSource = _shellManager.Tasks.GroupedWindows;
            if (_taskbarItems != null) _taskbarItems.CollectionChanged += GroupedWindows_Changed;

            // setup data contexts
            bdrMain.DataContext = _settings;
            quickLaunchList.ItemsSource = _appGrabber.QuickLaunch;

            setTaskbarDesktopOverlayButton();

            // register for settings changes
            _settings.PropertyChanged += Settings_PropertyChanged;

            // register for screen changes so that we can re-filter tasks if necessary
            _windowManager.ScreensChanged += WindowManager_ScreensChanged;
        }

        private bool Tasks_Filter(object obj)
        {
            if (obj is not ApplicationWindow window) return true;
            if (!window.ShowInTaskbar) return false;

            // Reading HMonitor may call Windows. Skip it for mirrored taskbars.
            if (TaskbarFilter.ShowsAll(_settings.EnableTaskbarMultiMon, _settings.TaskbarMultiMonMode, Screen.Primary))
                return true;

            IntPtr monitor = window.HMonitor;
            return TaskbarFilter.MatchesScreen(Screen.Primary, monitor == Screen.HMonitor,
                !Screen.Primary || IsValidHMonitor(monitor));
        }

        private void setupTaskbarAppearance()
        {
            double screenWidth = Screen.Bounds.Width / DpiScale;
            Left = Screen.Bounds.Left / DpiScale;
            bdrTaskbar.MaxWidth = screenWidth;
            Width = screenWidth;
            AppBarEdge = _settings.TaskbarEdge;

            // set taskbar edge based on preference
            if (_settings.TaskbarEdge == AppBarEdge.Top)
            {
                TasksList.Margin = new Thickness(0);
            }
            else
            {
                TasksList.Margin = new Thickness(-3, -1, 0, 0);
            }

            // show task view on windows >= 10, adjust margin if not shown
            if (EnvironmentHelper.IsWindows10OrBetter && !EnvironmentHelper.IsAppRunningAsShell)
                bdrTaskView.Visibility = Visibility.Visible;
            else
                TasksList2.Margin = new Thickness(0, -3, 0, -3);

            setTaskbarSize();
            setTaskbarWidthMode();
        }

        private void setTaskbarDesktopOverlayButton()
        {
            if (_desktopManager.IsEnabled)
            {
                btnDesktopOverlay.Visibility = Visibility.Visible;
                btnDesktopOverlay.DataContext = _desktopManager;
                bdrBackground.DataContext = _desktopManager;
                bdrTaskbar.Padding = new Thickness(0);
            }
            else
            {
                btnDesktopOverlay.Visibility = Visibility.Collapsed;
                btnDesktopOverlay.DataContext = null;
                bdrBackground.DataContext = null;
                bdrTaskbar.Padding = new Thickness(5, 0, 0, 0);
            }
        }

        private void setDesiredHeight()
        {
            DesiredHeight = _settings.TaskbarButtonHeight + TaskbarLayout.IconPadding(_settings.TaskbarIconSize);
        }

        private void setTaskbarSize()
        {
            baseButtonWidth = (_settings.ShowTaskbarLabels ? _settings.TaskbarButtonWidth : _settings.TaskbarButtonHeight) + TaskbarLayout.IconPadding(_settings.TaskbarIconSize);
            setDesiredHeight();
            UpdatePosition();
        }

        private void setTaskbarWidthMode()
        {
            bool full = useFullWidthAppearance;
            bdrTaskbar.Width = full ? ActualWidth : double.NaN;
            string prefix = TaskbarLayout.StylePrefix(_settings.TaskbarEdge == AppBarEdge.Top, full);
            bdrTaskbar.Style = FindResource(prefix + "BorderStyle") as Style;
            btnDesktopOverlay.Style = FindResource(prefix + "ButtonDesktopOverlay") as Style;
            btnTaskList.Style = FindResource(prefix + "ButtonList") as Style;

            setTaskbarBlur();
        }

        private void SetDesktopPosition()
        {
            // if we are showing but not reserving space, tell the desktop to adjust here
            // since we aren't changing the work area, it doesn't do this on its own
            if (AppBarMode != AppBarMode.Normal && Screen.Primary)
                _desktopManager.ResetPosition(false);
        }

        private bool IsValidHMonitor(IntPtr hMonitor)
        {
            foreach (var screen in _windowManager.ScreenState)
            {
                if (screen.HMonitor == hMonitor)
                {
                    return true;
                }
            }

            return false;
        }

        protected override bool ShouldAllowAutoHide()
        {
            return !DisableAutoHide && !IsPopupOpen && base.ShouldAllowAutoHide();
        }

        protected override void CustomClosing()
        {
            if (_windowManager?.IsSettingDisplays == true || AllowClose)
            {
                _taskbarItems.Filter = null;
                _taskbarItems.CollectionChanged -= GroupedWindows_Changed;
                _windowManager.ScreensChanged -= WindowManager_ScreensChanged;
                _settings.PropertyChanged -= Settings_PropertyChanged;
            }
        }

        protected override void OnSourceInitialized(object sender, EventArgs e)
        {
            base.OnSourceInitialized(sender, e);

            setupTaskbarAppearance();

            setTaskButtonSize();

            SetDesktopPosition();
        }

        private void TaskbarWindow_Loaded(object sender, RoutedEventArgs e)
        {
            //Set the window style to noactivate.
            NativeMethods.SetWindowLong(Handle, NativeMethods.WindowLongFlags.GWL_EXSTYLE,
                NativeMethods.GetWindowLong(Handle, NativeMethods.WindowLongFlags.GWL_EXSTYLE) | (int)NativeMethods.ExtendedWindowStyles.WS_EX_NOACTIVATE);
        }

        private void Settings_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e == null || string.IsNullOrWhiteSpace(e.PropertyName))
                return;

            switch (e.PropertyName)
            {
                case nameof(Settings.ShowTaskbarLabels):
                case nameof(Settings.TaskbarIconSize):
                    PeekDuringAutoHide();
                    setTaskbarSize();
                    if (EnvironmentHelper.IsAppRunningAsShell) _appBarManager.SetWorkArea(Screen);
                    break;
                case nameof(Settings.TaskbarMode):
                    AppBarMode = SettingToAppBarMode(_settings.TaskbarMode);
                    SetDesktopPosition();
                    setTaskbarBlur();
                    break;
                case nameof(Settings.MenuBarEdge):
                case nameof(Settings.TaskbarEdge):
                    if (e.PropertyName == nameof(Settings.MenuBarEdge) && ShouldReorderTaskbar(menuEdgeChanged: true))
                    {
                        ReorderTaskbar();
                        break;
                    }
                    PeekDuringAutoHide();
                    setupTaskbarAppearance();
                    SetDesktopPosition();
                    if (EnvironmentHelper.IsAppRunningAsShell) _appBarManager.SetWorkArea(Screen);
                    break;
                case nameof(Settings.FullWidthTaskBar):
                    PeekDuringAutoHide();
                    setTaskbarWidthMode();
                    break;
                case nameof(Settings.EnableDesktop):
                    setTaskbarDesktopOverlayButton();
                    break;
                case nameof(Settings.EnableMenuBarAutoHide):
                case nameof(Settings.EnableMenuBarMultiMon):
                    if (ShouldReorderTaskbar(menuEdgeChanged: false)) ReorderTaskbar();
                    break;
                case nameof(Settings.EnableMenuBarBlur):
                    setTaskbarBlur();
                    break;
                case nameof(Settings.TaskbarGroupingStyle):
                    setTaskButtonSize();
                    break;
                case nameof(Settings.EnableTaskbarMultiMon):
                case nameof(Settings.TaskbarMultiMonMode):
                    _taskbarItems?.Refresh();
                    break;
                case nameof(Settings.AutoHideShowDelayMs):
                    AutoHideShowDelayMs = _settings.AutoHideShowDelayMs;
                    break;
                case nameof(Settings.Theme):
                    PeekDuringAutoHide();
                    break;
            }
        }

        private void WindowManager_ScreensChanged(object sender, WindowManagerEventArgs e)
        {
            if (!e.DisplaysChanged || !TaskbarFilter.TracksDisplays(_settings.EnableTaskbarMultiMon, _settings.TaskbarMultiMonMode)) return;
            // Re-filter taskbar items to pick up cases where a task's screen no longer exists
            _taskbarItems?.Refresh();
        }
        #endregion

        #region Position and appearance
        private void setTaskbarBlur()
        {
            SetBlur(_settings.EnableMenuBarBlur && useFullWidthAppearance);
        }

        private bool ShouldReorderTaskbar(bool menuEdgeChanged) =>
            BarPlacement.ShouldReorderTaskbar(EnvironmentHelper.IsAppRunningAsShell, AppBarMode,
                menuEdgeChanged, AppBarEdge == _settings.MenuBarEdge);

        private void ReorderTaskbar()
        {
            AppBarMode = AppBarMode.None;
            AppBarMode = AppBarMode.Normal;
        }

        private void setTaskButtonSize()
        {
            if (TasksList.Items.Groups == null) return;

            var layout = TaskbarLayout.FitButtons(ActualWidth, quickLaunchList.ActualWidth,
                btnDesktopOverlay.ActualWidth, btnTaskList.ActualWidth, TasksList.Items.Groups.Count,
                TasksList.Items.Count, _settings.TaskbarGroupingStyle, baseButtonWidth);
            ButtonWidth = layout.Width;
            if (isCondensed == layout.Condensed) return;
            isCondensed = layout.Condensed;
            setTaskbarWidthMode();
        }

        public override bool UpdatePosition()
        {
            var changed = base.UpdatePosition();

            // set these since available space may have changed
            setTaskButtonSize();
            setTaskbarWidthMode();

            // set maxwidth always
            bdrTaskbar.MaxWidth = ActualWidth;

            return changed;
        }

        private void takeFocus()
        {
            // because we are setting WS_EX_NOACTIVATE, popups won't go away when clicked outside, since they are not losing focus (they never got it). calling this fixes that.
            NativeMethods.SetForegroundWindow(Handle);
        }

        private void CairoTaskbarTaskList_Closed(object sender, EventArgs e)
        {
            IsPopupOpen = false;
        }

        private void quickLaunchList_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            // If quick launch size changes, it could change our width such that we should resize buttons
            setTaskButtonSize();
        }

        private void SetTaskListOffset()
        {
            if (ShellHelper.GetMenuDropAlignment() == 1)
            {
                CairoTaskbarTaskList.HorizontalOffset = 26;
            }
            else
            {
                CairoTaskbarTaskList.HorizontalOffset = -426;
            }

            if (_settings.TaskbarEdge == AppBarEdge.Top)
                bdrTaskListPopup.Margin = new Thickness(5, Top + Height - 1, 5, 11);
            else
                bdrTaskListPopup.Margin = new Thickness(5, 0, 5, (Screen.Bounds.Bottom / DpiScale) - Top - 1);
        }
        #endregion

        #region Window procedure
        protected override IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == (int)NativeMethods.WM.MOUSEACTIVATE)
            {
                handled = true;
                return new IntPtr(NativeMethods.MA_NOACTIVATE);
            }

            return base.WndProc(hwnd, msg, wParam, lParam, ref handled);
        }
        #endregion

        #region Data
        private void GroupedWindows_Changed(object sender, NotifyCollectionChangedEventArgs e)
        {
            setTaskButtonSize();
        }
        #endregion

        #region Button clicks
        private void TaskView_Click(object sender, RoutedEventArgs e)
        {
            _commandService.InvokeCommand("TaskView");
        }

        private void btnDesktopOverlay_Click(object sender, RoutedEventArgs e)
        {
            _commandService.InvokeCommand("ToggleDesktopOverlay");
        }

        private void btnTaskList_Click(object sender, RoutedEventArgs e)
        {
            SetTaskListOffset();
            takeFocus();

            IsPopupOpen = true;
        }

        private void TaskButton_MouseRightButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            takeFocus();
        }
        #endregion

        #region Quick Launch
        private void quickLaunchList_Drop(object sender, DragEventArgs e)
        {
            string[] fileNames = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (fileNames != null)
            {
                _appGrabber.AddByPath(fileNames, AppCategoryType.QuickLaunch);
            }

            e.Handled = true;
        }

        private void quickLaunchList_DragEnter(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Copy;
            }

            e.Handled = true;
        }
        #endregion

        #region Taskbar context menu items
        private void grdTaskbar_ContextMenuOpening(object sender, System.Windows.Controls.ContextMenuEventArgs e)
        {
            takeFocus();
        }

        private void OpenRunWindow(object sender, RoutedEventArgs e)
        {
            ShellHelper.ShowRunDialog(Common.Localization.DisplayString.sRun_Title, Common.Localization.DisplayString.sRun_Info);
        }

        private void OpenTaskManager(object sender, RoutedEventArgs e)
        {
            ShellHelper.StartTaskManager();
        }
        #endregion
    }
}
