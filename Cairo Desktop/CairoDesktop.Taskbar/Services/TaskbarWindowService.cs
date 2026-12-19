using CairoDesktop.AppGrabber;
using CairoDesktop.Application.Interfaces;
using CairoDesktop.Common;
using CairoDesktop.Infrastructure.ObjectModel;
using CairoDesktop.Infrastructure.Services;
using CairoDesktop.Taskbar.SupportingClasses;
using ManagedShell.AppBar;
using ManagedShell.WindowsTasks;
using System;
using System.Windows.Threading;

namespace CairoDesktop.Taskbar.Services
{
    public class TaskbarWindowService : AppBarWindowService
    {
        private readonly IAppGrabber _appGrabber;
        private readonly IDesktopManager _desktopManager;
        private readonly ICommandService _commandService;

        private bool tasksInitialized;
        private readonly WindowMetadataService _metadata;
        private TaskDisplayNames _names;
        private DispatcherTimer _identityTimer;

        public TaskbarWindowService(ICairoApplication cairoApplication,
            AppBarEventService appBarEventService,
            ShellManagerService shellManagerService,
            IWindowManager windowManager,
            IDesktopManager desktopManager, 
            IAppGrabber appGrabber,
            ICommandService commandService,
            Settings settings,
            WindowMetadataService metadata)
            : base(cairoApplication, appBarEventService, shellManagerService, windowManager, settings)
        {
            _appGrabber = appGrabber;
            _desktopManager = desktopManager;
            _commandService = commandService;
            _metadata = metadata;

            EnableMultiMon = _settings.EnableTaskbarMultiMon;
            EnableService = _settings.EnableTaskbar;

            _appBarEventService.AppBarEvent += AppBarEvent;

            if (EnableService)
            {
                initTasks();
                _shellManager.ExplorerHelper.HideExplorerTaskbar = true;
            }
        }

        protected override void HandleSettingChange(string setting)
        {
            switch (setting)
            {
                case nameof(Settings.EnableTaskbar):
                    if (_settings.EnableTaskbar)
                    {
                        initTasks();
                    }
                    else
                    {
                        StopNames();
                    }
                    _shellManager.ExplorerHelper.HideExplorerTaskbar = _settings.EnableTaskbar;

                    HandleEnableServiceChanged(_settings.EnableTaskbar);
                    break;
                case nameof(Settings.EnableTaskbarMultiMon):
                    HandleEnableMultiMonChanged(_settings.EnableTaskbarMultiMon);
                    break;
                case nameof(Settings.TaskbarGroupingStyle):
                    _shellManager.Tasks.SetTaskCategoryProvider(getTaskCategoryProvider());
                    break;
            }
        }

        private void AppBarEvent(object sender, AppBarEventArgs e)
        {
            if (EnableService && BarPlacement.TaskbarAutoHides(_settings.TaskbarMode))
            {
                if (sender is Taskbar)
                {
                    return;
                }

                if (sender is CairoAppBarWindow otherBar)
                {
                    var taskbar = (Taskbar)_windowManager.GetScreenWindow(Windows, otherBar.Screen);

                    if (taskbar == null)
                    {
                        return;
                    }

                    if (taskbar.AppBarEdge != otherBar.AppBarEdge)
                    {
                        return;
                    }

                    if (e.Reason == AppBarEventReason.MouseEnter)
                    {
                        taskbar.DisableAutoHide = true;
                    }
                    else if (e.Reason == AppBarEventReason.MouseLeave)
                    {
                        taskbar.DisableAutoHide = false;
                    }
                }
            }
        }

        protected override void OpenWindow(AppBarScreen screen)
        {
            Taskbar newTaskbar = new Taskbar(_cairoApplication, _shellManager, _windowManager, _desktopManager, _appGrabber, _commandService, _settings, screen, _settings.TaskbarEdge, _settings.TaskbarMode, _names);
            Windows.Add(newTaskbar);
            newTaskbar.Show();
        }

        public override void Dispose()
        {
            StopNames();
            base.Dispose();

            _appBarEventService.AppBarEvent -= AppBarEvent;

            if (EnableService)
            {
                _shellManager.ExplorerHelper.HideExplorerTaskbar = false;
            }
        }

        private void StopNames()
        {
            if (_identityTimer != null)
            {
                _identityTimer.Stop();
                _identityTimer.Tick -= RefreshNames;
                _identityTimer = null;
            }
            _names?.Dispose();
            _names = null;
        }

        private void initTasks()
        {
            if (!tasksInitialized)
            {
                _shellManager.Tasks.Initialize(getTaskCategoryProvider(), true);
                tasksInitialized = true;
            }
            if (_names != null) return;
            _names = new TaskDisplayNames(_shellManager.Tasks.GroupedWindows, _metadata,
                window => ((ApplicationWindow)window).Handle,
                new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher),
                new AppNameResolver(genericLabel: Common.Localization.DisplayString.sSettings_Taskbar_GroupByApplication));
            // ManagedShell caches identity properties and does not notify changes.
            // One owner for every monitor and popup, independent of title redraws.
            _identityTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _identityTimer.Tick += RefreshNames;
            _identityTimer.Start();
        }

        private void RefreshNames(object sender, EventArgs args) => _names?.RefreshIdentities();

        private ITaskCategoryProvider getTaskCategoryProvider()
        {
            if (TaskbarLayout.UsesProgramCategories(_settings.TaskbarGroupingStyle))
            {
                return new AppGrabberTaskCategoryProvider(_appGrabber, _shellManager);
            }
            else
            {
                return new ApplicationTaskCategoryProvider();
            }
        }
    }
}
