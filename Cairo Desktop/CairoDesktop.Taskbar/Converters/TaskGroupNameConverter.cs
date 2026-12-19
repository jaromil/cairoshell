using CairoDesktop.Common;
using CairoDesktop.Common.Localization;
using CairoDesktop.Taskbar.SupportingClasses;
using System;
using System.Windows.Data;

namespace CairoDesktop.Taskbar.Converters
{
    [ValueConversion(typeof(CollectionViewGroup), typeof(string))]
    public class TaskGroupNameConverter : IValueConverter
    {
        public TaskDisplayNames Names { get; set; }
        public Settings Settings { get; set; }
        public TaskCategoryNames Categories { get; set; }
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            if (value is CollectionViewGroup group && group.ItemCount > 0)
            {
                if (Settings != null && TaskbarLayout.UsesProgramCategories(Settings.TaskbarGroupingStyle) && Categories != null && Categories.TryGetLabel(group.Name, out var category))
                {
                    return category;
                }

                return Names?.GetDisplayName(group.Items) ?? Fallback();
            }

            return Fallback();
        }
        private static string Fallback() => new AppNameResolver(genericLabel: DisplayString.sSettings_Taskbar_GroupByApplication).Resolve(new AppNameInput()).Label;

        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            return Binding.DoNothing;
        }
    }
}
