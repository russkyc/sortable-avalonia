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

using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Controls.Templates;
using Avalonia.Markup.Xaml.Templates;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Sortable.Avalonia.Internal;

namespace Sortable.Avalonia;

/// <summary>
/// Provides attached properties and drag-and-drop sorting behavior for <see cref="ItemsControl"/>.
/// </summary>
public partial class Sortable
{
    /// <summary>
    /// Enables sortable behavior on an <see cref="ItemsControl"/>.
    /// </summary>
    public static readonly AttachedProperty<bool> SortableProperty =
        AvaloniaProperty.RegisterAttached<Sortable, ItemsControl, bool>("Sortable");

    /// <summary>
    /// Gets whether sortable behavior is enabled for the specified <see cref="ItemsControl"/>.
    /// </summary>
    public static bool GetSortable(ItemsControl element) => element.GetValue(SortableProperty);

    /// <summary>
    /// Sets whether sortable behavior is enabled for the specified <see cref="ItemsControl"/>.
    /// </summary>
    public static void SetSortable(ItemsControl element, bool value) => element.SetValue(SortableProperty, value);

    /// <summary>
    /// Group name used to restrict cross-collection drag/drop targets.
    /// </summary>
    public static readonly AttachedProperty<string?> GroupProperty =
        AvaloniaProperty.RegisterAttached<Sortable, ItemsControl, string?>("Group");

    /// <summary>
    /// Gets the drag/drop group for the specified <see cref="ItemsControl"/>.
    /// </summary>
    public static string? GetGroup(ItemsControl element) => element.GetValue(GroupProperty);

    /// <summary>
    /// Sets the drag/drop group for the specified <see cref="ItemsControl"/>.
    /// </summary>
    public static void SetGroup(ItemsControl element, string? value) => element.SetValue(GroupProperty, value);

    /// <summary>
    /// Command invoked for same-collection reorder updates.
    /// </summary>
    public static readonly AttachedProperty<ICommand?> UpdateCommandProperty =
        AvaloniaProperty.RegisterAttached<Sortable, ItemsControl, ICommand?>("UpdateCommand");

    /// <summary>
    /// Gets the update command for the specified <see cref="ItemsControl"/>.
    /// </summary>
    public static ICommand? GetUpdateCommand(ItemsControl element) => element.GetValue(UpdateCommandProperty);

    /// <summary>
    /// Sets the update command for the specified <see cref="ItemsControl"/>.
    /// </summary>
    public static void SetUpdateCommand(ItemsControl element, ICommand? value) =>
        element.SetValue(UpdateCommandProperty, value);

    /// <summary>
    /// Legacy command invoked for cross-collection transfers.
    /// </summary>
    public static readonly AttachedProperty<ICommand?> TransferCommandProperty =
        AvaloniaProperty.RegisterAttached<Sortable, ItemsControl, ICommand?>("TransferCommand");

    /// <summary>
    /// Gets the transfer command for the specified <see cref="ItemsControl"/>.
    /// </summary>
    public static ICommand? GetTransferCommand(ItemsControl element) => element.GetValue(TransferCommandProperty);

    /// <summary>
    /// Sets the transfer command for the specified <see cref="ItemsControl"/>.
    /// </summary>
    public static void SetTransferCommand(ItemsControl element, ICommand? value) =>
        element.SetValue(TransferCommandProperty, value);
    
    /// <summary>
    /// Enables binding to a command that fires when an item is released outside any valid ItemsControl.
    /// </summary>
    public static readonly AttachedProperty<ICommand?> ReleaseCommandProperty =
        AvaloniaProperty.RegisterAttached<Sortable, ItemsControl, ICommand?>("ReleaseCommand");

    /// <summary>
    /// Gets the release command for the specified <see cref="ItemsControl"/>.
    /// </summary>
    public static ICommand? GetReleaseCommand(ItemsControl element) => element.GetValue(ReleaseCommandProperty);

    /// <summary>
    /// Sets the release command for the specified <see cref="ItemsControl"/>.
    /// </summary>
    public static void SetReleaseCommand(ItemsControl element, ICommand? value) =>
        element.SetValue(ReleaseCommandProperty, value);

    /// <summary>
    /// Enables an <see cref="ItemsControl"/> as a valid cross-collection drop target.
    /// </summary>
    public static readonly AttachedProperty<bool> DroppableProperty =
        AvaloniaProperty.RegisterAttached<Sortable, ItemsControl, bool>("Droppable");

    /// <summary>
    /// Gets whether cross-collection dropping is enabled for the specified <see cref="ItemsControl"/>.
    /// </summary>
    public static bool GetDroppable(ItemsControl element) => element.GetValue(DroppableProperty);

    /// <summary>
    /// Sets whether cross-collection dropping is enabled for the specified <see cref="ItemsControl"/>.
    /// </summary>
    public static void SetDroppable(ItemsControl element, bool value) => element.SetValue(DroppableProperty, value);

    /// <summary>
    /// Command invoked for reversible drop operations.
    /// </summary>
    public static readonly AttachedProperty<ICommand?> DropCommandProperty =
        AvaloniaProperty.RegisterAttached<Sortable, ItemsControl, ICommand?>("DropCommand");

    /// <summary>
    /// Gets the drop command for the specified <see cref="ItemsControl"/>.
    /// </summary>
    public static ICommand? GetDropCommand(ItemsControl element) => element.GetValue(DropCommandProperty);

    /// <summary>
    /// Sets the drop command for the specified <see cref="ItemsControl"/>.
    /// </summary>
    public static void SetDropCommand(ItemsControl element, ICommand? value) =>
        element.SetValue(DropCommandProperty, value);

    /// <summary>
    /// Controls reordering behavior when dragging within the same collection.
    /// </summary>
    public static readonly AttachedProperty<SortableMode> ModeProperty =
        AvaloniaProperty.RegisterAttached<Sortable, ItemsControl, SortableMode>("Mode", defaultValue: SortableMode.Sort);

    /// <summary>
    /// Gets the sortable mode for the specified <see cref="ItemsControl"/>.
    /// </summary>
    public static SortableMode GetMode(ItemsControl element) => element.GetValue(ModeProperty);

    /// <summary>
    /// Sets the sortable mode for the specified <see cref="ItemsControl"/>.
    /// </summary>
    public static void SetMode(ItemsControl element, SortableMode value) => element.SetValue(ModeProperty, value);

    /// <summary>
    /// Specifies the default transfer mode for cross-collection drops.
    /// Used to enable swap preview animation during drag.
    /// </summary>
    public static readonly AttachedProperty<SortableTransferMode> CrossCollectionTransferModeProperty =
        AvaloniaProperty.RegisterAttached<Sortable, ItemsControl, SortableTransferMode>("CrossCollectionTransferMode", defaultValue: SortableTransferMode.Move);

    /// <summary>
    /// Gets the cross-collection transfer mode for the specified <see cref="ItemsControl"/>.
    /// </summary>
    public static SortableTransferMode GetCrossCollectionTransferMode(ItemsControl element) => element.GetValue(CrossCollectionTransferModeProperty);

    /// <summary>
    /// Sets the cross-collection transfer mode for the specified <see cref="ItemsControl"/>.
    /// </summary>
    public static void SetCrossCollectionTransferMode(ItemsControl element, SortableTransferMode value) => element.SetValue(CrossCollectionTransferModeProperty, value);

    /// <summary>
    /// Enables same-collection sorting from an item interaction source.
    /// </summary>
    public static readonly AttachedProperty<bool> IsSortableProperty =
        AvaloniaProperty.RegisterAttached<Sortable, Control, bool>("IsSortable");

    /// <summary>
    /// Gets whether item-level sorting is enabled on the specified control.
    /// </summary>
    public static bool GetIsSortable(Control element) => element.GetValue(IsSortableProperty);

    /// <summary>
    /// Sets whether item-level sorting is enabled on the specified control.
    /// </summary>
    public static void SetIsSortable(Control element, bool value) => element.SetValue(IsSortableProperty, value);

    /// <summary>
    /// Enables item-level participation in cross-collection drop interactions.
    /// </summary>
    public static readonly AttachedProperty<bool> IsDroppableProperty =
        AvaloniaProperty.RegisterAttached<Sortable, Control, bool>("IsDroppable");

    /// <summary>
    /// Gets whether item-level dropping is enabled on the specified control.
    /// </summary>
    public static bool GetIsDroppable(Control element) => element.GetValue(IsDroppableProperty);

    /// <summary>
    /// Sets whether item-level dropping is enabled on the specified control.
    /// </summary>
    public static void SetIsDroppable(Control element, bool value) => element.SetValue(IsDroppableProperty, value);

    /// <summary>
    /// Marks a control inside an item template as a drag handle.
    /// When one or more handles are present in the item visual, drag can only start from those handles.
    /// </summary>
    public static readonly AttachedProperty<bool> IsDragHandleProperty =
        AvaloniaProperty.RegisterAttached<Sortable, Control, bool>("IsDragHandle");

    /// <summary>
    /// Gets whether the specified control is a drag handle.
    /// </summary>
    public static bool GetIsDragHandle(Control element) => element.GetValue(IsDragHandleProperty);

    /// <summary>
    /// Sets whether the specified control is a drag handle.
    /// </summary>
    public static void SetIsDragHandle(Control element, bool value) => element.SetValue(IsDragHandleProperty, value);

    /// <summary>
    /// Duration used for all sortable animations including:
    /// - Interactive drag preview animations (items shifting during drag)
    /// - Programmatic layout animations (collection changes)
    /// - Cross-collection travel animations
    /// </summary>
    public static readonly AttachedProperty<TimeSpan> AnimationDurationProperty =
        AvaloniaProperty.RegisterAttached<Sortable, ItemsControl, TimeSpan>(
            "AnimationDuration",
            defaultValue: DefaultAnimationDuration);

    /// <summary>
    /// Gets the animation duration for the specified <see cref="ItemsControl"/>.
    /// </summary>
    public static TimeSpan GetAnimationDuration(ItemsControl element)
    {
        var value = element.GetValue(AnimationDurationProperty);
        return value >= MinimumAnimationDuration ? value : DefaultAnimationDuration;
    }

    /// <summary>
    /// Sets the animation duration for the specified <see cref="ItemsControl"/>.
    /// </summary>
    public static void SetAnimationDuration(ItemsControl element, TimeSpan value)
    {
        element.SetValue(AnimationDurationProperty, value >= MinimumAnimationDuration ? value : DefaultAnimationDuration);
    }

    /// <summary>
    /// Allows specifying a custom DataTemplate for the drag visual.
    /// </summary>
    public static readonly AttachedProperty<DataTemplate?> DraggingTemplateProperty =
        AvaloniaProperty.RegisterAttached<Sortable, ItemsControl, DataTemplate?>("DraggingTemplate");

    /// <summary>
    /// Gets the custom dragging DataTemplate for the specified ItemsControl.
    /// </summary>
    public static DataTemplate? GetDraggingTemplate(ItemsControl element) => element.GetValue(DraggingTemplateProperty);

    /// <summary>
    /// Sets the custom dragging DataTemplate for the specified ItemsControl.
    /// </summary>
    public static void SetDraggingTemplate(ItemsControl element, DataTemplate? value) => element.SetValue(DraggingTemplateProperty, value);

    /// <summary>
    /// Specifies a custom template for the source ghost shown at the original item slot.
    /// Defaults to the faded original item container.
    /// </summary>
    public static readonly AttachedProperty<IDataTemplate?> SourceGhostTemplateProperty =
        AvaloniaProperty.RegisterAttached<Sortable, ItemsControl, IDataTemplate?>("SourceGhostTemplate");

    /// <summary>
    /// Gets the source ghost template for the specified ItemsControl.
    /// </summary>
    public static IDataTemplate? GetSourceGhostTemplate(ItemsControl element) => element.GetValue(SourceGhostTemplateProperty);

    /// <summary>
    /// Sets the source ghost template for the specified ItemsControl.
    /// </summary>
    public static void SetSourceGhostTemplate(ItemsControl element, IDataTemplate? value) => element.SetValue(SourceGhostTemplateProperty, value);

    /// <summary>
    /// Specifies a custom template for the destination ghost shown at the target insertion slot.
    /// Defaults to the target ItemsControl's item template.
    /// </summary>
    public static readonly AttachedProperty<IDataTemplate?> DestinationGhostTemplateProperty =
        AvaloniaProperty.RegisterAttached<Sortable, ItemsControl, IDataTemplate?>("DestinationGhostTemplate");

    /// <summary>
    /// Gets the destination ghost template for the specified ItemsControl.
    /// </summary>
    public static IDataTemplate? GetDestinationGhostTemplate(ItemsControl element) => element.GetValue(DestinationGhostTemplateProperty);

    /// <summary>
    /// Sets the destination ghost template for the specified ItemsControl.
    /// </summary>
    public static void SetDestinationGhostTemplate(ItemsControl element, IDataTemplate? value) => element.SetValue(DestinationGhostTemplateProperty, value);

    /// <summary>
    /// Controls whether the source ghost is rendered while dragging. Defaults to true.
    /// </summary>
    public static readonly AttachedProperty<bool> ShowSourceGhostProperty =
        AvaloniaProperty.RegisterAttached<Sortable, ItemsControl, bool>("ShowSourceGhost", defaultValue: true);

    /// <summary>
    /// Gets whether the source ghost is shown for the specified ItemsControl.
    /// </summary>
    public static bool GetShowSourceGhost(ItemsControl element) => element.GetValue(ShowSourceGhostProperty);

    /// <summary>
    /// Sets whether the source ghost is shown for the specified ItemsControl.
    /// </summary>
    public static void SetShowSourceGhost(ItemsControl element, bool value) => element.SetValue(ShowSourceGhostProperty, value);

    /// <summary>
    /// Controls whether the destination ghost is rendered while dragging. Defaults to true.
    /// </summary>
    public static readonly AttachedProperty<bool> ShowDestinationGhostProperty =
        AvaloniaProperty.RegisterAttached<Sortable, ItemsControl, bool>("ShowDestinationGhost", defaultValue: true);

    /// <summary>
    /// Gets whether the destination ghost is shown for the specified ItemsControl.
    /// </summary>
    public static bool GetShowDestinationGhost(ItemsControl element) => element.GetValue(ShowDestinationGhostProperty);

    /// <summary>
    /// Sets whether the destination ghost is shown for the specified ItemsControl.
    /// </summary>
    public static void SetShowDestinationGhost(ItemsControl element, bool value) => element.SetValue(ShowDestinationGhostProperty, value);

    /// <summary>
    /// Gets whether the specified ItemsControl owns the active drag.
    /// </summary>
    public static readonly AttachedProperty<bool> IsDragSourceProperty =
        AvaloniaProperty.RegisterAttached<Sortable, ItemsControl, bool>("IsDragSource", defaultValue: false);

    /// <summary>
    /// Gets whether the specified ItemsControl owns the active drag.
    /// </summary>
    public static bool GetIsDragSource(ItemsControl element) => element.GetValue(IsDragSourceProperty);

    private static void SetIsDragSource(ItemsControl? element, bool value)
    {
        if (element != null)
        {
            element.SetValue(IsDragSourceProperty, value);
        }
    }

    /// <summary>
    /// Enables auto-scrolling when dragging near the edges of a ScrollViewer.
    /// </summary>
    public static readonly AttachedProperty<bool> AutoScrollProperty =
        AvaloniaProperty.RegisterAttached<Sortable, ItemsControl, bool>("AutoScroll", defaultValue: false);

    /// <summary>
    /// Gets whether auto-scrolling is enabled for the specified <see cref="ItemsControl"/>.
    /// </summary>
    public static bool GetAutoScroll(ItemsControl element) => element.GetValue(AutoScrollProperty);

    /// <summary>
    /// Sets whether auto-scrolling is enabled for the specified <see cref="ItemsControl"/>.
    /// </summary>
    public static void SetAutoScroll(ItemsControl element, bool value) => element.SetValue(AutoScrollProperty, value);

    /// <summary>
    /// The threshold in pixels from the edge of the ScrollViewer to trigger auto-scrolling.
    /// </summary>
    public static readonly AttachedProperty<double> AutoScrollThresholdProperty =
        AvaloniaProperty.RegisterAttached<Sortable, ItemsControl, double>("AutoScrollThreshold", defaultValue: 40.0);

    /// <summary>
    /// Gets the auto-scroll threshold for the specified <see cref="ItemsControl"/>.
    /// </summary>
    public static double GetAutoScrollThreshold(ItemsControl element) => element.GetValue(AutoScrollThresholdProperty);

    /// <summary>
    /// Sets the auto-scroll threshold for the specified <see cref="ItemsControl"/>.
    /// </summary>
    public static void SetAutoScrollThreshold(ItemsControl element, double value) => element.SetValue(AutoScrollThresholdProperty, value);

    /// <summary>
    /// The maximum scrolling speed in pixels per second.
    /// </summary>
    public static readonly AttachedProperty<double> AutoScrollSpeedProperty =
        AvaloniaProperty.RegisterAttached<Sortable, ItemsControl, double>("AutoScrollSpeed", defaultValue: 600.0);

    /// <summary>
    /// Gets the auto-scroll speed for the specified <see cref="ItemsControl"/>.
    /// </summary>
    public static double GetAutoScrollSpeed(ItemsControl element) => element.GetValue(AutoScrollSpeedProperty);

    /// <summary>
    /// Sets the auto-scroll speed for the specified <see cref="ItemsControl"/>.
    /// </summary>
    public static void SetAutoScrollSpeed(ItemsControl element, double value) => element.SetValue(AutoScrollSpeedProperty, value);

    private const double PlaceholderOpacity = 0.5;
    private static readonly TimeSpan DefaultAnimationDuration = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan MinimumAnimationDuration = TimeSpan.FromMilliseconds(1);
    private const int ProgrammaticPairingWindowMs = 750;

    // Tracks Sortable-enabled ItemsControls so programmatic ItemsSource changes can be animated.
    // Weak keys ensure detached/discarded views (e.g. tab switching) do not leak through static state.
    private static readonly WeakControlSet TrackedItemsControls = new();
    private static readonly ConditionalWeakTable<ItemsControl, NotifyCollectionChangedEventHandler> CollectionHandlers = new();
    private static readonly ConditionalWeakTable<ItemsControl, INotifyCollectionChanged> ObservedCollections = new();
    private static readonly ConditionalWeakTable<ItemsControl, Dictionary<object, Rect>> LastStableBounds = new();
    private static readonly List<ProgrammaticRemovalSnapshot> PendingProgrammaticRemovals = new();

    // STATE
    private static bool _isPressed;
    private static IPointer? _activePointer; // Pointer that owns the current drag (multi-touch guard)
    private static bool _isDragging;
    private static bool _outsideDroppableAndSortableBounds;
    private static Control? _draggedElement;
    private static Point _dragStartPoint;
    private static Canvas? _overlayCanvas; // Canvas for drag preview
    private static Border? _dragProxy; // Content inside the overlay
    private static ContentPresenter? _sameCollectionPlaceholder;
    private static ContentPresenter? _crossCollectionPlaceholder; // Uses target ItemTemplate for cross-collection preview
    private static ContentPresenter? _sourceGhost; // Custom source ghost overlay when SourceGhostTemplate is set
    private static RenderTargetBitmap? _dragProxyBitmap; // Snapshot used by the drag proxy
    private static Point _dragProxyOffset; // Offset from pointer to proxy top-left
    private static DispatcherTimer? _autoScrollTimer;
    private static Point _lastPointerPositionInTopLevel;
    private static DateTime _lastAutoScrollTime;

    // PROXY PREVIEW STATE
    private static int _originalIndex;
    private static int _originalSourceIndex; // Track the original index in source collection before cross-collection drag
    private static int _currentIndex;

    private static readonly List<Rect> SlotBounds = new();
    private static readonly List<Control> LogicalChildren = new();
    private static readonly List<int> RealizedIndices = new();
    private static TopLevel? _dragTopLevel;
    private static Size _dragElementSize;
    private static ItemsControl? _activePointerOwner;
    private static readonly List<ItemsControl> DragClearingSubscriptions = new();

    private static object? _draggedData;
    private static ItemsControl? _currentItemsControl;
    private static ItemsControl? _originalItemsControl; // Track the original ItemsControl to detect returns
    private static bool _endDragInProgress;
    private static IList? _sourceCollection;
    private static IList? _targetCollection;
    private static string? _sourceGroup;
    private static Panel? _currentPanel;
    private static bool _isSortableOnly; // True if source is IsSortable-enabled (allows same-collection sort)

    private static TimeSpan GetAnimationDurationSpan(ItemsControl? itemsControl)
    {
        if (itemsControl == null)
            return DefaultAnimationDuration;
        var value = itemsControl.GetValue(AnimationDurationProperty);
        return value >= MinimumAnimationDuration ? value : DefaultAnimationDuration;
    }

    static Sortable()
    {
        SortableProperty.Changed.AddClassHandler<ItemsControl>(HandleSortableChanged);
        DroppableProperty.Changed.AddClassHandler<ItemsControl>(HandleDroppableChanged);
        IsSortableProperty.Changed.AddClassHandler<Control>(HandleIsSortableChanged);
        IsDroppableProperty.Changed.AddClassHandler<Control>(HandleIsDroppableChanged);
        SourceGhostTemplateProperty.Changed.AddClassHandler<ItemsControl>(HandleGhostPropertyChanged);
        DestinationGhostTemplateProperty.Changed.AddClassHandler<ItemsControl>(HandleGhostPropertyChanged);
        ShowSourceGhostProperty.Changed.AddClassHandler<ItemsControl>(HandleGhostPropertyChanged);
        ShowDestinationGhostProperty.Changed.AddClassHandler<ItemsControl>(HandleGhostPropertyChanged);
    }
}
