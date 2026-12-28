using Avalonia.Headless.XUnit;
using Xunit;

namespace Sortable.Avalonia.Tests;

public class SmokeTests
{
    [AvaloniaFact]
    public void NonVirtualizedList_ReordersItem()
    {
        using var host = DragTestHost.Create(itemCount: 5, virtualized: false);
        var target = host.GetContainerPoint(2);
        host.Drag(0, target);

        Assert.Single(host.UpdateCommand.Arguments);
        var args = Assert.IsType<SortableUpdateEventArgs>(host.UpdateCommand.Arguments[0]);
        Assert.Equal(0, args.OldIndex);
        Assert.Equal(2, args.NewIndex);
        Assert.Equal(1, host.Items[0].Id);
        Assert.Equal(0, host.Items[2].Id);
    }

    [AvaloniaFact]
    public void NonVirtualizedItemsControl_ReordersItem()
    {
        using var host = DragTestHost.Create(itemCount: 5, virtualized: false, useListBox: false);
        var target = host.GetContainerPoint(3);
        host.Drag(1, target);

        Assert.Single(host.UpdateCommand.Arguments);
        var args = Assert.IsType<SortableUpdateEventArgs>(host.UpdateCommand.Arguments[0]);
        Assert.Equal(1, args.OldIndex);
        Assert.Equal(3, args.NewIndex);
        Assert.Equal(1, host.Items[3].Id);
    }

    [AvaloniaFact]
    public void VirtualizedList_UsesVirtualizingPanel()
    {
        using var host = DragTestHost.Create(itemCount: 1000, virtualized: true);
        Assert.Equal(1000, host.Control.ItemCount);
        Assert.IsType<global::Avalonia.Controls.VirtualizingStackPanel>(host.Control.ItemsPanelRoot);
        var realized = host.Control.GetRealizedContainers().Count();
        Assert.True(realized < 1000, $"Expected virtualization, realized {realized}");
    }
}
