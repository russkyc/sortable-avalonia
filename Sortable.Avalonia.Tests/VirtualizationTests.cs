using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Xunit;

namespace Sortable.Avalonia.Tests;

public class VirtualizationTests
{
    private static List<int> GetRealizedIndices(ItemsControl control)
    {
        return control.GetRealizedContainers()
            .Select(c => control.IndexFromContainer(c))
            .Where(i => i >= 0)
            .OrderBy(i => i)
            .ToList();
    }

    [AvaloniaFact]
    public void VirtualizedList_DragWithinRealizedRange_ReordersByAbsoluteIndex()
    {
        using var host = DragTestHost.Create(itemCount: 1000, virtualized: true);
        var realized = GetRealizedIndices(host.Control);
        Assert.Contains(0, realized);
        var targetIndex = realized[Math.Min(4, realized.Count - 1)];

        var target = host.GetContainerPoint(targetIndex);
        host.Drag(0, target);

        var args = Assert.IsType<SortableUpdateEventArgs>(Assert.Single(host.UpdateCommand.Arguments));
        Assert.Equal(0, args.OldIndex);
        Assert.Equal(targetIndex, args.NewIndex);
        Assert.Equal(0, host.Items[targetIndex].Id);
    }

    [AvaloniaFact]
    public void VirtualizedList_DragAfterScroll_UsesAbsoluteIndices()
    {
        using var host = DragTestHost.Create(itemCount: 1000, virtualized: true);
        host.ScrollToOffset(4000);
        var realized = GetRealizedIndices(host.Control);
        Assert.True(realized.Count >= 3, $"Expected realized containers, got {realized.Count}");
        Assert.True(realized[0] > 0, "Expected scrolled realization window");
        var fromIndex = realized[1];
        var toIndex = realized[Math.Min(4, realized.Count - 1)];

        host.Drag(fromIndex, host.GetContainerPoint(toIndex));

        var args = Assert.IsType<SortableUpdateEventArgs>(Assert.Single(host.UpdateCommand.Arguments));
        Assert.Equal(fromIndex, args.OldIndex);
        Assert.Equal(toIndex, args.NewIndex);
        Assert.Equal(fromIndex, host.Items[toIndex].Id);
    }

    [AvaloniaFact]
    public void VirtualizedList_DragBeyondInitiallyRealizedRange_CommitsCorrectItem()
    {
        using var host = DragTestHost.Create(itemCount: 1000, virtualized: true);
        host.StartDrag(2);
        Assert.Contains(2, GetRealizedIndices(host.Control));
        Assert.True(Sortable.GetIsDragSource(host.Control));

        host.ScrollToOffset(5000);
        var realized = GetRealizedIndices(host.Control);
        Assert.DoesNotContain(2, realized);
        var targetIndex = realized[Math.Min(2, realized.Count - 1)];
        var targetPoint = host.GetContainerPoint(targetIndex);

        host.MoveDrag(targetPoint);
        host.EndDrag(targetPoint);

        var args = Assert.IsType<SortableUpdateEventArgs>(Assert.Single(host.UpdateCommand.Arguments));
        Assert.Equal(2, args.OldIndex);
        Assert.Equal(targetIndex, args.NewIndex);
        Assert.Equal(2, host.Items[targetIndex].Id);
        Assert.False(Sortable.GetIsDragSource(host.Control));
    }

    [AvaloniaFact]
    public void VirtualizedList_DragUpwardAfterScroll_UsesAbsoluteIndices()
    {
        using var host = DragTestHost.Create(itemCount: 1000, virtualized: true);
        host.ScrollToOffset(4000);
        var realized = GetRealizedIndices(host.Control);
        var fromIndex = realized[Math.Min(4, realized.Count - 1)];
        var toIndex = realized[0];

        host.Drag(fromIndex, host.GetContainerPoint(toIndex));

        var args = Assert.IsType<SortableUpdateEventArgs>(Assert.Single(host.UpdateCommand.Arguments));
        Assert.Equal(fromIndex, args.OldIndex);
        Assert.Equal(toIndex, args.NewIndex);
        Assert.Equal(fromIndex, host.Items[toIndex].Id);
    }

    [AvaloniaFact]
    public void VirtualizedList_ClearsPreviewVisualsAfterRelease()
    {
        using var host = DragTestHost.Create(itemCount: 1000, virtualized: true);
        host.StartDrag(1);
        host.ScrollToOffset(3000);
        var realized = GetRealizedIndices(host.Control);
        var targetPoint = host.GetContainerPoint(realized[1]);
        host.MoveDrag(targetPoint);
        host.EndDrag(targetPoint);

        foreach (var container in host.Control.GetRealizedContainers().OfType<Control>())
        {
            Assert.Equal(1.0, container.Opacity);
            var matrix = container.RenderTransform?.Value ?? Matrix.Identity;
            Assert.Equal(Matrix.Identity, matrix);
        }
    }

    [AvaloniaFact]
    public void NonVirtualizedList_StillReordersAfterChanges()
    {
        using var host = DragTestHost.Create(itemCount: 8, virtualized: false);
        var targetIndex = 5;
        host.Drag(1, host.GetContainerPoint(targetIndex));

        var args = Assert.IsType<SortableUpdateEventArgs>(Assert.Single(host.UpdateCommand.Arguments));
        Assert.Equal(1, args.OldIndex);
        Assert.Equal(targetIndex, args.NewIndex);
        Assert.Equal(1, host.Items[targetIndex].Id);
    }
}
