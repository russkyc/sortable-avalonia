using global::Avalonia.Controls.Presenters;
using global::Avalonia.Controls.Templates;
using Avalonia.VisualTree;
using Avalonia.Headless.XUnit;
using Xunit;
using SortableLib = Sortable.Avalonia.Sortable;

namespace Sortable.Avalonia.Tests;

public class CrossCollectionTests
{
    private static IDataTemplate MarkerTemplate(string marker)
    {
        return new FuncDataTemplate<TestItem>((item, _) => new global::Avalonia.Controls.Border
        {
            Child = new global::Avalonia.Controls.TextBlock { Text = marker }
        }, supportsRecycling: false);
    }

    private static bool HasMarker(CrossListTestHost host, string marker)
    {
        var overlay = global::Avalonia.Controls.Primitives.OverlayLayer.GetOverlayLayer(host.Window);
        if (overlay == null) return false;
        return overlay.Children.OfType<global::Avalonia.Controls.Canvas>()
            .SelectMany(c => c.Children)
            .OfType<ContentPresenter>()
            .Any(p => p.GetVisualDescendants().OfType<global::Avalonia.Controls.TextBlock>().Any(t => t.Text == marker));
    }

    [AvaloniaFact]
    public void CrossCollectionDrag_ShowsSourceAndDestinationTemplatesAndMovesItem()
    {
        using var host = CrossListTestHost.Create(
            sourceCount: 6,
            targetCount: 6,
            sourceGhost: MarkerTemplate("SRC_GHOST"),
            destinationGhost: MarkerTemplate("DST_GHOST"));

        var moved = host.SourceItems[1];
        host.StartDrag(1);
        var targetPoint = host.GetPoint(host.Target, 3);
        host.MoveDrag(targetPoint);

        Assert.True(SortableLib.GetIsDragSource(host.Source));
        Assert.False(SortableLib.GetIsDragSource(host.Target));
        Assert.True(HasMarker(host, "SRC_GHOST"), "Expected custom source ghost");
        Assert.True(HasMarker(host, "DST_GHOST"), "Expected custom destination ghost");

        host.EndDrag(targetPoint);

        var args = Assert.IsType<SortableDropEventArgs>(Assert.Single(host.DropCommand.Arguments));
        Assert.Equal(1, args.OldIndex);
        Assert.InRange(args.NewIndex, 3, 4);
        Assert.DoesNotContain(moved, host.SourceItems);
        Assert.Same(moved, host.TargetItems[args.NewIndex]);
        Assert.False(SortableLib.GetIsDragSource(host.Source));
        Assert.False(HasMarker(host, "SRC_GHOST"));
        Assert.False(HasMarker(host, "DST_GHOST"));
        var remainingSourceContainer = host.Source.ContainerFromIndex(0) as global::Avalonia.Controls.Control;
        Assert.NotNull(remainingSourceContainer);
        Assert.Equal(1.0, remainingSourceContainer!.Opacity);
    }

    [AvaloniaFact]
    public void CrossCollectionDrag_VirtualizedTarget_InsertsAtAbsoluteIndex()
    {
        using var host = CrossListTestHost.Create(sourceCount: 5, targetCount: 1000, virtualizedTarget: true);
        host.ScrollTarget(4000);
        var realized = host.GetTargetRealizedIndices();
        Assert.True(realized.Count >= 4, $"Expected realized target containers, got {realized.Count}");
        var hoveredIndex = realized[1];
        var expectedInsertIndex = realized[2];

        var moved = host.SourceItems[0];
        host.StartDrag(0);
        var targetPoint = host.GetPoint(host.Target, hoveredIndex);
        host.MoveDrag(targetPoint);
        host.EndDrag(targetPoint);

        var args = Assert.IsType<SortableDropEventArgs>(Assert.Single(host.DropCommand.Arguments));
        Assert.Equal(0, args.OldIndex);
        Assert.Equal(expectedInsertIndex, args.NewIndex);
        Assert.DoesNotContain(moved, host.SourceItems);
        Assert.Same(moved, host.TargetItems[expectedInsertIndex]);
    }
}
