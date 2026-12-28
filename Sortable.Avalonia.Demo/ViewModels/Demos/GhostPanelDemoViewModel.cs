// MIT License
// Copyright (c) 2026 Russell Camo (russkyc)

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sortable.Avalonia.Demo.Models;

using FluentIcons.Common;

namespace Sortable.Avalonia.Demo.ViewModels.Demos;

public partial class GhostPanelDemoViewModel : DemoViewModelBase
{
    [ObservableProperty]
    private ObservableCollection<SortableItem> _intake = new()
  {
      new SortableItem("Design review request") { Tag = "P1", Note = "Needs feedback" },
          new SortableItem("Customer follow-up") { Tag = "P0", Note = "Waiting on reply" },
              new SortableItem("Draft release notes") { Tag = "P2", Note = "Almost done" },
                  new SortableItem("Fix login redirect") { Tag = "P1", Note = "Repro in staging" }
  };

    [ObservableProperty]
    private ObservableCollection<SortableItem> _completed = new()
  {
      new SortableItem("Archive old logs") { Tag = "P3", Note = "Only item in this column" }
  };

    [ObservableProperty]
    private bool _showSourceGhost = true;

    [ObservableProperty]
    private bool _showDestinationGhost = true;

    [ObservableProperty]
    private bool _hideSingletonOriginGhost = true;

    [RelayCommand]
    private void ItemDropped(SortableDropEventArgs e)
    {
        if (e.Item is not SortableItem item) return;

        var toCompleted = ReferenceEquals(e.TargetCollection, Completed);
        e.IsAccepted = true;
        e.TransferMode = SortableTransferMode.Move;
        if (TryApplyDropMutation(e))
        {
            LogEvent(Icon.ArrowRight, $"'{item.Name}' moved to {(toCompleted ? "Completed" : "Intake")}");
        }
    }

    [RelayCommand]
    private void ItemReleased(SortableReleaseEventArgs e)
    {
        LogEvent(Icon.ArrowExport, $"'{e.Item}' released outside a column");
    }
}
