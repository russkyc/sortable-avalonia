using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SortableLib = Sortable.Avalonia.Sortable;

namespace Sortable.Avalonia.Tests;

public sealed class CrossListTestHost : IDisposable
{
    public Window Window { get; }
    public ItemsControl Source { get; }
    public ItemsControl Target { get; }
    public ObservableCollection<TestItem> SourceItems { get; }
    public ObservableCollection<TestItem> TargetItems { get; }
    public RecordingCommand DropCommand { get; }

    private CrossListTestHost(
        Window window,
        ItemsControl source,
        ItemsControl target,
        ObservableCollection<TestItem> sourceItems,
        ObservableCollection<TestItem> targetItems)
    {
        Window = window;
        Source = source;
        Target = target;
        SourceItems = sourceItems;
        TargetItems = targetItems;
        DropCommand = new RecordingCommand(p =>
        {
            if (p is SortableDropEventArgs e) e.ApplyDropMutation();
        });
    }

    public static CrossListTestHost Create(
        int sourceCount = 6,
        int targetCount = 6,
        bool virtualizedTarget = false,
        IDataTemplate? sourceGhost = null,
        IDataTemplate? destinationGhost = null)
    {
        var sourceItems = new ObservableCollection<TestItem>();
        for (var i = 0; i < sourceCount; i++) sourceItems.Add(new TestItem(i));
        var targetItems = new ObservableCollection<TestItem>();
        for (var i = 0; i < targetCount; i++) targetItems.Add(new TestItem(1000 + i));

        var template = new FuncDataTemplate<TestItem>((item, _) =>
        {
            var border = new Border
            {
                Height = 30,
                Background = Brushes.Transparent,
                Child = new TextBlock { Text = item?.Name ?? string.Empty }
            };
            SortableLib.SetIsSortable(border, true);
            return border;
        }, supportsRecycling: false);

        var source = CreateList(sourceItems, template, virtualized: false);
        var target = CreateList(targetItems, template, virtualized: virtualizedTarget);

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*"),
            Children = { source, target }
        };
        Grid.SetColumn(target, 1);

        var window = new Window
        {
            Width = 800,
            Height = 300,
            Content = grid
        };

        var host = new CrossListTestHost(window, source, target, sourceItems, targetItems);

        SortableLib.SetSortable(source, true);
        SortableLib.SetGroup(source, "kanban");
        SortableLib.SetGroup(target, "kanban");
        SortableLib.SetDroppable(target, true);
        SortableLib.SetDropCommand(target, host.DropCommand);
        SortableLib.SetUpdateCommand(source, new RecordingCommand(_ => { }));
        SortableLib.SetUpdateCommand(target, new RecordingCommand(_ => { }));
        if (sourceGhost != null) SortableLib.SetSourceGhostTemplate(source, sourceGhost);
        if (destinationGhost != null) SortableLib.SetDestinationGhostTemplate(target, destinationGhost);

        window.Show();
        host.Flush();
        return host;
    }

    private static ListBox CreateList(ObservableCollection<TestItem> items, IDataTemplate template, bool virtualized)
    {
        return new ListBox
        {
            ItemsSource = items,
            ItemTemplate = template,
            ItemsPanel = virtualized
                ? new FuncTemplate<Panel?>(() => new VirtualizingStackPanel())
                : new FuncTemplate<Panel?>(() => new StackPanel())
        };
    }

    public void Flush()
    {
        Dispatcher.UIThread.RunJobs();
        Window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    public Point GetPoint(ItemsControl control, int index)
    {
        var container = control.ContainerFromIndex(index) as Control
            ?? throw new InvalidOperationException($"No realized container at index {index}");
        var surface = container.GetVisualDescendants().OfType<Border>()
            .FirstOrDefault(b => SortableLib.GetIsSortable(b)) ?? container;
        var point = surface.TranslatePoint(new Point(surface.Bounds.Width / 2, surface.Bounds.Height / 2), Window);
        return point ?? throw new InvalidOperationException("Could not translate point");
    }

    public void StartDrag(int index)
    {
        var start = GetPoint(Source, index);
        Window.MouseDown(start, MouseButton.Left, RawInputModifiers.None);
        Flush();
        Window.MouseMove(new Point(start.X + 6, start.Y + 6), RawInputModifiers.LeftMouseButton);
        Flush();
    }

    public void MoveDrag(Point point)
    {
        Window.MouseMove(point, RawInputModifiers.LeftMouseButton);
        Flush();
    }

    public void EndDrag(Point point)
    {
        Window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        Flush();
    }

    public ScrollViewer FindTargetScrollViewer()
    {
        return Target.GetVisualDescendants().OfType<ScrollViewer>().First();
    }

    public void ScrollTarget(double offsetY)
    {
        var sv = FindTargetScrollViewer();
        sv.Offset = new Vector(sv.Offset.X, offsetY);
        Flush();
    }

    public List<int> GetTargetRealizedIndices()
    {
        return Target.GetRealizedContainers()
            .Select(c => Target.IndexFromContainer(c))
            .Where(i => i >= 0)
            .OrderBy(i => i)
            .ToList();
    }

    public void Dispose() => Window.Close();
}
