// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;

namespace CairoDesktop.Taskbar.SupportingClasses
{
    /// <summary>Positive provenance for explicit category headings. Group keys alone,
    /// including keys left by an in-progress regroup, never grant display authority.</summary>
    public sealed class TaskCategoryNames : INotifyPropertyChanged
    {
        private HashSet<string> known = new HashSet<string>(StringComparer.Ordinal);
        public TaskCategoryNames(IEnumerable<string> headings) => Update(headings);
        public event PropertyChangedEventHandler PropertyChanged;
        public void Update(IEnumerable<string> headings)
        {
            ArgumentNullException.ThrowIfNull(headings);
            var next = new HashSet<string>(headings.Where(value => !string.IsNullOrWhiteSpace(value)), StringComparer.Ordinal);
            if (next.SetEquals(known)) return;
            known = next;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TryGetLabel)));
        }
        public bool TryGetLabel(object key, out string label)
        {
            label = key is string text && known.Contains(text) ? text : null;
            return label != null;
        }
    }
}
