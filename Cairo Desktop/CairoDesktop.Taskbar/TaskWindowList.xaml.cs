// SPDX-License-Identifier: GPL-3.0-or-later
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation.Peers;
using CairoDesktop.Common;
using CairoDesktop.Taskbar.Converters;
using CairoDesktop.Taskbar.SupportingClasses;

namespace CairoDesktop.Taskbar
{
    /// <summary>The same running-task templates serve the bar, popup and controlled hosts.
    /// This control owns no shell enumeration, appbar, metadata service or native registration.</summary>
    public partial class TaskWindowList : ListView
    {
        public static readonly DependencyProperty NamesProperty = DependencyProperty.Register(nameof(Names), typeof(TaskDisplayNames), typeof(TaskWindowList), new PropertyMetadata(null, Changed));
        public static readonly DependencyProperty SettingsProperty = DependencyProperty.Register(nameof(Settings), typeof(Settings), typeof(TaskWindowList), new PropertyMetadata(null, Changed));
        public static readonly DependencyProperty CategoriesProperty = DependencyProperty.Register(nameof(Categories), typeof(TaskCategoryNames), typeof(TaskWindowList), new PropertyMetadata(null, Changed));
        public static readonly DependencyProperty ParentTaskbarProperty = DependencyProperty.Register(nameof(ParentTaskbar), typeof(Taskbar), typeof(TaskWindowList));
        public static readonly DependencyProperty PopupModeProperty = DependencyProperty.Register(nameof(PopupMode), typeof(bool), typeof(TaskWindowList), new PropertyMetadata(false, Changed));
        public static readonly DependencyProperty ButtonWidthProperty = DependencyProperty.Register(nameof(ButtonWidth), typeof(double), typeof(TaskWindowList), new PropertyMetadata(double.NaN));
        public TaskDisplayNames Names { get => (TaskDisplayNames)GetValue(NamesProperty); set => SetValue(NamesProperty, value); }
        public Settings Settings { get => (Settings)GetValue(SettingsProperty); set => SetValue(SettingsProperty, value); }
        public TaskCategoryNames Categories { get => (TaskCategoryNames)GetValue(CategoriesProperty); set => SetValue(CategoriesProperty, value); }
        public Taskbar ParentTaskbar { get => (Taskbar)GetValue(ParentTaskbarProperty); set => SetValue(ParentTaskbarProperty, value); }
        public bool PopupMode { get => (bool)GetValue(PopupModeProperty); set => SetValue(PopupModeProperty, value); }
        public double ButtonWidth { get => (double)GetValue(ButtonWidthProperty); set => SetValue(ButtonWidthProperty, value); }
        private Settings observed;
        private bool loaded;
        public TaskWindowList() : this(null) { }
        internal TaskWindowList(ResourceDictionary resources)
        {
            if (resources != null) Resources.MergedDictionaries.Add(resources);
            InitializeComponent();
            Loaded += (_, _) => { loaded = true; Configure(); };
            Unloaded += (_, _) => { loaded = false; Detach(); };
            Configure();
        }
        private static void Changed(DependencyObject sender, DependencyPropertyChangedEventArgs args) => ((TaskWindowList)sender).Configure();
        private void Configure()
        {
            if (Resources["groupConverter"] is TaskGroupConverter converter) { converter.Names = Names; converter.Settings = Settings; }
            TaskNameBinding.SetOwner(this, Names);
            TaskNameBinding.SetCategories(this, Categories);
            TaskNameBinding.SetCategoryMode(this, Settings != null && TaskbarLayout.UsesProgramCategories(Settings.TaskbarGroupingStyle));
            SetResourceReference(StyleProperty, PopupMode ? "TaskListStyle" : "TaskbarListView");
            Detach();
            if (loaded && Settings != null) { observed = Settings; observed.PropertyChanged += SettingChanged; }
        }
        private void SettingChanged(object sender, PropertyChangedEventArgs args)
        { if (args.PropertyName == nameof(CairoDesktop.Common.Settings.TaskbarGroupingStyle)) TaskNameBinding.SetCategoryMode(this, TaskbarLayout.UsesProgramCategories(Settings.TaskbarGroupingStyle)); }
        private void Detach() { if (observed != null) observed.PropertyChanged -= SettingChanged; observed = null; }
        protected override AutomationPeer OnCreateAutomationPeer() => new SafeListPeer(this);
        private sealed class SafeListPeer : ListViewAutomationPeer
        {
            private readonly TaskWindowList list;
            internal SafeListPeer(TaskWindowList list) : base(list) => this.list = list;
            protected override ItemAutomationPeer CreateItemAutomationPeer(object item) => new SafeItemPeer(item, this, list);
        }
        private sealed class SafeItemPeer : ListBoxItemAutomationPeer
        {
            private readonly TaskWindowList list;
            internal SafeItemPeer(object item, ListViewAutomationPeer parent, TaskWindowList list) : base(item, parent) => this.list = list;
            protected override string GetNameCore() => TaskNameBinding.Describe(Item, list.Names, TaskNameBinding.GetCategoryMode(list), list.Categories).Accessible;
        }
    }
}
