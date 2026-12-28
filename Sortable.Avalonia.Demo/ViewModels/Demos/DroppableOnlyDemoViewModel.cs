// MIT License
// 
// Copyright (c) 2026 Russell Camo (russkyc)
// 
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
// 
// The above copyright notice and this permission notice shall be included in all
// copies or substantial portions of the Software.
// 
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
// SOFTWARE.

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sortable.Avalonia.Demo.Models;

using FluentIcons.Common;

namespace Sortable.Avalonia.Demo.ViewModels.Demos;

public partial class DroppableOnlyDemoViewModel : DemoViewModelBase
{
    [ObservableProperty]
    private ObservableCollection<SortableItem> _dropZoneA =
    [
        new SortableItem("Incident ticket #4021") { Icon = Icon.Alert, Note = "P0 - Opened 2h ago" },
        new SortableItem("Incident ticket #4028") { Icon = Icon.Alert, Note = "P1 - Opened 4h ago" },
        new SortableItem("Incident ticket #4030") { Icon = Icon.Alert, Note = "P1 - Opened 6h ago" },
  ];

    [ObservableProperty]
    private ObservableCollection<SortableItem> _dropZoneB =
    [
        new SortableItem("Escalation queue #778") { Icon = Icon.ArrowUp, Note = "P0 - Escalated by enterprise" },
        new SortableItem("Escalation queue #779") { Icon = Icon.ArrowUp, Note = "P1 - Customer SLA at risk" },
  ];

    [RelayCommand]
    private void OnItemDropped(SortableDropEventArgs e)
    {
        if (e.Item is not SortableItem item) return;
        e.IsAccepted = true;
        e.TransferMode = SortableTransferMode.Move;
        var isToEscalation = ReferenceEquals(e.TargetCollection, DropZoneB);
        if (TryApplyDropMutation(e))
            LogEvent(isToEscalation ? Icon.ArrowUp : Icon.ArrowDown,
            $"'{item.Name}' moved to {(isToEscalation ? "Tier 2 Escalations" : "Tier 1 Intake")}");
    }
}
