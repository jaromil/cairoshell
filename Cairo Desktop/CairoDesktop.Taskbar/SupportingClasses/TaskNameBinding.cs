// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Data;
using CairoDesktop.Common;
using CairoDesktop.Common.Localization;
using ManagedShell.WindowsTasks;

namespace CairoDesktop.Taskbar.SupportingClasses
{
    /// <summary>Safe text before first paint, with one subscription per loaded surface.
    /// Window objects remain the DataContext and command targets; only text is projected.</summary>
    public static class TaskNameBinding
    {
        public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached("Enabled", typeof(bool), typeof(TaskNameBinding), new PropertyMetadata(false, EnabledChanged));
        public static readonly DependencyProperty OwnerProperty = DependencyProperty.RegisterAttached("Owner", typeof(TaskDisplayNames), typeof(TaskNameBinding), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits, PresentationChanged));
        public static readonly DependencyProperty CategoryModeProperty = DependencyProperty.RegisterAttached("CategoryMode", typeof(bool), typeof(TaskNameBinding), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits, PresentationChanged));
        public static readonly DependencyProperty CategoriesProperty = DependencyProperty.RegisterAttached("Categories", typeof(TaskCategoryNames), typeof(TaskNameBinding), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits, PresentationChanged));
        private static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached("State", typeof(Presentation), typeof(TaskNameBinding));
        private static readonly DependencyPropertyKey DisplayNameKey = DependencyProperty.RegisterAttachedReadOnly("DisplayName", typeof(string), typeof(TaskNameBinding), new PropertyMetadata("Application"));
        public static readonly DependencyProperty DisplayNameProperty = DisplayNameKey.DependencyProperty;
        private static readonly DependencyPropertyKey AccessibleNameKey = DependencyProperty.RegisterAttachedReadOnly("AccessibleName", typeof(string), typeof(TaskNameBinding), new PropertyMetadata("Application"));
        public static readonly DependencyProperty AccessibleNameProperty = AccessibleNameKey.DependencyProperty;

        public static bool GetEnabled(DependencyObject target) => (bool)target.GetValue(EnabledProperty);
        public static void SetEnabled(DependencyObject target, bool value) => target.SetValue(EnabledProperty, value);
        public static TaskDisplayNames GetOwner(DependencyObject target) => (TaskDisplayNames)target.GetValue(OwnerProperty);
        public static void SetOwner(DependencyObject target, TaskDisplayNames value) => target.SetValue(OwnerProperty, value);
        public static bool GetCategoryMode(DependencyObject target) => (bool)target.GetValue(CategoryModeProperty);
        public static void SetCategoryMode(DependencyObject target, bool value) => target.SetValue(CategoryModeProperty, value);
        public static TaskCategoryNames GetCategories(DependencyObject target) => (TaskCategoryNames)target.GetValue(CategoriesProperty);
        public static void SetCategories(DependencyObject target, TaskCategoryNames value) => target.SetValue(CategoriesProperty, value);
        public static string GetDisplayName(DependencyObject target) => (string)target.GetValue(DisplayNameProperty);
        public static string GetAccessibleName(DependencyObject target) => (string)target.GetValue(AccessibleNameProperty);
        private static void EnabledChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
        {
            if (target is not FrameworkElement element) return;
            if ((bool)args.NewValue)
            {
                var state = new Presentation(element);
                target.SetValue(StateProperty, state);
                state.Start();
            }
            else
            {
                (target.GetValue(StateProperty) as Presentation)?.Dispose();
                target.ClearValue(StateProperty);
            }
        }
        private static void PresentationChanged(DependencyObject target, DependencyPropertyChangedEventArgs args) =>
            (target.GetValue(StateProperty) as Presentation)?.Refresh();

        internal static (string Label, string Accessible) Describe(object context, TaskDisplayNames names, bool categoryMode, TaskCategoryNames categories = null)
        {
            string fallback = new AppNameResolver(genericLabel: DisplayString.sSettings_Taskbar_GroupByApplication).Resolve(new AppNameInput()).Label;
            string label = fallback;
            long suffix = 0;
            switch (context)
            {
                case ApplicationWindow window:
                    label = names?.GetName(window)?.Name.Label ?? fallback;
                    suffix = names?.GetOrdinal(window) ?? 0;
                    break;
                case TaskGroup tasks:
                    label = names?.GetDisplayName(tasks.Windows) ?? fallback;
                    suffix = tasks.Windows.Count > 1 ? tasks.Windows.Count : names?.GetOrdinal(tasks.Windows.FirstOrDefault()) ?? 0;
                    break;
                case CollectionViewGroup category:
                    // Only the explicit category mode grants provenance to group.Name.
                    if (categoryMode && categories != null && categories.TryGetLabel(category.Name, out var heading)) label = heading;
                    else
                    {
                        label = names?.GetDisplayName(category.Items) ?? fallback;
                        // Combined templates expose the GroupItem itself to UIA, rather
                        // than its button. Match the button's count or stable ordinal.
                        suffix = category.Items.Count > 1 ? category.Items.Count : names?.GetOrdinal(category.Items.FirstOrDefault()) ?? 0;
                    }
                    break;
            }
            return (label, suffix > 0 ? label + " · " + suffix.ToString(CultureInfo.CurrentUICulture) : label);
        }

        private sealed class Presentation : IDisposable
        {
            private readonly FrameworkElement element;
            private TaskDisplayNames owner;
            private TaskCategoryNames categories;
            private INotifyPropertyChanged group;
            private INotifyCollectionChanged members;
            private bool loaded;
            internal Presentation(FrameworkElement element) => this.element = element;
            internal void Start()
            {
                element.Loaded += Loaded;
                element.Unloaded += Unloaded;
                element.DataContextChanged += DataChanged;
                loaded = element.IsLoaded;
                Refresh();
            }
            private void Loaded(object sender, RoutedEventArgs args) { loaded = true; Refresh(); }
            private void Unloaded(object sender, RoutedEventArgs args) { loaded = false; Detach(); }
            private void DataChanged(object sender, DependencyPropertyChangedEventArgs args) => Refresh();
            private void Changed(object sender, PropertyChangedEventArgs args) => Update();
            private void MembershipChanged(object sender, NotifyCollectionChangedEventArgs args) => Update();
            internal void Refresh()
            {
                Detach();
                if (loaded)
                {
                    owner = GetOwner(element);
                    if (owner != null) owner.PropertyChanged += Changed;
                    categories = GetCategories(element);
                    if (categories != null) categories.PropertyChanged += Changed;
                    if (element.DataContext is TaskGroup taskGroup)
                    {
                        group = taskGroup;
                        group.PropertyChanged += Changed;
                        members = taskGroup.Windows;
                    }
                    else if (element.DataContext is CollectionViewGroup collection) members = collection.Items;
                    if (members != null) members.CollectionChanged += MembershipChanged;
                }
                Update();
            }
            private void Update()
            {
                var name = Describe(element.DataContext, GetOwner(element), GetCategoryMode(element), GetCategories(element));
                element.SetValue(DisplayNameKey, name.Label);
                element.SetValue(AccessibleNameKey, name.Accessible);
                AutomationProperties.SetName(element, name.Accessible);
            }
            private void Detach()
            {
                if (owner != null) owner.PropertyChanged -= Changed;
                if (categories != null) categories.PropertyChanged -= Changed;
                if (group != null) group.PropertyChanged -= Changed;
                if (members != null) members.CollectionChanged -= MembershipChanged;
                owner = null; categories = null; group = null; members = null;
            }
            public void Dispose()
            {
                Detach();
                element.Loaded -= Loaded;
                element.Unloaded -= Unloaded;
                element.DataContextChanged -= DataChanged;
            }
        }
    }
}
