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

public partial class HorizontalStackDemoViewModel : DemoViewModelBase
{
    [ObservableProperty]
    private ObservableCollection<SortableItem> _horizontalItems =
    [
        new SortableItem("Ideas") { Icon = Icon.Lightbulb, Note = "34 items" },
        new SortableItem("Backlog") { Icon = Icon.AppsList, Note = "67 items" },
        new SortableItem("In Progress") { Icon = Icon.ArrowSync,  Note = "8 active" },
        new SortableItem("In Review") { Icon = Icon.DocumentSearch,  Note = "4 open PRs" },
        new SortableItem("Staging") { Icon = Icon.ArrowUpload, Note = "2 queued" },
        new SortableItem("Released")  { Icon = Icon.CheckmarkCircle, Note = "142 shipped" },
  ];

    [RelayCommand]
    private void OnItemRelease(SortableReleaseEventArgs e)
    {
        if (e.Item is not SortableItem item) return;
        LogEvent(Icon.ArrowExport, $"'{item.Name}' released without dropping");
    }

    [RelayCommand]
    private void OnSortHorizontalItemsProgrammatically()
    {
        if (HorizontalItems.Count > 0)
            LogEvent(Icon.ArrowUp, $"Moved '{HorizontalItems[^1].Name}' to front");
        RotateLastItemToFront(HorizontalItems);
    }

    [RelayCommand]
    private void OnRandomizeHorizontalItems()
    {
        LogEvent(Icon.ArrowShuffle, "Pipeline stages shuffled");
        ShuffleCollection(HorizontalItems);
    }
}
