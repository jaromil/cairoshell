using CairoDesktop.Taskbar.SupportingClasses;
using System;
using System.Windows.Data;

namespace CairoDesktop.Taskbar.Converters
{
    [ValueConversion(typeof(CollectionViewGroup), typeof(TaskGroup))]
    public class TaskGroupConverter : IValueConverter
    {
        public TaskDisplayNames Names { get; set; }
        public Common.Settings Settings { get; set; }
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            if (value is CollectionViewGroup group)
            {
                return new TaskGroup(group.Items, Names, activate: false, settings: Settings,
                    dispatcher: new System.Windows.Threading.DispatcherSynchronizationContext(System.Windows.Threading.Dispatcher.CurrentDispatcher));
            }

            return null;
        }

        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            return Binding.DoNothing;
        }
    }
}
