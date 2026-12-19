// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace CairoDesktop.Taskbar.SupportingClasses
{
    /// <summary>Thumbnail item peers use the same presentation as captions, including
    /// when a data item temporarily has no realized container.</summary>
    public sealed class TaskThumbnailItems : ItemsControl
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new SafeItemsPeer(this);
        private sealed class SafeItemsPeer : ItemsControlAutomationPeer
        {
            private readonly TaskThumbnailItems items;
            internal SafeItemsPeer(TaskThumbnailItems items) : base(items) => this.items = items;
            protected override ItemAutomationPeer CreateItemAutomationPeer(object item) => new SafeItemPeer(item, this, items);
        }
        private sealed class SafeItemPeer : ItemAutomationPeer
        {
            private readonly TaskThumbnailItems items;
            internal SafeItemPeer(object item, ItemsControlAutomationPeer parent, TaskThumbnailItems items) : base(item, parent) => this.items = items;
            protected override string GetNameCore() => TaskNameBinding.Describe(Item, TaskNameBinding.GetOwner(items), false).Accessible;
            protected override string GetClassNameCore() => nameof(TaskThumbnail);
            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ListItem;
        }
    }
}
