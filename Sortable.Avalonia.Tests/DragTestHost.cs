using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Markup.Xaml.Templates;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.Themes.Fluent2;
using Sortable.Avalonia;
using SortableLib = Sortable.Avalonia.Sortable;

namespace Sortable.Avalonia.Tests;

public sealed class RecordingCommand : System.Windows.Input.ICommand
{
    private readonly Action<object?> _execute;

    public RecordingCommand(Action<object?> execute) => _execute = execute;

    public List<object?> Arguments { get; } = new();

    public event EventHandler? CanExecuteChanged
    {
        add { }
        remove { }
    }

    public bool CanExecute(object? parameter) => true;

    public void Execute(object? parameter)
    {
        Arguments.Add(parameter);
        _execute(parameter);
    }
}

public sealed class DragTestHost : IDisposable
{
    public Window Window { get; }
    public ItemsControl Control { get; }
    public ObservableCollection<TestItem> Items { get; }
    public RecordingCommand UpdateCommand { get; }
    public RecordingCommand DropCommand { get; }
    public RecordingCommand ReleaseCommand { get; }
    public RecordingCommand TransferCommand { get; }
    public double ItemHeight { get; }

    private DragTestHost(Window window, ItemsControl control, ObservableCollection<TestItem> items, double itemHeight)
    {
        Window = window;
        Control = control;
        Items = items;
        ItemHeight = itemHeight;
        UpdateCommand = new RecordingCommand(p =>
        {
            if (p is SortableUpdateEventArgs e) e.ApplyUpdateMutation();
        });
        DropCommand = new RecordingCommand(p =>
        {
            if (p is SortableDropEventArgs e) e.ApplyDropMutation();
        });
        ReleaseCommand = new RecordingCommand(_ => { });
        TransferCommand = new RecordingCommand(p =>
        {
            if (p is SortableDropEventArgs e) e.ApplyDropMutation();
        });
    }

    public static DragTestHost Create(
        int itemCount = 1000,
        bool virtualized = true,
        bool horizontal = false,
        bool useListBox = true,
        double itemHeight = 30,
        double windowWidth = 400,
        double windowHeight = 300,
        bool droppable = false,
        IDataTemplate? sourceGhost = null,
        IDataTemplate? destinationGhost = null,
        bool showSourceGhost = true,
        bool showDestinationGhost = true)
    {
        var items = new ObservableCollection<TestItem>();
        for (var i = 0; i < itemCount; i++)
        {
            items.Add(new TestItem(i));
        }

        var hostItems = new ItemsControl();
        hostItems.ItemsSource = items;
        hostItems.ItemTemplate = new FuncDataTemplate<TestItem>((item, _) =>
        {
            var border = new Border
            {
                Height = itemHeight,
                Background = Brushes.Transparent,
                Child = new TextBlock { Text = item?.Name ?? string.Empty, VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Center }
            };
            SortableLib.SetIsSortable(border, true);
            return border;
        }, supportsRecycling: false);

        if (virtualized)
        {
            hostItems.ItemsPanel = new FuncTemplate<Panel?>(() =>
            {
                var panel = new VirtualizingStackPanel();
                if (horizontal) panel.Orientation = global::Avalonia.Layout.Orientation.Horizontal;
                return panel;
            });
        }
        else
        {
            hostItems.ItemsPanel = new FuncTemplate<Panel?>(() =>
            {
                var panel = new StackPanel();
                if (horizontal) panel.Orientation = global::Avalonia.Layout.Orientation.Horizontal;
                return panel;
            });
        }

        ItemsControl control = hostItems;
        if (useListBox)
        {
            var listBox = new ListBox
            {
                ItemsSource = items,
                ItemTemplate = hostItems.ItemTemplate,
                ItemsPanel = hostItems.ItemsPanel
            };
            control = listBox;
        }

        var host = new DragTestHost(
            new Window
            {
                Width = windowWidth,
                Height = windowHeight,
                Content = control
            },
            control,
            items,
            itemHeight);

        SortableLib.SetSortable(control, true);
        if (droppable) SortableLib.SetDroppable(control, true);
        SortableLib.SetUpdateCommand(control, host.UpdateCommand);
        if (control is not ListBox)
        {
            SortableLib.SetDropCommand(control, host.DropCommand);
            SortableLib.SetTransferCommand(control, host.TransferCommand);
        }
        else
        {
            SortableLib.SetDropCommand(control, host.DropCommand);
            SortableLib.SetTransferCommand(control, host.TransferCommand);
        }
        SortableLib.SetReleaseCommand(control, host.ReleaseCommand);
        if (sourceGhost != null) SortableLib.SetSourceGhostTemplate(control, sourceGhost);
        if (destinationGhost != null) SortableLib.SetDestinationGhostTemplate(control, destinationGhost);
        SortableLib.SetShowSourceGhost(control, showSourceGhost);
        SortableLib.SetShowDestinationGhost(control, showDestinationGhost);

        host.Show();
        return host;
    }

    public void Show()
    {
        Window.Show();
        Flush();
    }

    public void Flush()
    {
        Dispatcher.UIThread.RunJobs();
        Window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    public Control? GetContainer(int index) => Control.ContainerFromIndex(index) as Control;

    public Point GetContainerPoint(int index)
    {
        var container = GetContainer(index) ?? throw new InvalidOperationException($"No realized container at index {index}");
        var surface = container.GetVisualDescendants().OfType<Border>()
            .FirstOrDefault(b => SortableLib.GetIsSortable(b)) ?? (Control)container;
        var point = surface.TranslatePoint(new Point(surface.Bounds.Width / 2, surface.Bounds.Height / 2), Window);
        return point ?? throw new InvalidOperationException("Could not translate container point");
    }

    public Point GetContainerTopLeft(int index)
    {
        var container = GetContainer(index) ?? throw new InvalidOperationException($"No realized container at index {index}");
        var point = container.TranslatePoint(new Point(0, 0), Window);
        return point ?? throw new InvalidOperationException("Could not translate container point");
    }

    public void MouseDown(Point point) => Window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);

    public void MouseMove(Point point) => Window.MouseMove(point, RawInputModifiers.LeftMouseButton);

    public void MouseUp(Point point) => Window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);

    public Point StartDrag(int fromIndex)
    {
        var start = GetContainerPoint(fromIndex);
        MouseDown(start);
        Flush();
        MouseMove(new Point(start.X + 6, start.Y + 6));
        Flush();
        return start;
    }

    public void MoveDrag(Point point)
    {
        MouseMove(point);
        Flush();
    }

    public void EndDrag(Point point)
    {
        MouseUp(point);
        Flush();
    }

    public void Drag(int fromIndex, Point targetPoint)
    {
        StartDrag(fromIndex);
        MoveDrag(targetPoint);
        EndDrag(targetPoint);
    }

    public ScrollViewer FindScrollViewer()
    {
        return Window.GetVisualDescendants().OfType<ScrollViewer>().First();
    }

    public void ScrollToOffset(double offsetY)
    {
        var scrollViewer = FindScrollViewer();
        scrollViewer.Offset = new Vector(scrollViewer.Offset.X, offsetY);
        Flush();
    }

    public IEnumerable<ContentPresenter> GetOverlayPresenters()
    {
        var overlay = global::Avalonia.Controls.Primitives.OverlayLayer.GetOverlayLayer(Window);
        if (overlay == null) return Array.Empty<ContentPresenter>();
        return overlay.Children.OfType<Canvas>()
            .SelectMany(canvas => canvas.Children)
            .OfType<ContentPresenter>()
            .ToList();
    }

    public static bool PresenterShowsMarker(ContentPresenter presenter, string marker)
    {
        return presenter.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == marker);
    }

    public void Dispose()
    {
        Window.Close();
    }
}

public sealed class TestItem
{
    public int Id { get; }
    public string Name => $"Item {Id}";
    public TestItem(int id) => Id = id;
    public override string ToString() => Name;
}
