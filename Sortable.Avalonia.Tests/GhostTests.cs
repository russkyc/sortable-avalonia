using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Headless.XUnit;
using Xunit;
using SortableLib = Sortable.Avalonia.Sortable;

namespace Sortable.Avalonia.Tests;

public class GhostTests
{
    private static IDataTemplate MarkerTemplate(string marker)
    {
        return new FuncDataTemplate<TestItem>((item, _) => new Border
        {
            Child = new TextBlock { Text = marker }
        }, supportsRecycling: false);
    }

    private static bool HasMarker(DragTestHost host, string marker)
    {
        return host.GetOverlayPresenters().Any(p => DragTestHost.PresenterShowsMarker(p, marker));
    }

    [AvaloniaFact]
    public void Defaults_ShowDestinationGhostWithItemTemplateAndOpacity()
    {
        using var host = DragTestHost.Create(itemCount: 6, virtualized: false);
        Assert.True(SortableLib.GetShowSourceGhost(host.Control));
        Assert.True(SortableLib.GetShowDestinationGhost(host.Control));
        Assert.Null(SortableLib.GetSourceGhostTemplate(host.Control));
        Assert.Null(SortableLib.GetDestinationGhostTemplate(host.Control));
        Assert.False(SortableLib.GetIsDragSource(host.Control));

        var target = host.GetContainerPoint(2);
        host.StartDrag(0);
        Assert.True(SortableLib.GetIsDragSource(host.Control));
        host.MoveDrag(target);

        var placeholder = Assert.Single(host.GetOverlayPresenters());
        Assert.Equal(0.5, placeholder.Opacity);
        Assert.Same(host.Control.ItemTemplate, placeholder.ContentTemplate);

        host.EndDrag(target);
        Assert.False(SortableLib.GetIsDragSource(host.Control));
        Assert.Empty(host.GetOverlayPresenters());
    }

    [AvaloniaFact]
    public void DestinationGhostTemplate_RendersCustomMarkerAtInsertionSlot()
    {
        using var host = DragTestHost.Create(
            itemCount: 6,
            virtualized: false,
            destinationGhost: MarkerTemplate("DST_GHOST"));

        var target = host.GetContainerPoint(3);
        host.StartDrag(0);
        host.MoveDrag(target);

        var presenter = Assert.Single(host.GetOverlayPresenters());
        Assert.True(DragTestHost.PresenterShowsMarker(presenter, "DST_GHOST"));
        Assert.Equal(1.0, presenter.Opacity);

        host.EndDrag(target);
        Assert.Empty(host.GetOverlayPresenters());
    }

    [AvaloniaFact]
    public void ShowDestinationGhostFalse_HidesPlaceholderAndStillCommits()
    {
        using var host = DragTestHost.Create(
            itemCount: 6,
            virtualized: false,
            destinationGhost: MarkerTemplate("DST_GHOST"),
            showDestinationGhost: false);

        var target = host.GetContainerPoint(3);
        host.StartDrag(0);
        host.MoveDrag(target);

        Assert.False(HasMarker(host, "DST_GHOST"));

        host.EndDrag(target);
        var args = Assert.IsType<SortableUpdateEventArgs>(Assert.Single(host.UpdateCommand.Arguments));
        Assert.Equal(0, args.OldIndex);
        Assert.Equal(3, args.NewIndex);
    }

    [AvaloniaFact]
    public void ShowDestinationGhost_RuntimeChangeRemovesAndRestoresPresenter()
    {
        using var host = DragTestHost.Create(
            itemCount: 6,
            virtualized: false,
            destinationGhost: MarkerTemplate("DST_GHOST"));

        var target = host.GetContainerPoint(3);
        host.StartDrag(0);
        host.MoveDrag(target);
        Assert.True(HasMarker(host, "DST_GHOST"));

        SortableLib.SetShowDestinationGhost(host.Control, false);
        host.Flush();
        Assert.False(HasMarker(host, "DST_GHOST"));

        SortableLib.SetShowDestinationGhost(host.Control, true);
        host.Flush();
        Assert.True(HasMarker(host, "DST_GHOST"));

        host.EndDrag(target);
        Assert.Empty(host.GetOverlayPresenters());
    }

    [AvaloniaFact]
    public void SourceGhostTemplate_RendersCustomMarkerAndHidesOriginalContainer()
    {
        using var host = DragTestHost.Create(
            itemCount: 6,
            virtualized: false,
            sourceGhost: MarkerTemplate("SRC_GHOST"));
        SortableLib.SetMode(host.Control, SortableMode.Swap);

        var target = host.GetContainerPoint(3);
        host.StartDrag(0);
        host.MoveDrag(target);

        Assert.True(HasMarker(host, "SRC_GHOST"));
        var originalContainer = host.GetContainer(0)!;
        Assert.Equal(0.0, originalContainer.Opacity);

        host.EndDrag(target);
        Assert.False(HasMarker(host, "SRC_GHOST"));
        Assert.Equal(1.0, originalContainer.Opacity);
    }

    [AvaloniaFact]
    public void ShowSourceGhostFalse_HidesSourceRepresentation()
    {
        using var host = DragTestHost.Create(
            itemCount: 6,
            virtualized: false,
            sourceGhost: MarkerTemplate("SRC_GHOST"),
            showSourceGhost: false);
        SortableLib.SetMode(host.Control, SortableMode.Swap);

        var target = host.GetContainerPoint(3);
        host.StartDrag(0);
        host.MoveDrag(target);

        Assert.False(HasMarker(host, "SRC_GHOST"));
        Assert.Equal(0.0, host.GetContainer(0)!.Opacity);

        host.EndDrag(target);
        Assert.Equal(1.0, host.GetContainer(0)!.Opacity);
    }

}
