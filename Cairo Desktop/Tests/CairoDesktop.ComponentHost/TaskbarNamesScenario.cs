// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CairoDesktop.Common;
using CairoDesktop.Infrastructure.Services;
using CairoDesktop.Taskbar;
using CairoDesktop.Taskbar.SupportingClasses;
using CairoDesktop.Tests.Fixtures;
using ManagedShell.WindowsTasks;

namespace CairoDesktop.Testing
{
    // Program.Guard precedes construction. This host never creates an appbar,
    // ShellManager or TasksService, and never enumerates other applications.
    internal static class TaskbarNamesScenario
    {
        private static string stage = "setup";
        private static readonly List<object> observations = new List<object>();
        private static readonly Dictionary<string, object> report = new Dictionary<string, object>();
        private static int assertions;
        private sealed class SurfaceCheckFailure : Exception
        { internal string CheckId { get; } internal SurfaceCheckFailure(string check) => CheckId = check; }
        private static void Require(bool value, string check)
        { assertions++; if (!value) throw new SurfaceCheckFailure(check); }

        internal static int Run(Dictionary<string, string> options)
        {
            string output = options["output-directory"];
            Directory.CreateDirectory(output);
            var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Window host = null;
            TaskDisplayNames names = null;
            WindowMetadataService metadata = null;
            HoldingContext publications = null;
            var fixtures = new List<Fixture>();
            var cleared = new HashSet<IntPtr>();
            var errors = new ConcurrentQueue<string>();
            app.DispatcherUnhandledException += (_, args) => { errors.Enqueue(args.Exception.GetType().FullName); args.Handled = true; };
            bool success = false;
            try
            {
                typeof(Settings).GetField("_isInitializing", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, true);
                var settings = new Settings();
                typeof(Settings).GetField("instance", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, settings);
                settings.Language = "en_US"; settings.EnableTaskbarThumbnails = false; settings.ShowTaskbarLabels = true; settings.TaskbarGroupingStyle = 1;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/CairoDesktop;component/Themes/Cairo.xaml") });
                var area = SystemParameters.WorkArea;
                host = new Window { Title = "Task application names", ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize,
                    Left = area.Left + 24, Top = area.Top + 24, Width = Math.Min(1120, area.Width - 48), Height = Math.Min(650, area.Height - 48),
                    WindowStartupLocation = WindowStartupLocation.Manual, Background = (Brush)app.Resources["MenuBackgroundGradient"] };
                var root = new StackPanel { Margin = new Thickness(12) };
                host.Content = root;
                var members = new ObservableCollection<object>();
                var definitions = new[] { ("Firefox", "PlanB.Fixture.Firefox"), ("Firefox", "PlanB.Fixture.Firefox"),
                    ("Word", "PlanB.Fixture.Word"), ("Word", "PlanB.Fixture.Word"), ("Terminal", "PlanB.Fixture.Terminal"),
                    ("Terminal", "PlanB.Fixture.Terminal"), ("制作", "PlanB.Fixture.Localized"), ("", "PlanB.Fixture.Missing") };
                for (int i = 0; i < definitions.Length; i++)
                {
                    var target = new Window { Title = AppNamePrivacyFixtures.Canaries[i % 5].UnsafeProjection,
                        WindowStyle = WindowStyle.None, ShowInTaskbar = false, Width = 96, Height = 64,
                        Left = area.Right - 120, Top = area.Bottom - 90, Content = new TextBlock { Text = "Synthetic window", Background = Brushes.White } };
                    new WindowInteropHelper(target).EnsureHandle();
                    var handle = new WindowInteropHelper(target).Handle;
                    var window = ManagedWindow(handle, target.Title, definitions[i].Item2);
                    fixtures.Add(new Fixture(window, target, definitions[i].Item1));
                    SetId(handle, definitions[i].Item2); members.Add(window);
                }
                var missing = ManagedWindow(IntPtr.Zero, "Budget-private-2026.xlsx", "Missing-process");
                fixtures.Add(new Fixture(missing, null, "Application")); members.Add(missing);
                var aliases = definitions.Where(x => x.Item1.Length > 0).Distinct().Select(x => new KeyValuePair<string, string>(x.Item2, x.Item1));
                metadata = new WindowMetadataService(new WindowIdentityLookup(), null);
                publications = new HoldingContext(app.Dispatcher);
                names = new TaskDisplayNames(members, metadata, value => ((ApplicationWindow)value).Handle, publications,
                    new AppNameResolver(new AppNameAliases(aumids: aliases)));
                var categories = new TaskCategoryNames(new[] { "Editors", "Documents", "制作" });
                var source = new ListCollectionView(members);
                source.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ApplicationWindow.Category)));
                var popupSource = new ListCollectionView(members);
                popupSource.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ApplicationWindow.Category)));
                var bar = new TaskWindowList { Settings = settings, Names = names, Categories = categories, ItemsSource = source, ButtonWidth = 105, Height = 55 };
                AutomationProperties.SetAutomationId(bar, "taskbar-names-bar");
                var menu = new TaskWindowList { Settings = settings, Names = names, Categories = categories, ItemsSource = popupSource, PopupMode = true, Width = 460 };
                var popup = new Popup { PlacementTarget = root, Placement = PlacementMode.Relative, HorizontalOffset = 10, VerticalOffset = 80,
                    AllowsTransparency = true, StaysOpen = true, Child = new Border { Background = (Brush)app.Resources["MenuBackgroundGradient"], Child = menu, Padding = new Thickness(4) } };
                root.Children.Add(new TextBlock { Text = "Running applications", Foreground = Brushes.White, Margin = new Thickness(3) });
                root.Children.Add(bar);
                var thumbnails = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 360, 0, 0) };
                foreach (var fixture in new[] { fixtures[0], fixtures[2], fixtures[4] })
                {
                    var thumbnail = new TaskThumbnail { DataContext = fixture.Window, Margin = new Thickness(8) };
                    ((FrameworkElement)thumbnail.FindName("dwmThumbnail")).Height = 48; // Compact fixture surface; this scenario measures captions, not live imagery.
                    TaskNameBinding.SetOwner(thumbnail, names); thumbnails.Children.Add(thumbnail);
                }
                root.Children.Add(thumbnails);
                host.Loaded += async (_, _) =>
                {
                    try
                    {
                        stage = "initial-paint";
                        popup.IsOpen = true;
                        await ComponentScenario.Present(host);
                        Require(bar.IsLoaded && Descendants<TaskButton>(bar).Any(), "Real loaded task buttons");
                        await Check(host, root, popup, "initial", output);
                        Require(Descendants<TaskButton>(bar).All(button => TaskNameBinding.GetDisplayName(button) == "Application"), "No provisional names");
                        stage = "negative-control";
                        await NegativeControl(host, root, popup, Descendants<TaskButton>(bar).First(), output);
                        stage = "async-publication";
                        await Wait(() => publications.Count >= members.Count * 2, 20);
                        publications.Release();
                        await Wait(() => fixtures.Where(f => f.Expected.Length > 0).All(f => names.GetName(f.Window).Name.Label == f.Expected), 20);
                        await ComponentScenario.Present(host);
                        popup.IsOpen = true; await ComponentScenario.Present(host);
                        await Check(host, root, popup, "resolved", output);
                        var resolvedAutomation = await Uia(host, popup);
                        Require(fixtures.Where(f => f.Expected.Length > 0).All(f => resolvedAutomation.Any(value => value.Name == f.Expected + " · " + names.GetOrdinal(f.Window))), "Expected application and ordinal UIA names");
                        Require(resolvedAutomation.Any(value => value.Type == "ControlType.ListItem") && resolvedAutomation.Any(value => value.Type == "ControlType.Group"), "Actual list item and group automation providers");
                        Require(Descendants<TaskButton>(bar).Where(button => button.DataContext is ApplicationWindow).All(button =>
                            TaskNameBinding.GetDisplayName(button) == names.GetName(button.DataContext).Name.Label), "Same direct labels");
                        stage = "queued-thumbnail-action";
                        var queuedThumbnail = (TaskThumbnail)thumbnails.Children[0];
                        var queuedPeer = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(queuedThumbnail);
                        var queuedInvoke = (System.Windows.Automation.Provider.IInvokeProvider)queuedPeer.GetPattern(System.Windows.Automation.Peers.PatternInterface.Invoke);
                        var foreground = GetForegroundWindow();
                        queuedInvoke.Invoke(); queuedThumbnail.DataContext = fixtures[2].Window;
                        await Dispatcher.Yield(DispatcherPriority.Background);
                        Require(GetForegroundWindow() == foreground, "Queued thumbnail rebind cannot select replacement HWND");
                        queuedThumbnail.DataContext = fixtures[0].Window;
                        queuedInvoke.Invoke(); queuedThumbnail.IsEnabled = false; queuedThumbnail.IsEnabled = true;
                        await Dispatcher.Yield(DispatcherPriority.Background);
                        Require(GetForegroundWindow() == foreground, "Disabled and re-enabled thumbnail cancels prior invocation");
                        observations.Add(new { scenario = "queued-thumbnail-action", cancelledRebind = true, cancelledDisable = true });
                        stage = "identity-refresh";
                        await Idle(names).WaitAsync(TimeSpan.FromSeconds(10));
                        SetId(fixtures[0].Window.Handle, "PlanB.Fixture.Terminal"); names.RefreshIdentities();
                        await Wait(() => names.GetName(fixtures[0].Window).Name.Label == "Terminal", 20);
                        await Check(host, root, popup, "changed-identity", output);
                        await Idle(names).WaitAsync(TimeSpan.FromSeconds(10));
                        SetId(fixtures[0].Window.Handle, "PlanB.Fixture.Firefox"); names.RefreshIdentities();
                        await Wait(() => names.GetName(fixtures[0].Window).Name.Label == "Firefox", 20);
                        stage = "title-churn";
                        foreach (var fixture in fixtures)
                            foreach (var canary in AppNamePrivacyFixtures.Canaries)
                            {
                                typeof(ApplicationWindow).GetField("_title", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(fixture.Window, canary.UnsafeProjection);
                                fixture.Window.OnPropertyChanged("Title");
                            }
                        await Check(host, root, popup, "title-churn", output);
                        stage = "simulated-monitors";
                        var monitorPolicy = typeof(TaskWindowList).Assembly.GetType("CairoDesktop.Taskbar.TaskbarFilter").GetMethod("MatchesScreen", BindingFlags.NonPublic | BindingFlags.Static);
                        source.Filter = value =>
                        {
                            int index = fixtures.FindIndex(fixture => ReferenceEquals(fixture.Window, value));
                            return (bool)monitorPolicy.Invoke(null, new object[] { true, index % 2 == 0, index != 1 });
                        };
                        await ComponentScenario.Present(host);
                        Require(source.Count < popupSource.Count && source.Contains(fixtures[1].Window), "Primary fallback includes simulated orphan monitor");
                        await Check(host, root, popup, "simulated-monitor-orphan", output);
                        source.Filter = null;
                        stage = "closure-during-publication";
                        await Idle(names).WaitAsync(TimeSpan.FromSeconds(10)); publications.Hold();
                        var closingNative = new Window { Title = "title-CANARY-L1 closure", ShowInTaskbar = false, WindowStyle = WindowStyle.None, Width = 96, Height = 64 };
                        new WindowInteropHelper(closingNative).EnsureHandle();
                        var closingHandle = new WindowInteropHelper(closingNative).Handle;
                        var closingWindow = ManagedWindow(closingHandle, closingNative.Title, "PlanB.Fixture.Firefox");
                        fixtures.Add(new Fixture(closingWindow, closingNative, "Firefox"));
                        SetId(closingHandle, "PlanB.Fixture.Firefox"); members.Add(closingWindow);
                        await Wait(() => publications.Count >= 2, 20);
                        await Check(host, root, popup, "held-publication", output);
                        members.RemoveAt(members.Count - 1);
                        SetId(closingHandle, null); closingNative.Close(); cleared.Add(closingHandle);
                        publications.Release(); await ComponentScenario.Present(host);
                        Require(names.GetName(closingWindow) == null, "Retired window cannot publish");
                        await Check(host, root, popup, "closed-publication", output);
                        foreach (int mode in new[] { 0, 1, 2 })
                        {
                            stage = "group-mode-" + mode;
                            settings.TaskbarGroupingStyle = mode;
                            await ComponentScenario.Present(host);
                            await Check(host, root, popup, "mode-" + mode + "-old-key", output);
                            // Simulate the category provider finishing a live regroup after its setting changed.
                            foreach (var fixture in fixtures) fixture.Window.Category = mode == 0 ?
                                (fixture.Expected == "Word" ? "Documents" : fixture.Expected == "制作" ? "制作" : "Editors") : "PlanB.Fixture." + fixture.Expected;
                            source.Refresh(); popupSource.Refresh();
                            await ComponentScenario.Present(host);
                            if (mode == 2)
                            {
                                // Keep the popup closed: its direct entries must not hide
                                // absent or indistinguishable combined GroupItem peers.
                                popup.IsOpen = false;
                                var originalOrder = source.Cast<ApplicationWindow>().Select(window => window.Handle).ToArray();
                                var originalOrdinals = members.Cast<ApplicationWindow>().Select(window => names.GetOrdinal(window)).ToArray();
                                source.Filter = value => !ReferenceEquals(value, fixtures[1].Window);
                                await ComponentScenario.Present(host);
                                await CheckCombined(host, root, popup, source, names, "one-firefox", output);
                                Require(source.Groups.Cast<CollectionViewGroup>().Single(group => group.Items.Contains(fixtures[0].Window)).Items.Count == 1, "One Firefox combined entry");
                                source.Filter = null;
                                await ComponentScenario.Present(host);
                                await CheckCombined(host, root, popup, source, names, "two-firefox", output);
                                Require(source.Groups.Cast<CollectionViewGroup>().Single(group => group.Items.Contains(fixtures[0].Window)).Items.Count == 2, "Two Firefox combined entries");
                                Require(originalOrder.SequenceEqual(source.Cast<ApplicationWindow>().Select(window => window.Handle)) && originalOrdinals.SequenceEqual(members.Cast<ApplicationWindow>().Select(window => names.GetOrdinal(window))), "Firefox transitions preserve HWND order and ordinals");
                            }
                            await Check(host, root, popup, "mode-" + mode, output);
                            settings.ShowTaskbarLabels = false;
                            await ComponentScenario.Present(host);
                            await Check(host, root, popup, "mode-" + mode + "-labels-off", output);
                            if (mode == 2) await CheckCombined(host, root, popup, source, names, "labels-off", output);
                            Require(Descendants<TextBlock>(bar).Where(block => block.Name == "WinTitle").All(block => block.Visibility == Visibility.Collapsed), "Hidden labels retain safe text");
                            settings.ShowTaskbarLabels = true;
                            if (mode == 2)
                            {
                                await ComponentScenario.Present(host);
                                await CheckCombined(host, root, popup, source, names, "labels-restored", output);
                                stage = "grouped-navigation";
                                popup.IsOpen = false;
                                var grouped = Descendants<TaskButton>(bar).First(button => button.WindowGroup?.Count > 1);
                                grouped.SelectWindow();
                                var navigation = grouped.ThumbWindow;
                                Require(navigation != null, "Actual grouped task navigation window");
                                navigation.Owner = host; navigation.Left = host.Left + 36; navigation.Top = host.Top + 120;
                                try
                                {
                                    await ComponentScenario.Present(navigation);
                                    var entries = Descendants<TaskThumbnail>(navigation).ToArray();
                                    Require(entries.Length == grouped.WindowGroup.Count && entries.All(entry => entry.IsLoaded && ReferenceEquals(entry.ThumbWindow, navigation)), "Real grouped thumbnail entries and owner bindings");
                                    var projections = Text(navigation).ToArray();
                                    Require(AppNamePrivacyFixtures.FindLeaks(projections).Count == 0 && !projections.Any(value => value?.Contains("PlanB.Fixture.", StringComparison.Ordinal) == true), "Safe grouped thumbnail projections");
                                    var automation = await Uia(navigation, new Popup());
                                    Require(AppNamePrivacyFixtures.FindLeaks(automation.Select(value => value.Name)).Count == 0, "Safe grouped thumbnail UIA");
                                    string entryName = TaskNameBinding.GetAccessibleName(entries[0]);
                                    Require(automation.Any(value => value.Name == entryName && value.Type == "ControlType.Custom"), "Actual invokable thumbnail automation entry");
                                    File.WriteAllText(Path.Combine(output, "uia-grouped-navigation.json"), JsonSerializer.Serialize(automation, new JsonSerializerOptions { WriteIndented = true }));
                                    var navigationHandle = new WindowInteropHelper(navigation).Handle;
                                    var expectedWindow = (ApplicationWindow)entries[0].DataContext;
                                    await Task.Run(() =>
                                    {
                                        var condition = new AndCondition(new PropertyCondition(AutomationElement.NameProperty, entryName), new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Custom));
                                        var entry = AutomationElement.FromHandle(navigationHandle).FindFirst(TreeScope.Descendants, condition);
                                        ((InvokePattern)entry.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
                                    }).WaitAsync(TimeSpan.FromSeconds(10));
                                    await Wait(() => GetForegroundWindow() == expectedWindow.Handle && !navigation.IsVisible, 5);
                                    Require(grouped.ThumbWindow == null, "Selection closes grouped navigation");
                                    observations.Add(new { scenario = "grouped-navigation", correctNativeTarget = true, entryCount = entries.Length });
                                }
                                finally { if (navigation.IsVisible) navigation.Close(); host.Activate(); }
                                popup.IsOpen = true;
                            }
                        }
                        stage = "selection";
                        popup.IsOpen = false;
                        settings.TaskbarGroupingStyle = 1;
                        await ComponentScenario.Present(host);
                        // Disabled actions and recovery use the same actual control and command source.
                        var recovery = Descendants<TaskButton>(bar).Single(value => ReferenceEquals(value.DataContext, missing));
                        var recoveryButton = (Button)recovery.FindName("btn");
                        recoveryButton.IsEnabled = false;
                        await Check(host, root, popup, "disabled", output);
                        Require(!(await Uia(host, popup)).Single(value => value.Type == "ControlType.Button" && value.Name == AutomationProperties.GetName(recoveryButton)).Enabled, "Disabled task action observed by UIA");
                        recovery.Settings = null;
                        Require(recovery.WindowGroup == null, "Missing settings detach command source");
                        recovery.Settings = settings;
                        recovery.DataContext = fixtures[0].Window;
                        recoveryButton.IsEnabled = true;
                        Require(ReferenceEquals(recovery.WindowGroup[0], fixtures[0].Window), "Recovered context binds correct target");
                        Require(TaskNameBinding.GetDisplayName(recovery) == "Firefox", "Recovered safe label");
                        TaskNameBinding.SetOwner(recovery, null);
                        Require(TaskNameBinding.GetDisplayName(recovery) == "Application", "Missing owner has safe placeholder before paint");
                        recovery.ClearValue(TaskNameBinding.OwnerProperty);
                        Require(TaskNameBinding.GetDisplayName(recovery) == "Firefox", "Inherited owner restored");
                        recovery.ClearValue(FrameworkElement.DataContextProperty);
                        foreach (var fixture in fixtures.Where(f => f.Native != null).Take(1))
                        { HostedDesktopNative.ShowWindow(fixture.Window.Handle, 6); } // Minimize only an owned synthetic HWND.
                        foreach (var fixture in fixtures.Where(f => f.Native != null && f.Expected.Length > 0 && !cleared.Contains(f.Window.Handle)))
                        {
                            var button = Descendants<TaskButton>(bar).Single(value => ReferenceEquals(value.DataContext, fixture.Window));
                            var inner = (Button)button.FindName("btn");
                            Require(ReferenceEquals(button.WindowGroup[0], fixture.Window), "Original command source");
                            string accessible = AutomationProperties.GetName(inner);
                            var hostHandle = new WindowInteropHelper(host).Handle;
                            await Task.Run(() =>
                            {
                                var condition = new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                                    new PropertyCondition(AutomationElement.NameProperty, accessible));
                                var matches = AutomationElement.FromHandle(hostHandle).FindAll(TreeScope.Descendants, condition);
                                if (matches.Count != 1) throw new InvalidOperationException("Unique task automation action");
                                ((InvokePattern)matches[0].GetCurrentPattern(InvokePattern.Pattern)).Invoke();
                            }).WaitAsync(TimeSpan.FromSeconds(10));
                            await Wait(() => GetForegroundWindow() == fixture.Window.Handle, 5);
                            observations.Add(new { scenario = "selected", fixture = fixtures.IndexOf(fixture), correctNativeTarget = true });
                            host.Activate(); await ComponentScenario.Present(host);
                        }
                        stage = "layout-and-focus";
                        popup.IsOpen = true;
                        var direct = Descendants<TaskButton>(bar).First(); var directButton = (Button)direct.FindName("btn");
                        directButton.Focus(); Require(directButton.IsKeyboardFocused, "Task keyboard focus");
                        var keyboardAutomation = await Uia(host, popup);
                        Require(keyboardAutomation.Any(value => value.Focused && value.Type == "ControlType.Button" && value.Name == AutomationProperties.GetName(directButton)), "Focused task action observed by real UIA");
                        File.WriteAllText(Path.Combine(output, "uia-keyboard-focused.json"), JsonSerializer.Serialize(keyboardAutomation, new JsonSerializerOptions { WriteIndented = true }));
                        var focused = Keyboard.FocusedElement;
                        directButton.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
                        Require(host.IsKeyboardFocusWithin && !ReferenceEquals(focused, Keyboard.FocusedElement), "Keyboard moves within task surface");
                        string themePath = Path.GetFullPath(Path.Combine(options["binary-directory"], "Themes", "Flat.xaml"));
                        Require(File.Exists(themePath) && (File.GetAttributes(themePath) & FileAttributes.ReparsePoint) == 0, "Reviewed loose theme file");
                        object oldGroupBrush = app.Resources["TaskGroupBorder"];
                        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(themePath, UriKind.Absolute) });
                        Require(!ReferenceEquals(oldGroupBrush, app.Resources["TaskGroupBorder"]) && app.Resources["TaskGroupBorder"] is SolidColorBrush changed && changed.Color == Color.FromArgb(0x77, 0, 0, 0), "Shipped theme resource changed");
                        report["theme"] = new { source = "Themes/Flat.xaml", sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(themePath))), resourceChanged = true };
                        await ComponentScenario.Present(host);
                        await Check(host, root, popup, "theme-swap", output);
                        var groupBounds = Descendants<GroupItem>(menu).Select(group => group.TransformToAncestor(menu).TransformBounds(new Rect(group.RenderSize))).ToArray();
                        Require(groupBounds.Length >= 2 && groupBounds.Zip(groupBounds.Skip(1), (a, b) => b.Top >= a.Bottom - 1).All(value => value), "Popup groups stack vertically");
                        var measured = root.PointToScreen(new Point()); var end = root.PointToScreen(new Point(root.ActualWidth, root.ActualHeight));
                        Require(end.Y - measured.Y > 0 && end.X - measured.X > 0, "Nonempty task surface");
                        var finalAutomation = await Uia(host, popup);
                        File.WriteAllText(Path.Combine(output, "taskbar-names-" + (options["expected-dpi"] == "96" ? "Low" : "High") + ".uia.json"), JsonSerializer.Serialize(finalAutomation, new JsonSerializerOptions { WriteIndented = true }));
                        Capture(host, root, popup, output, options);
                        Require(errors.IsEmpty, "No asynchronous WPF faults");
                        report["status"] = "passed"; success = true;
                    }
                    catch (Exception error) { report["failure"] = new { stage, type = error.GetType().FullName, hresult = error.HResult, checkId = (error as SurfaceCheckFailure)?.CheckId }; }
                    finally
                    {
                        popup.IsOpen = false;
                        names.Dispose(); metadata.Dispose(); publications.Dispose();
                        try { await Task.WhenAll(Idle(names), Idle(metadata)).WaitAsync(TimeSpan.FromSeconds(10)); }
                        catch (Exception error) { success = false; report["settlementFailure"] = error.GetType().FullName; }
                        Cleanup();
                        host.Close(); app.Shutdown();
                    }
                };
                host.Show(); app.Run();
            }
            catch (Exception error) { report["failure"] = new { stage, type = error.GetType().FullName, hresult = error.HResult, checkId = (error as SurfaceCheckFailure)?.CheckId }; }
            finally
            {
                names?.Dispose(); metadata?.Dispose(); publications?.Dispose();
                Cleanup();
                host?.Close();
                if (!errors.IsEmpty) { success = false; report["eventFaults"] = errors.Distinct().ToArray(); }
                report["status"] = success ? "passed" : "failed";
                report["component"] = "TaskbarNames"; report["variant"] = "after"; report["loadMode"] = "cold";
                report["assertions"] = assertions; report["observations"] = observations;
                report["profileUnchanged"] = !File.Exists(Program.ProfileSettingsPath());
                if (File.Exists(Program.ProfileSettingsPath())) { success = false; report["status"] = "failed"; }
                report["binaries"] = new[] { "CairoDesktop.Taskbar.dll", "CairoDesktop.Infrastructure.dll", "CairoDesktop.Common.dll" }.ToDictionary(name => name,
                    name => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(options["binary-directory"], name)))));
                File.WriteAllText(Path.Combine(output, "TaskbarNames-after-cold-" + options["resolution"] + ".json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            }
            return success ? 0 : 1;

            void Cleanup()
            {
                foreach (var fixture in fixtures)
                {
                    if (fixture.Native == null || cleared.Contains(fixture.Window.Handle)) continue;
                    try { SetId(fixture.Window.Handle, null); }
                    catch (Exception error) { success = false; report["cleanupFailure"] = error.GetType().FullName; }
                    finally
                    {
                        try { fixture.Native.Close(); cleared.Add(fixture.Window.Handle); }
                        catch (Exception error) { success = false; report["closeFailure"] = error.GetType().FullName; }
                    }
                }
            }
        }

        private static async Task CheckCombined(Window host, FrameworkElement root, Popup popup, ListCollectionView source, TaskDisplayNames names, string scenario, string output)
        {
            Require(!popup.IsOpen, "Combined UIA check has popup closed");
            await Check(host, root, popup, "combined-" + scenario, output);
            var actual = await Uia(host, popup, "taskbar-names-bar");
            var expected = source.Groups.Cast<CollectionViewGroup>().Select(group =>
            {
                var windows = group.Items.Cast<ApplicationWindow>().ToArray();
                var labels = windows.Select(window => names.GetName(window).Name.Label).Distinct(StringComparer.Ordinal).ToArray();
                string label = labels.Length == 1 ? labels[0] : "Application";
                long suffix = windows.Length > 1 ? windows.Length : names.GetOrdinal(windows[0]);
                return label + " · " + suffix.ToString(CultureInfo.CurrentUICulture);
            }).ToArray();
            var groups = actual.Where(value => value.Type == "ControlType.Group").Select(value => value.Name).ToArray();
            Require(expected.Length > 0 && expected.SequenceEqual(groups), "Combined group peers match safe names and ordinal or count in order");
            Require(groups.Distinct(StringComparer.Ordinal).Count() == groups.Length, "Combined duplicate labels remain distinguishable");
            observations.Add(new { scenario = "combined-" + scenario, groupCount = groups.Length, popupClosed = true, orderedNames = groups });
            File.WriteAllText(Path.Combine(output, "uia-combined-scoped-" + scenario + ".json"), JsonSerializer.Serialize(actual, new JsonSerializerOptions { WriteIndented = true }));
        }

        private static async Task Check(Window host, FrameworkElement root, Popup popup, string scenario, string output)
        {
            var wpf = Text(root).Concat(popup.IsOpen ? Text(popup.Child) : Array.Empty<string>()).ToArray();
            Require(AppNamePrivacyFixtures.FindLeaks(wpf).Count == 0, "Private text in WPF projection");
            Require(!wpf.Any(value => value?.Contains("PlanB.Fixture.", StringComparison.Ordinal) == true), "Opaque group key in WPF projection");
            var uia = await Uia(host, popup);
            Require(AppNamePrivacyFixtures.FindLeaks(uia.SelectMany(value => new[] { value.Name, value.Help, value.Id, value.Status })).Count == 0, "Private text in UIA projection");
            Require(!uia.Any(value => value.Name.Contains("PlanB.Fixture.", StringComparison.Ordinal) || value.Help.Contains("PlanB.Fixture.", StringComparison.Ordinal)), "Opaque group key in UIA projection");
            Require(uia.Any(value => value.Type == "ControlType.Button"), "Actual UIA buttons");
            observations.Add(new { scenario, wpfTextCount = wpf.Length, automationCount = uia.Count, leaks = 0 });
            File.WriteAllText(Path.Combine(output, "uia-" + scenario + ".json"), JsonSerializer.Serialize(uia, new JsonSerializerOptions { WriteIndented = true }));
        }
        private static async Task NegativeControl(Window host, FrameworkElement root, Popup popup, TaskButton button, string output)
        {
            var text = (TextBlock)button.FindName("WinTitle"); var inner = (Button)button.FindName("btn");
            var originalText = BindingOperations.GetBindingBase(text, TextBlock.TextProperty);
            var originalName = BindingOperations.GetBindingBase(inner, AutomationProperties.NameProperty);
            try
            {
                BindingOperations.SetBinding(text, TextBlock.TextProperty, new Binding("Title"));
                BindingOperations.SetBinding(inner, AutomationProperties.NameProperty, new Binding("Title"));
                await ComponentScenario.Present(host);
                var wpfLeaks = AppNamePrivacyFixtures.FindLeaks(Text(root));
                var uiaLeaks = AppNamePrivacyFixtures.FindLeaks((await Uia(host, popup)).Select(value => value.Name));
                Require(wpfLeaks.Count > 0 && uiaLeaks.Count > 0, "Negative control must detect a real unsafe binding");
                report["negativeControl"] = new { expectedFailure = true, wpfKinds = wpfLeaks.Select(value => value.ToString()), uiaKinds = uiaLeaks.Select(value => value.ToString()) };
            }
            finally
            {
                BindingOperations.SetBinding(text, TextBlock.TextProperty, originalText);
                BindingOperations.SetBinding(inner, AutomationProperties.NameProperty, originalName);
                await ComponentScenario.Present(host);
            }
            await Check(host, root, popup, "negative-restored", output);
        }
        private static IEnumerable<string> Text(DependencyObject root)
        {
            if (root == null) yield break;
            if (root is TextBlock block) yield return block.Text;
            if (root is AccessText access) yield return access.Text;
            if (root is ContentControl content && content.Content is string value) yield return value;
            if (root is FrameworkElement element)
            {
                if (element.ToolTip is string tip) yield return tip;
                yield return AutomationProperties.GetName(element); yield return AutomationProperties.GetHelpText(element);
                if (element.ContextMenu != null)
                    foreach (var menu in element.ContextMenu.Items.OfType<MenuItem>())
                        if (menu.Header is string header) yield return header;
            }
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (var text in Text(VisualTreeHelper.GetChild(root, i))) yield return text;
        }
        private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
        {
            if (root is T value) yield return value;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (var child in Descendants<T>(VisualTreeHelper.GetChild(root, i))) yield return child;
        }
        private sealed record UiaValue(string Name, string Help, string Id, string Status, string Type, bool Enabled, bool Offscreen, bool Focused);
        private static async Task<List<UiaValue>> Uia(Window host, Popup popup, string automationId = null)
        {
            var handles = new List<IntPtr> { new WindowInteropHelper(host).Handle };
            if (popup.IsOpen)
            {
                Require(popup.Child is FrameworkElement element && element.IsLoaded, "Actual loaded popup surface");
                var source = PresentationSource.FromVisual(popup.Child) as HwndSource;
                Require(source != null && source.Handle != IntPtr.Zero, "Actual popup HWND provider");
                handles.Add(source.Handle);
            }
            return await Task.Run(() =>
            {
                var values = new List<UiaValue>();
                foreach (var handle in handles)
                {
                    var root = AutomationElement.FromHandle(handle);
                    if (automationId != null)
                    {
                        root = root.FindFirst(TreeScope.Subtree, new PropertyCondition(AutomationElement.AutomationIdProperty, automationId));
                        if (root == null) throw new SurfaceCheckFailure("Taskbar list automation scope");
                    }
                    foreach (AutomationElement element in root.FindAll(TreeScope.Subtree, System.Windows.Automation.Condition.TrueCondition))
                    {
                        var current = element.Current;
                        if (current.ProcessId != Environment.ProcessId) throw new InvalidOperationException("Foreign automation provider");
                        values.Add(new UiaValue(current.Name, current.HelpText, current.AutomationId, current.ItemStatus, current.ControlType.ProgrammaticName, current.IsEnabled, current.IsOffscreen, current.HasKeyboardFocus));
                    }
                }
                return values;
            }).WaitAsync(TimeSpan.FromSeconds(15));
        }
        private static async Task Wait(Func<bool> ready, int seconds)
        {
            var clock = Stopwatch.StartNew();
            while (!ready()) { if (clock.Elapsed.TotalSeconds > seconds) throw new TimeoutException("Task surface deadline"); await Task.Delay(20); }
        }
        private static Task Idle(object owner) => (Task)owner.GetType().GetProperty("WhenIdle", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(owner);
        private static ApplicationWindow ManagedWindow(IntPtr handle, string title, string category)
        {
            var window = new ApplicationWindow(null, handle) { Category = category };
            void Set(string name, object value) => typeof(ApplicationWindow).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(window, value);
            Set("_title", title); Set("_showInTaskbar", true); Set("_isUWP", false);
            Set("_winFileName", Environment.ProcessPath); Set("_winFileDescription", "Budget-private-2026.xlsx");
            var image = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 80, 120, 180, 255 }, 4);
            image.Freeze(); window.Icon = image;
            return window;
        }
        private sealed record Fixture(ApplicationWindow Window, Window Native, string Expected);
        private sealed class HoldingContext : SynchronizationContext, IDisposable
        {
            private readonly Dispatcher dispatcher;
            private readonly ConcurrentQueue<(SendOrPostCallback Callback, object State)> queue = new ConcurrentQueue<(SendOrPostCallback, object)>();
            private bool released, disposed;
            internal HoldingContext(Dispatcher dispatcher) => this.dispatcher = dispatcher;
            internal int Count => queue.Count;
            public override void Post(SendOrPostCallback callback, object state)
            {
                lock (queue)
                {
                    if (disposed) return;
                    if (released) dispatcher.BeginInvoke(() => callback(state));
                    else queue.Enqueue((callback, state));
                }
            }
            internal void Release()
            { lock (queue) { released = true; while (queue.TryDequeue(out var post)) post.Callback(post.State); } }
            internal void Hold() { lock (queue) { if (!queue.IsEmpty) throw new InvalidOperationException("Publication barrier not empty"); released = false; } }
            public void Dispose() { lock (queue) { disposed = true; queue.Clear(); } }
        }

        private static void Capture(Window host, FrameworkElement root, Popup popup, string output, Dictionary<string, string> options)
        {
            IntPtr awareness = HostedDesktopNative.SetThreadDpiAwarenessContext(new IntPtr(-4));
            if (awareness == IntPtr.Zero) throw new InvalidOperationException("Task capture awareness");
            try
            {
                IntPtr handle = new WindowInteropHelper(host).Handle;
                int dpi = (int)HostedDesktopNative.GetDpiForWindow(handle);
                var mode = HostedDesktopNative.Current();
                Require(dpi == int.Parse(options["expected-dpi"], CultureInfo.InvariantCulture), "Actual task surface DPI");
                Require(mode.w + "x" + mode.h == options["resolution"], "Actual task display resolution");
                Point a = root.PointToScreen(new Point()); Point b = root.PointToScreen(new Point(root.ActualWidth, root.ActualHeight));
                var region = System.Drawing.Rectangle.FromLTRB((int)Math.Ceiling(a.X), (int)Math.Ceiling(a.Y), (int)Math.Floor(b.X), (int)Math.Floor(b.Y));
                Require(region.Width > 0 && region.Height > 0 && region.Left >= 0 && region.Top >= 0 && region.Right <= mode.w && region.Bottom <= mode.h, "Contained task crop");
                var allowed = new HashSet<IntPtr> { handle };
                if (popup.IsOpen && PresentationSource.FromVisual(popup.Child) is HwndSource source) allowed.Add(source.Handle);
                var origin = new NativePoint();
                Require(GetClientRect(handle, out var client) && ClientToScreen(handle, ref origin), "Known task host client bounds");
                var clientRegion = System.Drawing.Rectangle.FromLTRB(origin.X, origin.Y, origin.X + client.Right, origin.Y + client.Bottom);
                Require(clientRegion.Contains(region), "Crop wholly inside synthetic host client");
                foreach (var owned in allowed.Where(value => value != handle))
                    Require(GetWindowRect(owned, out var popupBounds) && region.Contains(System.Drawing.Rectangle.FromLTRB(popupBounds.Left, popupBounds.Top, popupBounds.Right, popupBounds.Bottom)), "Popup wholly inside task crop");
                bool reachedHost = false, clear = true;
                EnumWindows((window, _) =>
                {
                    if (window == handle) { reachedHost = true; return false; }
                    if (!HostedDesktopNative.IsWindowVisible(window) || allowed.Contains(window)) return true;
                    if (!GetWindowRect(window, out var rect) || rect.Right <= rect.Left || rect.Bottom <= rect.Top || region.IntersectsWith(System.Drawing.Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom))) clear = false;
                    return true;
                }, IntPtr.Zero);
                Require(reachedHost && clear, "Unobstructed synthetic task crop");
                string scale = dpi == 96 ? "Low" : "High";
                string name = "taskbar-names-" + scale + ".png";
                using var bitmap = new System.Drawing.Bitmap(region.Width, region.Height);
                using (var graphics = System.Drawing.Graphics.FromImage(bitmap)) graphics.CopyFromScreen(region.Left, region.Top, 0, 0, region.Size);
                bitmap.Save(Path.Combine(output, name), System.Drawing.Imaging.ImageFormat.Png);
                report["capture"] = new { path = name, sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(output, name)))), dpi,
                    displayWidth = mode.w, displayHeight = mode.h, region.X, region.Y, region.Width, region.Height,
                    source = "Direct physical crop of contained unobstructed synthetic task surfaces; no full desktop image" };
            }
            finally { HostedDesktopNative.SetThreadDpiAwarenessContext(awareness); }
        }
        [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
        private delegate bool EnumWindow(IntPtr window, IntPtr state);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindow callback, IntPtr state);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out NativeRect rect);
        [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out NativeRect rect);
        [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref NativePoint point);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [StructLayout(LayoutKind.Sequential)] private struct Key { public Guid Format; public uint Id; }
        [StructLayout(LayoutKind.Explicit, Size = 24)] private struct Variant { [FieldOffset(0)] public ushort Type; [FieldOffset(8)] public IntPtr Pointer; }
        [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface PropertyStore
        {
            void GetCount(out uint count); void GetAt(uint index, out Key key); void GetValue(ref Key key, out Variant value);
            void SetValue(ref Key key, ref Variant value); void Commit();
        }
        [DllImport("shell32.dll", PreserveSig = false)] private static extern void SHGetPropertyStoreForWindow(IntPtr window, [In, MarshalAs(UnmanagedType.LPStruct)] Guid iid, out PropertyStore store);
        [DllImport("ole32.dll")] private static extern int PropVariantClear(ref Variant value);
        private static void SetId(IntPtr window, string id)
        {
            SHGetPropertyStoreForWindow(window, typeof(PropertyStore).GUID, out var store);
            var key = new Key { Format = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Id = 5 };
            var value = new Variant { Type = id == null ? (ushort)0 : (ushort)31, Pointer = id == null ? IntPtr.Zero : Marshal.StringToCoTaskMemUni(id) };
            try { store.SetValue(ref key, ref value); }
            finally { PropVariantClear(ref value); Marshal.ReleaseComObject(store); }
        }
    }
}
