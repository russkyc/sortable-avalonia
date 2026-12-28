// MIT License
// Copyright (c) 2026 Russell Camo (russkyc)

using System.Collections.Generic;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sortable.Avalonia.Demo.Models;

using FluentIcons.Common;

namespace Sortable.Avalonia.Demo.ViewModels.Demos;

public partial class VirtualizedListDemoViewModel : DemoViewModelBase
{
    private const int ItemCount = 1000;

    [ObservableProperty]
    private ObservableCollection<SortableItem> _items = [];

    public VirtualizedListDemoViewModel()
    {
        LoadItems();
    }

    [RelayCommand]
    private void LoadItems()
    {
        var items = new ObservableCollection<SortableItem>();
        var priorities = new[] { "P0", "P1", "P2", "P3" };
        for (var i = 0; i < ItemCount; i++)
        {
            items.Add(new SortableItem($"Task #{i + 1:0000}")
            {
                Tag = priorities[i % priorities.Length],
                Note = $"Row {i + 1} of {ItemCount}"
            });
        }

        Items = items;
    }

    [RelayCommand]
    private void ReverseItems()
    {
        var reversed = new List<SortableItem>(Items);
        reversed.Reverse();
        Items = new ObservableCollection<SortableItem>(reversed);
        LogEvent(Icon.ArrowSwap, "List reversed");
    }
}
