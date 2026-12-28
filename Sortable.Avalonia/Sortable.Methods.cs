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
using System.Linq;
using System.Windows.Input;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Sortable.Avalonia.Internal;

namespace Sortable.Avalonia;

public partial class Sortable
{
    // Stores/restores target panel min-size while cross-collection preview transforms are active.
    private static Panel? _previewReservePanel;
    private static double _previewReserveOriginalMinWidth;
    private static double _previewReserveOriginalMinHeight;
    private static bool _previewReserveApplied;

    private static void HandleSortableChanged(ItemsControl itemsControl, AvaloniaPropertyChangedEventArgs e)
    {
        // Ensure hit testing even if user forgets to set a background
        itemsControl.Background ??= new SolidColorBrush(Colors.Transparent);
        UpdateProgrammaticAnimationTracking(itemsControl);
    }

    private static void HandleDroppableChanged(ItemsControl itemsControl, AvaloniaPropertyChangedEventArgs e)
    {
        UpdateProgrammaticAnimationTracking(itemsControl);
    }

    private static void HandleGhostPropertyChanged(ItemsControl itemsControl, AvaloniaPropertyChangedEventArgs e)
    {
        if (!_isDragging)
        {
            return;
        }

        if (ReferenceEquals(itemsControl, _currentItemsControl))
        {
            if (ReferenceEquals(_sourceCollection, _targetCollection))
            {
                UpdateSameCollectionPlaceholder();
            }
            else
            {
                UpdateCrossCollectionPlaceholder();
            }
        }

        if (ReferenceEquals(itemsControl, _originalItemsControl))
        {
            UpdateSourceGhost();
        }
    }

    private static void UpdateProgrammaticAnimationTracking(ItemsControl itemsControl)
    {
        if (ShouldTrackProgrammaticAnimations(itemsControl))
        {
            SortableEventHandlerHelper.AttachProgrammaticAnimationTracking(
                itemsControl,
                TrackedItemsControls,
                RefreshCollectionSubscription,
                QueueStableBoundsWarmup,
                OnTrackedItemsControlPropertyChanged,
                OnTrackedItemsControlAttached,
                OnTrackedItemsControlDetached,
                OnTrackedItemsControlLayoutUpdated);
        }
        else
        {
            SortableEventHandlerHelper.DetachProgrammaticAnimationTracking(
                itemsControl,
                TrackedItemsControls,
                ObservedCollections,
                CollectionHandlers,
                LastStableBounds,
                PendingProgrammaticRemovals,
                OnTrackedItemsControlPropertyChanged,
                OnTrackedItemsControlAttached,
                OnTrackedItemsControlDetached,
                OnTrackedItemsControlLayoutUpdated);
        }
    }

    private static bool ShouldTrackProgrammaticAnimations(ItemsControl itemsControl) =>
        GetSortable(itemsControl) || GetDroppable(itemsControl);


    private static void OnTrackedItemsControlAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is not ItemsControl itemsControl)
        {
            return;
        }

        if (!ShouldTrackProgrammaticAnimations(itemsControl))
        {
            return;
        }

        RefreshCollectionSubscription(itemsControl);
        QueueStableBoundsWarmup(itemsControl);
    }

    private static void OnTrackedItemsControlDetached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is not ItemsControl itemsControl)
        {
            return;
        }

        // Keep tracking so tab content that gets detached/re-attached resumes automatically,
        // but release everything that would root a discarded view
        ReleaseCollectionSubscription(itemsControl);
        LastStableBounds.Remove(itemsControl);
        PendingProgrammaticRemovals.RemoveAll(snapshot => ReferenceEquals(snapshot.SourceItemsControl, itemsControl));

        if (!ShouldTrackProgrammaticAnimations(itemsControl))
        {
            // Helper will fully detach the visual-tree handlers.
            SortableEventHandlerHelper.DetachProgrammaticAnimationTracking(
                itemsControl,
                TrackedItemsControls,
                ObservedCollections,
                CollectionHandlers,
                LastStableBounds,
                PendingProgrammaticRemovals,
                OnTrackedItemsControlPropertyChanged,
                OnTrackedItemsControlAttached,
                OnTrackedItemsControlDetached,
                OnTrackedItemsControlLayoutUpdated);
        }
    }

    private static void OnTrackedItemsControlLayoutUpdated(object? sender, EventArgs e)
    {
        if (sender is not ItemsControl itemsControl)
        {
            return;
        }

        if (_isDragging || !TrackedItemsControls.Contains(itemsControl) || !itemsControl.IsAttachedToVisualTree())
        {
            return;
        }

        var currentBounds = CaptureItemBounds(itemsControl);
        if (currentBounds.Count > 0)
        {
            LastStableBounds.AddOrUpdate(itemsControl, currentBounds);
        }
    }

    private static void OnTrackedItemsControlPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (sender is not ItemsControl itemsControl)
        {
            return;
        }

        if (e.Property == ItemsControl.ItemsSourceProperty)
        {
            RefreshCollectionSubscription(itemsControl);
            QueueStableBoundsWarmup(itemsControl);
        }
    }

    private static void QueueStableBoundsWarmup(ItemsControl itemsControl)
    {
        Dispatcher.UIThread.Post(
            () => Dispatcher.UIThread.Post(
                () => RefreshStableBoundsSnapshot(itemsControl),
                DispatcherPriority.Render),
            DispatcherPriority.Loaded);
    }

    private static void RefreshCollectionSubscription(ItemsControl itemsControl)
    {
        ReleaseCollectionSubscription(itemsControl);

        if (itemsControl.ItemsSource is not INotifyCollectionChanged observableCollection)
        {
            return;
        }

        NotifyCollectionChangedEventHandler handler = (_, args) =>
            OnTrackedCollectionChanged(itemsControl, args);

        observableCollection.CollectionChanged += handler;
        ObservedCollections.AddOrUpdate(itemsControl, observableCollection);
        CollectionHandlers.AddOrUpdate(itemsControl, handler);
    }

    private static void ReleaseCollectionSubscription(ItemsControl itemsControl)
    {
        if (ObservedCollections.TryGetValue(itemsControl, out var existingCollection) &&
            CollectionHandlers.TryGetValue(itemsControl, out var existingHandler))
        {
            existingCollection.CollectionChanged -= existingHandler;
        }

        ObservedCollections.Remove(itemsControl);
        CollectionHandlers.Remove(itemsControl);
    }

    private static void OnTrackedCollectionChanged(ItemsControl itemsControl, NotifyCollectionChangedEventArgs args)
    {
        // Drag previews already animate with dedicated logic; avoid mixing both systems.
        if (_isDragging)
        {
            return;
        }

        if (!ShouldTrackProgrammaticAnimations(itemsControl))
        {
            return;
        }

        switch (args.Action)
        {
            case NotifyCollectionChangedAction.Remove:
                CaptureProgrammaticRemovalSnapshot(itemsControl, args);
                QueueProgrammaticLayoutAnimation(itemsControl);
                break;
            case NotifyCollectionChangedAction.Add:
                QueueProgrammaticLayoutAnimation(itemsControl);
                QueueProgrammaticCrossCollectionAnimations(itemsControl, args);
                break;
            case NotifyCollectionChangedAction.Move:
            case NotifyCollectionChangedAction.Reset:
                QueueProgrammaticLayoutAnimation(itemsControl);
                break;
        }
    }

    private static void CaptureProgrammaticRemovalSnapshot(ItemsControl itemsControl, NotifyCollectionChangedEventArgs args)
    {
        if (args.OldItems == null || args.OldItems.Count == 0)
        {
            return;
        }

        if (!LastStableBounds.TryGetValue(itemsControl, out var beforeBounds) || beforeBounds.Count == 0)
        {
            return;
        }

        var group = GetGroupFromItemsControl(itemsControl);

        foreach (var removed in args.OldItems)
        {
            if (removed == null || !beforeBounds.TryGetValue(removed, out var sourceBounds))
            {
                continue;
            }

            PendingProgrammaticRemovals.RemoveAll(snapshot => ReferenceEquals(snapshot.Item, removed));
            PendingProgrammaticRemovals.Add(new ProgrammaticRemovalSnapshot
            {
                Item = removed,
                SourceItemsControl = itemsControl,
                SourceBounds = sourceBounds,
                Group = group,
                CapturedAtUtc = DateTime.UtcNow
            });
        }

        CleanupStaleProgrammaticRemovals();
    }

    private static void QueueProgrammaticCrossCollectionAnimations(ItemsControl targetItemsControl, NotifyCollectionChangedEventArgs args)
    {
        if (args.NewItems == null || args.NewItems.Count == 0)
        {
            return;
        }

        CleanupStaleProgrammaticRemovals();

        foreach (var added in args.NewItems)
        {
            if (added == null)
            {
                continue;
            }

            var match = PendingProgrammaticRemovals.FirstOrDefault(
                snapshot =>
                    ReferenceEquals(snapshot.Item, added) &&
                    !ReferenceEquals(snapshot.SourceItemsControl, targetItemsControl) &&
                    IsMatchingGroup(snapshot.Group, GetGroupFromItemsControl(targetItemsControl)));

            if (match == null)
            {
                continue;
            }

            PendingProgrammaticRemovals.Remove(match);
            QueueCrossCollectionTravelAnimation(match, targetItemsControl, added);
        }
    }

    private static bool IsMatchingGroup(string? sourceGroup, string? targetGroup)
    {
        if (string.IsNullOrWhiteSpace(sourceGroup) || string.IsNullOrWhiteSpace(targetGroup))
        {
            return false;
        }

        return string.Equals(sourceGroup, targetGroup, StringComparison.Ordinal);
    }

    private static void CleanupStaleProgrammaticRemovals()
    {
        var now = DateTime.UtcNow;
        PendingProgrammaticRemovals.RemoveAll(
            snapshot => (now - snapshot.CapturedAtUtc).TotalMilliseconds > ProgrammaticPairingWindowMs);
    }

    private static void QueueCrossCollectionTravelAnimation(
        ProgrammaticRemovalSnapshot snapshot,
        ItemsControl targetItemsControl,
        object item)
    {
        Dispatcher.UIThread.Post(
            () => Dispatcher.UIThread.Post(
                () => AnimateProgrammaticCrossCollectionTravel(snapshot, targetItemsControl, item),
                DispatcherPriority.Render),
            DispatcherPriority.Loaded);
    }

    private static void AnimateProgrammaticCrossCollectionTravel(
        ProgrammaticRemovalSnapshot snapshot,
        ItemsControl targetItemsControl,
        object item)
    {
        if (_isDragging)
        {
            return;
        }

        var travelDuration = GetAnimationDurationSpan(targetItemsControl) > TimeSpan.Zero
            ? GetAnimationDurationSpan(targetItemsControl)
            : GetAnimationDurationSpan(snapshot.SourceItemsControl);

        var topLevel = TopLevel.GetTopLevel(targetItemsControl) ?? TopLevel.GetTopLevel(snapshot.SourceItemsControl);
        if (topLevel == null)
        {
            return;
        }

        if (FindItemContainer(targetItemsControl, item) is not { } targetPresenter)
        {
            return;
        }

        var sourceOrigin = snapshot.SourceItemsControl.TranslatePoint(new Point(0, 0), topLevel);
        var targetOrigin = targetItemsControl.TranslatePoint(new Point(0, 0), topLevel);
        if (!sourceOrigin.HasValue || !targetOrigin.HasValue)
        {
            return;
        }

        var sourceRect = new Rect(sourceOrigin.Value + snapshot.SourceBounds.Position, snapshot.SourceBounds.Size);
        var targetRect = new Rect(targetOrigin.Value + targetPresenter.Bounds.Position, targetPresenter.Bounds.Size);

        var overlayLayer = OverlayLayer.GetOverlayLayer(topLevel);
        if (overlayLayer == null)
        {
            return;
        }

        var overlay = new Canvas { IsHitTestVisible = false };
        overlayLayer.Children.Add(overlay);

        var ghost = new Border
        {
            Width = Math.Max(1d, targetRect.Width),
            Height = Math.Max(1d, targetRect.Height),
            Background = CreateProgrammaticGhostBrush(targetPresenter, topLevel, out var bitmap),
            Opacity = 0.95,
            IsHitTestVisible = false
        };

        Canvas.SetLeft(ghost, SnapToDevicePixels(sourceRect.X, topLevel.RenderScaling));
        Canvas.SetTop(ghost, SnapToDevicePixels(sourceRect.Y, topLevel.RenderScaling));
        overlay.Children.Add(ghost);

        targetPresenter.Opacity = 0;
        targetPresenter.Transitions = null;

        ghost.Transitions = new Transitions
        {
            new DoubleTransition
            {
                Property = Canvas.LeftProperty,
                Duration = travelDuration,
                Easing = new CubicEaseOut()
            },
            new DoubleTransition
            {
                Property = Canvas.TopProperty,
                Duration = travelDuration,
                Easing = new CubicEaseOut()
            },
            new DoubleTransition
            {
                Property = Visual.OpacityProperty,
                Duration = travelDuration,
                Easing = new CubicEaseOut()
            }
        };

        Canvas.SetLeft(ghost, SnapToDevicePixels(targetRect.X, topLevel.RenderScaling));
        Canvas.SetTop(ghost, SnapToDevicePixels(targetRect.Y, topLevel.RenderScaling));
        ghost.Opacity = 0.15;

        Dispatcher.UIThread.Post(
            () =>
            {
                targetPresenter.Transitions = new Transitions
                {
                    new DoubleTransition
                    {
                        Property = Visual.OpacityProperty,
                        Duration = TimeSpan.FromMilliseconds(travelDuration.TotalMilliseconds * 0.46),
                        Easing = new CubicEaseOut()
                    }
                };
                targetPresenter.Opacity = 1;
            },
            DispatcherPriority.Render);

        DispatcherTimer.RunOnce(
            () =>
            {
                overlayLayer.Children.Remove(overlay);
                bitmap?.Dispose();
            },
            travelDuration + TimeSpan.FromMilliseconds(40));
    }

    private static IBrush CreateProgrammaticGhostBrush(Control previewVisual, TopLevel topLevel, out RenderTargetBitmap? bitmap)
    {
        bitmap = null;

        try
        {
            var scale = topLevel.RenderScaling;
            var pixelWidth = Math.Max(1, (int)Math.Ceiling(previewVisual.Bounds.Width * scale));
            var pixelHeight = Math.Max(1, (int)Math.Ceiling(previewVisual.Bounds.Height * scale));
            var dpi = new Vector(96 * scale, 96 * scale);

            bitmap = new RenderTargetBitmap(new PixelSize(pixelWidth, pixelHeight), dpi);
            bitmap.Render(previewVisual);

            return new ImageBrush(bitmap)
            {
                Stretch = Stretch.None,
                AlignmentX = AlignmentX.Left,
                AlignmentY = AlignmentY.Top
            };
        }
        catch
        {
            return new VisualBrush(previewVisual);
        }
    }

    private static Control? FindItemContainer(ItemsControl itemsControl, object item)
    {
        return itemsControl.ItemsPanelRoot?.Children
            .OfType<Control>()
            .FirstOrDefault(child => itemsControl.IndexFromContainer(child) != -1 && ReferenceEquals(child.DataContext, item));
    }

    private static void QueueProgrammaticLayoutAnimation(ItemsControl itemsControl)
    {
        if (!LastStableBounds.TryGetValue(itemsControl, out var beforeBounds) || beforeBounds.Count == 0)
        {
            Dispatcher.UIThread.Post(() => RefreshStableBoundsSnapshot(itemsControl), DispatcherPriority.Loaded);
            return;
        }

        var frozenBefore = new Dictionary<object, Rect>(beforeBounds);

        Dispatcher.UIThread.Post(
            () => Dispatcher.UIThread.Post(
                () => AnimateProgrammaticCollectionChange(itemsControl, frozenBefore),
                DispatcherPriority.Render),
            DispatcherPriority.Loaded);
    }

    private static void AnimateProgrammaticCollectionChange(ItemsControl itemsControl, IReadOnlyDictionary<object, Rect> beforeBounds)
    {
        if (_isDragging)
        {
            return;
        }

        var panel = itemsControl.ItemsPanelRoot;
        if (panel == null)
        {
            return;
        }

        var animationDuration = GetAnimationDurationSpan(itemsControl);
        var nowBounds = CaptureItemBounds(itemsControl);

        foreach (var child in panel.Children.OfType<Control>())
        {
            if (itemsControl.IndexFromContainer(child) == -1) continue;
            var item = child.DataContext;
            if (item == null)
            {
                continue;
            }

            if (!beforeBounds.TryGetValue(item, out var previous) || !nowBounds.TryGetValue(item, out var current))
            {
                continue;
            }

            var shiftX = previous.X - current.X;
            var shiftY = previous.Y - current.Y;
            if (Math.Abs(shiftX) < 0.5 && Math.Abs(shiftY) < 0.5)
            {
                continue;
            }

            // FLIP: paint the inverted transform first, then animate back to identity.
            child.Transitions = null;
            child.RenderTransform = TransformOperations.Parse($"translateX({shiftX.ToString(System.Globalization.CultureInfo.InvariantCulture)}px) translateY({shiftY.ToString(System.Globalization.CultureInfo.InvariantCulture)}px)");

            Dispatcher.UIThread.Post(
                () =>
                {
                    child.Transitions = new Transitions
                    {
                        new TransformOperationsTransition
                        {
                            Property = Visual.RenderTransformProperty,
                            Duration = animationDuration,
                            Easing = new CubicEaseOut()
                        }
                    };

                    child.RenderTransform = TransformOperations.Parse("none");
                },
                DispatcherPriority.Render);
        }

        LastStableBounds.AddOrUpdate(itemsControl, nowBounds);
    }

    private static void RefreshStableBoundsSnapshot(ItemsControl itemsControl)
    {
        if (!TrackedItemsControls.Contains(itemsControl))
        {
            return;
        }

        LastStableBounds.AddOrUpdate(itemsControl, CaptureItemBounds(itemsControl));
    }

    private static Dictionary<object, Rect> CaptureItemBounds(ItemsControl itemsControl)
    {
        var result = new Dictionary<object, Rect>();
        var panel = itemsControl.ItemsPanelRoot;
        if (panel == null)
        {
            return result;
        }

        foreach (var child in panel.Children.OfType<Control>())
        {
            if (itemsControl.IndexFromContainer(child) != -1 && child.DataContext != null)
            {
                result[child.DataContext] = child.Bounds;
            }
        }

        return result;
    }

    private static void HandleIsSortableChanged(Control control, AvaloniaPropertyChangedEventArgs e)
    {
        UpdateEventHandlersForSortableOrDroppable(control);
    }

    private static void HandleIsDroppableChanged(Control control, AvaloniaPropertyChangedEventArgs e)
    {
        UpdateEventHandlersForSortableOrDroppable(control);
    }

    private static void UpdateEventHandlersForSortableOrDroppable(Control control)
    {
        // Attach handlers if either IsSortable or IsDroppable is true
        if (GetIsSortable(control) || GetIsDroppable(control))
        {
            AttachEventHandlers(control);
        }
        else
        {
            DetachEventHandlers(control);
        }
    }

    private static void AttachEventHandlers(Control control)
    {
        // Both IsSortable and IsDroppable changes can fire this; keep subscription idempotent so
        // dual-mode controls don't process every pointer event twice.
        control.PointerPressed -= OnPointerPressed;
        control.PointerMoved -= OnPointerMoved;
        control.PointerReleased -= OnPointerReleased;
        control.PointerCaptureLost -= OnPointerCaptureLost;

        control.PointerPressed += OnPointerPressed;
        control.PointerMoved += OnPointerMoved;
        control.PointerReleased += OnPointerReleased;
        control.PointerCaptureLost += OnPointerCaptureLost;
    }

    private static void DetachEventHandlers(Control control)
    {
        control.PointerPressed -= OnPointerPressed;
        control.PointerMoved -= OnPointerMoved;
        control.PointerReleased -= OnPointerReleased;
        control.PointerCaptureLost -= OnPointerCaptureLost;

        // Detaching the drag surface mid-drag would otherwise leave _isPressed set forever,
        // because the release/capture-lost handlers are gone and new presses are ignored.
        if (ReferenceEquals(_draggedElement, control))
        {
            EndDrag();
        }
    }

    private static void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control control) return;

        // Only one pointer owns a drag at a time; extra fingers must not reset or end it.
        // Also keep an extra finger from starting a page gesture (e.g. a back-swipe) mid-drag.
        if (_isPressed)
        {
            e.PreventGestureRecognition();
            return;
        }

        // Only respond to primary button (left mouse button or touch)
        var properties = e.GetCurrentPoint(control).Properties;
        if (!properties.IsLeftButtonPressed && e.Pointer.Type != PointerType.Touch)
        {
            return;
        }

        var itemsControl = FindSortableItemsControl(control);
        if (itemsControl == null) return;

        var container = FindItemContainer(itemsControl, control);
        var panel = container?.FindAncestorOfType<Panel>() ?? itemsControl.ItemsPanelRoot;
        if (panel == null || container == null) return;

        var containerIndex = itemsControl.IndexFromContainer(container);
        if (containerIndex < 0) return;

        if (!CanStartDragFromPointerOrigin(control, e))
        {
            return;
        }

        // Check if this item or itemsControl is marked as sortable (same-collection sort enabled)
        _isSortableOnly = GetIsSortable(control) || GetSortable(itemsControl);

        _isPressed = true;
        _isDragging = false;
        _draggedElement = control;
        _dragStartPoint = e.GetPosition(panel);
        _currentItemsControl = itemsControl;
        _originalItemsControl = itemsControl; // Store the original
        _sourceCollection = itemsControl.ItemsSource as IList;
        _targetCollection = _sourceCollection;
        _sourceGroup = GetGroup(itemsControl); // Get group from ItemsControl
        _dragTopLevel = TopLevel.GetTopLevel(control);
        _dragElementSize = container.Bounds.Size;

        CacheLayoutSlots(panel, container, itemsControl);

        if (itemsControl is SelectingItemsControl selectingItemsControl && _originalIndex >= 0)
        {
            selectingItemsControl.SelectedIndex = _originalIndex;
        }

        e.PreventGestureRecognition();
        _activePointer = e.Pointer;
        AttachActivePointerHandlers(itemsControl);
        SubscribeContainerClearing(itemsControl);
        e.Pointer.Capture(itemsControl);
        e.Handled = true;
    }

    private static void AttachActivePointerHandlers(ItemsControl itemsControl)
    {
        itemsControl.PointerMoved -= OnPointerMoved;
        itemsControl.PointerReleased -= OnPointerReleased;
        itemsControl.PointerCaptureLost -= OnPointerCaptureLost;
        itemsControl.PointerMoved += OnPointerMoved;
        itemsControl.PointerReleased += OnPointerReleased;
        itemsControl.PointerCaptureLost += OnPointerCaptureLost;
        _activePointerOwner = itemsControl;
    }

    private static void DetachActivePointerHandlers()
    {
        var owner = _activePointerOwner;
        _activePointerOwner = null;
        if (owner == null)
        {
            return;
        }

        owner.PointerMoved -= OnPointerMoved;
        owner.PointerReleased -= OnPointerReleased;
        owner.PointerCaptureLost -= OnPointerCaptureLost;
    }

    private static void SubscribeContainerClearing(ItemsControl itemsControl)
    {
        if (DragClearingSubscriptions.Contains(itemsControl))
        {
            return;
        }

        itemsControl.ContainerClearing += OnActiveContainerClearing;
        DragClearingSubscriptions.Add(itemsControl);
    }

    private static void OnActiveContainerClearing(object? sender, ContainerClearingEventArgs e)
    {
        if (!_isPressed)
        {
            return;
        }

        if (e.Container is Control container)
        {
            DetachPreviewVisuals(container);
            if (_draggedElement != null &&
                (ReferenceEquals(container, _draggedElement) ||
                 container.GetVisualDescendants().OfType<Control>().Any(c => ReferenceEquals(c, _draggedElement))))
            {
                DetachPreviewVisuals(_draggedElement);
            }
        }
    }

    private static void DetachPreviewVisuals(Control control)
    {
        control.Transitions = null;
        control.RenderTransform = TransformOperations.Parse("none");
        control.Opacity = 1.0;
        control.ZIndex = 0;
    }

    private static void UnsubscribeContainerClearing()
    {
        foreach (var itemsControl in DragClearingSubscriptions)
        {
            itemsControl.ContainerClearing -= OnActiveContainerClearing;
        }
        DragClearingSubscriptions.Clear();
    }

    private static bool CanStartDragFromPointerOrigin(Control dragRoot, PointerPressedEventArgs e)
    {
        if (e.Source is not Control sourceControl)
        {
            return true;
        }

        // If a handle exists in this item, drag can start only from that handle subtree.
        if (HasDragHandle(dragRoot))
        {
            return sourceControl.IsPointerFromDragHandle(dragRoot, GetIsDragHandle);
        }

        // Otherwise, keep embedded controls clickable and focusable.
        return !sourceControl.IsInteractiveOrigin(dragRoot);
    }

    private static bool HasDragHandle(Control dragRoot)
    {
        if (GetIsDragHandle(dragRoot))
        {
            return true;
        }

        return dragRoot.GetVisualDescendants()
            .OfType<Control>()
            .Any(GetIsDragHandle);
    }

    // ...existing code...

    private static void CacheLayoutSlots(Panel panel, Control container, ItemsControl itemsControl)
    {
        RefreshRealizedSlots(itemsControl);

        _originalIndex = itemsControl.IndexFromContainer(container);
        _originalSourceIndex = _originalIndex;
        _currentIndex = _originalIndex;
        _currentPanel = panel;
        _draggedData = GetDraggedData(container, itemsControl);
    }

    private static void RefreshRealizedSlots(ItemsControl? itemsControl)
    {
        LogicalChildren.Clear();
        SlotBounds.Clear();
        RealizedIndices.Clear();

        if (itemsControl?.ItemsPanelRoot is not Panel panel)
        {
            return;
        }

        var entries = new List<(int Index, Control Control)>();
        foreach (var child in panel.Children)
        {
            if (child is Control control)
            {
                var index = itemsControl.IndexFromContainer(control);
                if (index >= 0)
                {
                    entries.Add((index, control));
                }
            }
        }

        entries.Sort((a, b) => a.Index.CompareTo(b.Index));

        foreach (var entry in entries)
        {
            RealizedIndices.Add(entry.Index);
            LogicalChildren.Add(entry.Control);
            SlotBounds.Add(entry.Control.Bounds);
        }
    }

    private static int GetItemCount(ItemsControl? itemsControl)
    {
        if (itemsControl != null)
        {
            return itemsControl.ItemCount;
        }

        return _currentItemsControl?.ItemCount ?? _sourceCollection?.Count ?? 0;
    }

    private static int GetRealizedPosition(int itemIndex)
    {
        for (var i = 0; i < RealizedIndices.Count; i++)
        {
            if (RealizedIndices[i] == itemIndex)
            {
                return i;
            }
        }

        return -1;
    }

    private static bool TryGetSlotForItemIndex(int itemIndex, out Rect bounds)
    {
        var position = GetRealizedPosition(itemIndex);
        if (position >= 0)
        {
            bounds = SlotBounds[position];
            return true;
        }

        bounds = default;
        return false;
    }

    private static int RealizedPositionToInsertionIndex(int realizedPosition)
    {
        if (realizedPosition < RealizedIndices.Count)
        {
            return RealizedIndices[realizedPosition];
        }

        return RealizedIndices.Count > 0 ? RealizedIndices[^1] + 1 : 0;
    }

    private static object? GetDraggedData(Control container, ItemsControl itemsControl)
    {
        if (_originalIndex >= 0 && itemsControl.ItemsSource is IList list && _originalIndex < list.Count)
        {
            return list[_originalIndex];
        }

        return container.DataContext;
    }

    private static void CreateDragOverlay(Control previewVisual, TopLevel topLevel, Point pointerPosition)
    {
        // Check for custom dragging template
        var draggingTemplate = _currentItemsControl != null ? Sortable.GetDraggingTemplate(_currentItemsControl) : null;
        if (draggingTemplate != null && _draggedData != null)
        {
            var presenter = new ContentPresenter
            {
                Content = _draggedData,
                ContentTemplate = draggingTemplate,
                Width = previewVisual.Bounds.Width,
                Height = previewVisual.Bounds.Height,
                Opacity = 1.0,
                IsHitTestVisible = false
            };
            _dragProxy = new Border
            {
                Width = presenter.Width,
                Height = presenter.Height,
                Child = presenter,
                Background = null,
                Opacity = 1.0,
                IsHitTestVisible = false
            };
        }
        else
        {
            var previewBrush = CreateDragPreviewBrush(previewVisual, topLevel);
            _dragProxy = new Border
            {
                Width = previewVisual.Bounds.Width,
                Height = previewVisual.Bounds.Height,
                Background = previewBrush,
                Opacity = 1.0,
                IsHitTestVisible = false
            };
            RenderOptions.SetBitmapInterpolationMode(_dragProxy, BitmapInterpolationMode.HighQuality);
        }

        _overlayCanvas = new Canvas
        {
            Background = null,
            IsHitTestVisible = false
        };
        _overlayCanvas.Children.Add(_dragProxy);

        var previewPositionInTopLevel = previewVisual.TranslatePoint(new Point(0, 0), topLevel);
        if (previewPositionInTopLevel.HasValue)
        {
            _dragProxyOffset = previewPositionInTopLevel.Value - pointerPosition;
        }
        else
        {
            _dragProxyOffset = new Point(0, 0);
        }

        var initialLeft = SnapToDevicePixels(pointerPosition.X + _dragProxyOffset.X, topLevel.RenderScaling);
        var initialTop = SnapToDevicePixels(pointerPosition.Y + _dragProxyOffset.Y, topLevel.RenderScaling);
        Canvas.SetLeft(_dragProxy, initialLeft);
        Canvas.SetTop(_dragProxy, initialTop);

        var overlayLayer = OverlayLayer.GetOverlayLayer(topLevel);
        overlayLayer?.Children.Add(_overlayCanvas);
    }

    private static IBrush CreateDragPreviewBrush(Control previewVisual, TopLevel topLevel)
    {
        try
        {
            var scale = topLevel.RenderScaling;
            var pixelWidth = Math.Max(1, (int)Math.Ceiling(previewVisual.Bounds.Width * scale));
            var pixelHeight = Math.Max(1, (int)Math.Ceiling(previewVisual.Bounds.Height * scale));
            var dpi = new Vector(96 * scale, 96 * scale);

            _dragProxyBitmap = new RenderTargetBitmap(new PixelSize(pixelWidth, pixelHeight), dpi);
            _dragProxyBitmap.Render(previewVisual);

            return new ImageBrush(_dragProxyBitmap)
            {
                Stretch = Stretch.None,
                AlignmentX = AlignmentX.Left,
                AlignmentY = AlignmentY.Top
            };
        }
        catch
        {
            return new VisualBrush(previewVisual);
        }
    }

    private static double SnapToDevicePixels(double value, double renderScaling)
    {
        if (renderScaling <= 0)
        {
            return value;
        }

        return Math.Round(value * renderScaling) / renderScaling;
    }

    private static Point GetPosition(PointerEventArgs? e, Visual visual, TopLevel topLevel)
    {
        if (e != null)
        {
            return e.GetPosition(visual);
        }
        return topLevel.TranslatePoint(_lastPointerPositionInTopLevel, visual) ?? new Point(0, 0);
    }

    private static void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_isPressed || _draggedElement == null) return;

        // Ignore moves from other fingers while this drag is active.
        if (_activePointer != null && !ReferenceEquals(e.Pointer, _activePointer)) return;

        // Capture loss resets Pointer.IsGestureRecognitionSkipped, so re-assert it on every move.
        // Without this an ancestor gesture recognizer (e.g. NavigationPage's back-swipe) can
        // capture the pointer mid-drag and the control stops receiving PointerMoved.
        e.PreventGestureRecognition();

        var topLevel = _dragTopLevel ?? TopLevel.GetTopLevel(_draggedElement);
        if (topLevel == null) return;
        _dragTopLevel = topLevel;

        var currentTopLevelPos = e.GetPosition(topLevel);
        _lastPointerPositionInTopLevel = currentTopLevelPos;

        if (!_isDragging)
        {
            var container = _currentItemsControl != null ? FindItemContainer(_currentItemsControl, _draggedElement) : null;
            var panel = container?.FindAncestorOfType<Panel>() ?? _currentPanel ?? _currentItemsControl?.ItemsPanelRoot;
            if (panel == null) return;

            var currentPanelPos = e.GetPosition(panel);
            var distance = Point.Distance(currentPanelPos, _dragStartPoint);
            if (distance > 5)
            {
                _isDragging = true;
                SetIsDragSource(_originalItemsControl, true);

                // Create drag overlay
                CreateDragOverlay(_draggedElement, topLevel, currentTopLevelPos);

                // Start AutoScroll timer
                StartAutoScrollTimer();

                // Set opacity
                _draggedElement.Opacity = PlaceholderOpacity;
            }
            else
            {
                return;
            }
        }

        e.Handled = true;

        ProcessPointerPosition(e);
    }

    private static void ProcessPointerPosition(PointerEventArgs? e)
    {
        if (!_isDragging || _draggedElement == null) return;

        TrackHoveredItemsControl(e);

        // Update drag proxy position in TopLevel coordinates
        var topLevel = _dragTopLevel ?? TopLevel.GetTopLevel(_draggedElement);
        if (topLevel != null && _dragProxy != null)
        {
            var left = SnapToDevicePixels(_lastPointerPositionInTopLevel.X + _dragProxyOffset.X, topLevel.RenderScaling);
            var top = SnapToDevicePixels(_lastPointerPositionInTopLevel.Y + _dragProxyOffset.Y, topLevel.RenderScaling);
            Canvas.SetLeft(_dragProxy, left);
            Canvas.SetTop(_dragProxy, top);
        }

        // Check if hovering over a different sortable ItemsControl in the same group
        var hoveredItemsControl = FindHoveredItemsControl(e);
        if (hoveredItemsControl != null)
        {
            SwitchToNewItemsControl(hoveredItemsControl, e);
            return;
        }

        var activePanel = _currentItemsControl?.ItemsPanelRoot;
        if (activePanel == null)
        {
            return;
        }

        _currentPanel = activePanel;
        RefreshRealizedSlots(_currentItemsControl);

        var itemCount = GetItemCount(_currentItemsControl);
        bool isCrossCollection = !ReferenceEquals(_sourceCollection, _targetCollection);

        // Handle empty collections or temporarily unrealized content.
        if (LogicalChildren.Count == 0)
        {
            if (itemCount == 0)
            {
                _currentIndex = 0;
                UpdateCrossCollectionPlaceholder();
            }
            UpdateSourceGhost();
            return;
        }

        int hoverIndex;

        if (isCrossCollection)
        {
            // For cross-collection hovers, use pointer position in the active target panel.
            if (topLevel != null)
            {
                var currentPosition = GetPosition(e, activePanel, topLevel);
                hoverIndex = FindClosestSlot(currentPosition, includeTerminalSlot: true);
                hoverIndex = Math.Clamp(hoverIndex, 0, itemCount);

                if (hoverIndex != _currentIndex)
                {
                    _currentIndex = hoverIndex;
                    UpdatePreviewLayout();
                }
            }
        }
        else
        {
            // Same collection - only allow reordering if IsSortable is enabled
            if (!_isSortableOnly)
            {
                // Not sortable, don't show preview
                HideSameCollectionPlaceholder();
                HideCrossCollectionPlaceholder();
                return;
            }

            // Continue with normal drag within original ItemsControl.
            if (topLevel != null)
            {
                // SlotBounds are expressed in ItemsPanelRoot coordinates, so the
                // drag proxy must be translated into that exact same coordinate system.
                // A container can contain nested template panels whose coordinates
                // are unrelated to SlotBounds.
                var draggedCenter = GetDragProxyCenter(activePanel, topLevel);
                // Same-collection operations target a final item slot (0..Count-1),
                // not an insertion gap (0..Count). Gap semantics make a card move
                // one place too far as soon as its center crosses the target midpoint.
                hoverIndex = FindClosestSlot(draggedCenter, includeTerminalSlot: false);
                hoverIndex = Math.Clamp(hoverIndex, 0, Math.Max(0, itemCount - 1));

                if (hoverIndex != _currentIndex)
                {
                    _currentIndex = hoverIndex;
                    UpdatePreviewLayout();
                }
            }
        }

        if (isCrossCollection)
        {
            HideSameCollectionPlaceholder();
            UpdateCrossCollectionPlaceholder();
        }
        else
        {
            HideCrossCollectionPlaceholder();
            UpdateSameCollectionPlaceholder();
        }

        UpdateSourceGhost();
    }

    private static Point GetDragProxyCenter(Visual relativeTo, TopLevel topLevel)
    {
        var proxyWidth = _dragProxy is { Width: > 0 } ? _dragProxy.Width : _draggedElement?.Bounds.Width ?? 0d;
        var proxyHeight = _dragProxy is { Height: > 0 } ? _dragProxy.Height : _draggedElement?.Bounds.Height ?? 0d;
        var proxyCenterInTopLevel = new Point(
            _lastPointerPositionInTopLevel.X + _dragProxyOffset.X + proxyWidth / 2,
            _lastPointerPositionInTopLevel.Y + _dragProxyOffset.Y + proxyHeight / 2);

        return topLevel.TranslatePoint(proxyCenterInTopLevel, relativeTo) ??
               GetPosition(null, relativeTo, topLevel);
    }

    private static bool IsValidCrossCollectionTarget(ItemsControl itemsControl)
    {
        if (itemsControl == _originalItemsControl) return true;
        if (!GetDroppable(itemsControl)) return false;

        var targetGroup = GetGroupFromItemsControl(itemsControl);
        return !string.IsNullOrEmpty(_sourceGroup) && targetGroup == _sourceGroup;
    }

    private static void TrackHoveredItemsControl(PointerEventArgs? e)
    {
        var topLevel = _dragTopLevel ?? TopLevel.GetTopLevel(_draggedElement);
        if (topLevel == null) return;

        var position = e != null ? e.GetPosition(topLevel) : _lastPointerPositionInTopLevel;

        var hoveredElements = topLevel.GetVisualsAt(position);
        if (hoveredElements != null)
        {
            foreach (var t in hoveredElements)
            {
                var itemsControl = t is ItemsControl ic ? ic : t.FindAncestorOfType<ItemsControl>();
                if (itemsControl != null)
                {
                    if (IsValidCrossCollectionTarget(itemsControl))
                    {
                        _outsideDroppableAndSortableBounds = false;
                        return;
                    }
                }
            }
        }

        // Fallback: check visual tree bounds in case hit testing misses empty or non-hit-testable controls
        foreach (var desc in topLevel.GetVisualDescendants())
        {
            if (desc is ItemsControl itemsControl)
            {
                if (!IsValidCrossCollectionTarget(itemsControl)) continue;

                var referenceVisual = (Visual)itemsControl;
                var boundsToCheck = itemsControl.Bounds;

                if ((boundsToCheck.Height == 0 || boundsToCheck.Width == 0) && itemsControl.Parent is Visual parent)
                {
                    referenceVisual = parent;
                    boundsToCheck = parent.Bounds;
                }

                var visualPosition = referenceVisual.TranslatePoint(new Point(0, 0), topLevel);
                if (!visualPosition.HasValue) continue;

                var bounds = new Rect(visualPosition.Value, new Size(boundsToCheck.Width, boundsToCheck.Height));
                if (bounds.Contains(position))
                {
                    _outsideDroppableAndSortableBounds = false;
                    return;
                }
            }
        }

        _outsideDroppableAndSortableBounds = true;
    }

    private static ItemsControl? FindHoveredItemsControl(PointerEventArgs? e)
    {
        var topLevel = _dragTopLevel ?? TopLevel.GetTopLevel(_draggedElement);
        if (topLevel == null) return null;

        var position = e != null ? e.GetPosition(topLevel) : _lastPointerPositionInTopLevel;
        var hoveredElements = topLevel.GetVisualsAt(position);
        if (hoveredElements == null) return null;

        // First pass: look for sortable ItemsControl directly
        foreach (var element in hoveredElements)
        {
            if (element is ItemsControl itemsControl && CanAcceptDragTarget(itemsControl))
            {
                return itemsControl;
            }
        }

        // Second pass: look for sortable ancestor ItemsControl
        foreach (var element in hoveredElements)
        {
            var ancestorItemsControl = FindSortableItemsControl(element);
            if (ancestorItemsControl != null && CanAcceptDragTarget(ancestorItemsControl))
            {
                return ancestorItemsControl;
            }
        }

        // Third pass: Check sortable ItemsControls in the tree for bounds intersection.
        // This helps with empty ItemsControls that might not be in hit test results.
        foreach (var desc in topLevel.GetVisualDescendants())
        {
            if (desc is ItemsControl itemsControl)
            {
                if (!CanAcceptDragTarget(itemsControl)) continue;

            var referenceVisual = (Visual)itemsControl;
            var boundsToCheck = itemsControl.Bounds;

            // For empty lists, use parent container bounds so drop target stays hittable.
            if ((boundsToCheck.Height == 0 || boundsToCheck.Width == 0) && itemsControl.Parent is Visual parent)
            {
                referenceVisual = parent;
                boundsToCheck = parent.Bounds;
            }

            var visualPosition = referenceVisual.TranslatePoint(new Point(0, 0), topLevel);
            if (!visualPosition.HasValue) continue;

            var bounds = new Rect(visualPosition.Value, new Size(boundsToCheck.Width, boundsToCheck.Height));
            if (bounds.Contains(position))
            {
                return itemsControl;
            }
            }
        }

        return null;
    }

    private static string? GetGroupFromItemsControl(ItemsControl itemsControl)
    {
        var group = GetGroup(itemsControl);
        return string.IsNullOrWhiteSpace(group) ? null : group;
    }

    private static ItemsControl? FindSortableItemsControl(Visual? start)
    {
        var current = start;
        while (current != null)
        {
            if (current is ItemsControl itemsControl && (GetSortable(itemsControl) || GetDroppable(itemsControl)))
            {
                return itemsControl;
            }

            current = current.GetVisualParent();
        }

        return null;
    }

    private static Control? FindItemContainer(ItemsControl itemsControl, Visual? child)
    {
        var current = child;
        while (current != null && current != itemsControl)
        {
            if (current is Control control && itemsControl.IndexFromContainer(control) != -1)
            {
                return control;
            }
            current = current.GetVisualParent();
        }
        return null;
    }

    private static bool CanAcceptDragTarget(ItemsControl itemsControl)
    {
        if (itemsControl == _currentItemsControl) return false;
        // For cross-collection drop, target must have Droppable enabled
        if (!GetDroppable(itemsControl)) return false;

        var targetGroup = GetGroupFromItemsControl(itemsControl);
        return !string.IsNullOrEmpty(_sourceGroup) && targetGroup == _sourceGroup;
    }

    private static void SwitchToNewItemsControl(ItemsControl newItemsControl, PointerEventArgs? e)
    {
        if (!CanAcceptDragTarget(newItemsControl)) return;

        var newPanel = newItemsControl.ItemsPanelRoot;
        if (newPanel == null) return;

        ClearCrossCollectionPanelReserve();

        // Clear old transforms
        foreach (var child in LogicalChildren)
        {
            child.Transitions = null;
            child.RenderTransform = TransformOperations.Parse("none");
            child.Opacity = 1.0;
            child.ZIndex = 0;
        }

        HideSameCollectionPlaceholder();

        _currentItemsControl = newItemsControl;
        _targetCollection = newItemsControl.ItemsSource as IList;
        _currentPanel = newPanel;

        // Check if we're returning to the original ItemsControl
        bool returningToOriginal = newItemsControl == _originalItemsControl;

        // If returning to original, restore the original index (same-collection mode)
        if (returningToOriginal)
        {
            _originalIndex = _originalSourceIndex;
        }
        else
        {
            // Mark as cross-collection
            _originalIndex = -1;
        }

        // Rebuild layout cache for new target
        RefreshRealizedSlots(newItemsControl);
        SubscribeContainerClearing(newItemsControl);

        var itemCount = GetItemCount(newItemsControl);

        // Handle empty target collection
        if (LogicalChildren.Count == 0 || SlotBounds.Count == 0)
        {
            _currentIndex = 0;
            UpdateSourceGhost();
            return;
        }

        // Find hover position in new control
        var topLevel = _dragTopLevel ?? TopLevel.GetTopLevel(_draggedElement);
        if (topLevel == null) return;
        var position = GetPosition(e, newPanel, topLevel);
        var isCrossCollectionTarget = !ReferenceEquals(_sourceCollection, _targetCollection);
        int hoverIndex = FindClosestSlot(position, includeTerminalSlot: isCrossCollectionTarget);

        var maxIndex = isCrossCollectionTarget ? itemCount : Math.Max(0, itemCount - 1);
        _currentIndex = Math.Clamp(hoverIndex, 0, maxIndex);

        // Update preview layout
        UpdatePreviewLayout();

        if (!ReferenceEquals(_sourceCollection, _targetCollection))
        {
            UpdateCrossCollectionPlaceholder();
        }
        else
        {
            HideCrossCollectionPlaceholder();
            UpdateSameCollectionPlaceholder();
        }

        UpdateSourceGhost();
    }

    private static void UpdateSourceGhost()
    {
        var originalControl = _originalItemsControl;
        if (originalControl == null || _draggedElement == null || _overlayCanvas == null)
        {
            HideSourceGhost();
            return;
        }

        var container = FindItemContainer(originalControl, _draggedElement);
        if (container == null)
        {
            HideSourceGhost();
            return;
        }

        var showGhost = GetShowSourceGhost(originalControl);
        if (!showGhost)
        {
            HideSourceGhost();
            container.Opacity = 0.0;
            return;
        }

        var template = GetSourceGhostTemplate(originalControl);
        var isSameCollectionSort = IsSameCollectionSortPreview() &&
                                   ReferenceEquals(originalControl, _currentItemsControl);

        if (template == null || isSameCollectionSort)
        {
            HideSourceGhost();
            if (!isSameCollectionSort)
            {
                container.Opacity = PlaceholderOpacity;
            }
            return;
        }

        var topLevel = _dragTopLevel ?? TopLevel.GetTopLevel(_draggedElement);
        if (topLevel == null)
        {
            HideSourceGhost();
            return;
        }

        var origin = container.TranslatePoint(new Point(0, 0), topLevel);
        if (!origin.HasValue)
        {
            HideSourceGhost();
            return;
        }

        if (_sourceGhost == null)
        {
            _sourceGhost = new ContentPresenter
            {
                Opacity = 1.0,
                IsHitTestVisible = false
            };
            _overlayCanvas.Children.Insert(0, _sourceGhost);
        }

        _sourceGhost.Content = _draggedData;
        _sourceGhost.ContentTemplate = template;
        _sourceGhost.Width = Math.Max(1d, container.Bounds.Width);
        _sourceGhost.Height = Math.Max(1d, container.Bounds.Height);
        Canvas.SetLeft(_sourceGhost, SnapToDevicePixels(origin.Value.X, topLevel.RenderScaling));
        Canvas.SetTop(_sourceGhost, SnapToDevicePixels(origin.Value.Y, topLevel.RenderScaling));
        container.Opacity = 0.0;
    }

    private static void HideSourceGhost()
    {
        if (_sourceGhost == null)
        {
            return;
        }

        _overlayCanvas?.Children.Remove(_sourceGhost);
        _sourceGhost = null;
    }

    private static void StartAutoScrollTimer()
    {
        _lastAutoScrollTime = DateTime.UtcNow;
        if (_autoScrollTimer == null)
        {
            _autoScrollTimer = new DispatcherTimer(DispatcherPriority.Normal)
            {
                Interval = TimeSpan.FromMilliseconds(20) // ~50 FPS
            };
            _autoScrollTimer.Tick += AutoScrollTimer_Tick;
        }
        _autoScrollTimer.Start();
    }

    private static void StopAutoScrollTimer()
    {
        _autoScrollTimer?.Stop();
    }

    private static ScrollViewer? FindScrollViewerAncestor(Visual? start, bool vertical)
    {
        var current = start;
        while (current != null)
        {
            if (current is ScrollViewer scrollViewer)
            {
                if (vertical && scrollViewer.Extent.Height > scrollViewer.Viewport.Height)
                {
                    return scrollViewer;
                }
                if (!vertical && scrollViewer.Extent.Width > scrollViewer.Viewport.Width)
                {
                    return scrollViewer;
                }
            }
            current = current.GetVisualParent();
        }
        return null;
    }

    private static void AutoScrollTimer_Tick(object? sender, EventArgs e)
    {
        if (!_isDragging || _draggedElement == null)
        {
            StopAutoScrollTimer();
            return;
        }

        var topLevel = _dragTopLevel ?? TopLevel.GetTopLevel(_draggedElement);
        if (topLevel == null) return;

        var itemsControl = _currentItemsControl;
        if (itemsControl == null) return;

        if (!GetAutoScroll(itemsControl)) return;

        var threshold = GetAutoScrollThreshold(itemsControl);
        var maxSpeed = GetAutoScrollSpeed(itemsControl);

        double scrollX = 0;
        double scrollY = 0;
        ScrollViewer? verticalScrollViewer = null;
        ScrollViewer? horizontalScrollViewer = null;

        var scrollStart = (Visual?)itemsControl.ItemsPanelRoot ?? itemsControl;

        // Find vertical ScrollViewer
        var vScrollViewer = FindScrollViewerAncestor(scrollStart, vertical: true);
        if (vScrollViewer != null)
        {
            var posInV = topLevel.TranslatePoint(_lastPointerPositionInTopLevel, vScrollViewer);
            if (posInV.HasValue)
            {
                var pos = posInV.Value;
                if (pos.Y >= -threshold && pos.Y <= threshold)
                {
                    double ratio = (threshold - Math.Max(-threshold, pos.Y)) / threshold;
                    ratio = Math.Clamp(ratio, 0.0, 1.0);
                    scrollY = -maxSpeed * ratio;
                    verticalScrollViewer = vScrollViewer;
                }
                else if (pos.Y >= vScrollViewer.Bounds.Height - threshold && pos.Y <= vScrollViewer.Bounds.Height + threshold)
                {
                    double ratio = (Math.Min(vScrollViewer.Bounds.Height + threshold, pos.Y) - (vScrollViewer.Bounds.Height - threshold)) / threshold;
                    ratio = Math.Clamp(ratio, 0.0, 1.0);
                    scrollY = maxSpeed * ratio;
                    verticalScrollViewer = vScrollViewer;
                }
            }
        }

        // Find horizontal ScrollViewer
        var hScrollViewer = FindScrollViewerAncestor(scrollStart, vertical: false);
        if (hScrollViewer != null)
        {
            var posInH = topLevel.TranslatePoint(_lastPointerPositionInTopLevel, hScrollViewer);
            if (posInH.HasValue)
            {
                var pos = posInH.Value;
                if (pos.X >= -threshold && pos.X <= threshold)
                {
                    double ratio = (threshold - Math.Max(-threshold, pos.X)) / threshold;
                    ratio = Math.Clamp(ratio, 0.0, 1.0);
                    scrollX = -maxSpeed * ratio;
                    horizontalScrollViewer = hScrollViewer;
                }
                else if (pos.X >= hScrollViewer.Bounds.Width - threshold && pos.X <= hScrollViewer.Bounds.Width + threshold)
                {
                    double ratio = (Math.Min(hScrollViewer.Bounds.Width + threshold, pos.X) - (hScrollViewer.Bounds.Width - threshold)) / threshold;
                    ratio = Math.Clamp(ratio, 0.0, 1.0);
                    scrollX = maxSpeed * ratio;
                    horizontalScrollViewer = hScrollViewer;
                }
            }
        }

        var now = DateTime.UtcNow;
        double elapsedSeconds = (now - _lastAutoScrollTime).TotalSeconds;
        _lastAutoScrollTime = now;

        bool scrolled = false;

        if (verticalScrollViewer != null && Math.Abs(scrollY) > 0.01)
        {
            var currentOffset = verticalScrollViewer.Offset;
            var newY = Math.Clamp(currentOffset.Y + scrollY * elapsedSeconds, 0, Math.Max(0, verticalScrollViewer.Extent.Height - verticalScrollViewer.Viewport.Height));
            if (newY != currentOffset.Y)
            {
                verticalScrollViewer.Offset = new Vector(currentOffset.X, newY);
                scrolled = true;
            }
        }

        if (horizontalScrollViewer != null && Math.Abs(scrollX) > 0.01)
        {
            var currentOffset = horizontalScrollViewer.Offset;
            var newX = Math.Clamp(currentOffset.X + scrollX * elapsedSeconds, 0, Math.Max(0, horizontalScrollViewer.Extent.Width - horizontalScrollViewer.Viewport.Width));
            if (newX != currentOffset.X)
            {
                var yVal = (verticalScrollViewer == horizontalScrollViewer && scrolled) ? horizontalScrollViewer.Offset.Y : currentOffset.Y;
                horizontalScrollViewer.Offset = new Vector(newX, yVal);
                scrolled = true;
            }
        }

        if (scrolled)
        {
            // Trigger preview layout refresh since content moved under the pointer.
            // Call synchronously so the layout updates immediately in the current frame to prevent jitter.
            ProcessPointerPosition(null);

            // Virtualizing panels realize containers on the next layout pass; refresh again once it runs.
            Dispatcher.UIThread.Post(() =>
            {
                if (_isDragging)
                {
                    ProcessPointerPosition(null);
                }
            }, DispatcherPriority.Background);
        }
        else
        {
            _lastAutoScrollTime = now;
        }
    }

    private static Point GetBoundsCenter(Rect bounds) =>
        new(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);

    private static int FindClosestSlot(Point center, bool includeTerminalSlot)
    {
        if (SlotBounds.Count == 0)
        {
            return _currentIndex >= 0 ? _currentIndex : 0;
        }

        if (!includeTerminalSlot)
        {
            return FindClosestExistingSlot(center);
        }

        var panelLayout = DetectPanelLayout();

        if (panelLayout == PanelLayoutType.VerticalStack)
        {
            return FindInsertionIndexByAxis(center, useVerticalAxis: true);
        }

        if (panelLayout == PanelLayoutType.HorizontalStack)
        {
            return FindInsertionIndexByAxis(center, useVerticalAxis: false);
        }

        return FindInsertionIndexByFlowLines(center);
    }

    private static int FindClosestExistingSlot(Point center)
    {
        int closestIndex = _currentIndex >= 0 ? _currentIndex : RealizedIndices[0];
        double minDistance = double.MaxValue;

        for (int i = 0; i < SlotBounds.Count; i++)
        {
            var slotCenter = GetBoundsCenter(SlotBounds[i]);
            var dx = center.X - slotCenter.X;
            var dy = center.Y - slotCenter.Y;
            var distance = (dx * dx) + (dy * dy);

            if (distance < minDistance)
            {
                minDistance = distance;
                closestIndex = RealizedIndices[i];
            }
        }

        return closestIndex;
    }

    private static int FindInsertionIndexByAxis(Point position, bool useVerticalAxis)
    {
        for (int i = 0; i < SlotBounds.Count; i++)
        {
            var slot = SlotBounds[i];
            var midpoint = useVerticalAxis
                ? slot.Y + (slot.Height / 2)
                : slot.X + (slot.Width / 2);
            var coordinate = useVerticalAxis ? position.Y : position.X;

            if (coordinate < midpoint)
            {
                return RealizedIndices[i];
            }
        }

        // Pointer is past the last realized midpoint, so preview right after it.
        return RealizedPositionToInsertionIndex(SlotBounds.Count);
    }

    private readonly struct FlowLine
    {
        public FlowLine(int startIndex, int endIndex, double crossStart, double crossEnd)
        {
            StartIndex = startIndex;
            EndIndex = endIndex;
            CrossStart = crossStart;
            CrossEnd = crossEnd;
        }

        public int StartIndex { get; }
        public int EndIndex { get; }
        public double CrossStart { get; }
        public double CrossEnd { get; }
    }

    private static int FindInsertionIndexByFlowLines(Point position)
    {
        var horizontalFlow = IsHorizontalFlowLayout();
        var lines = BuildFlowLines(horizontalFlow);
        if (lines.Count == 0)
        {
            return 0;
        }

        var pointerCross = horizontalFlow ? position.Y : position.X;
        var closestLineIndex = 0;
        var closestLineDistance = double.MaxValue;

        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var distance = pointerCross < line.CrossStart
                ? line.CrossStart - pointerCross
                : pointerCross > line.CrossEnd
                    ? pointerCross - line.CrossEnd
                    : 0d;

            if (distance < closestLineDistance)
            {
                closestLineDistance = distance;
                closestLineIndex = i;
            }
        }

        var closestLine = lines[closestLineIndex];

        // Positions before the first line or after the last line are unambiguous,
        // regardless of their primary-axis coordinate.
        if (closestLineIndex == 0 && pointerCross < closestLine.CrossStart)
        {
            return RealizedPositionToInsertionIndex(closestLine.StartIndex);
        }

        if (closestLineIndex == lines.Count - 1 && pointerCross > closestLine.CrossEnd)
        {
            return RealizedPositionToInsertionIndex(closestLine.EndIndex);
        }

        var pointerPrimary = horizontalFlow ? position.X : position.Y;
        var firstCenter = GetPrimaryCenter(SlotBounds[closestLine.StartIndex], horizontalFlow);
        var lastCenter = GetPrimaryCenter(SlotBounds[closestLine.EndIndex - 1], horizontalFlow);
        var ascending = lastCenter >= firstCenter;

        for (var i = closestLine.StartIndex; i < closestLine.EndIndex; i++)
        {
            var midpoint = GetPrimaryCenter(SlotBounds[i], horizontalFlow);
            if ((ascending && pointerPrimary < midpoint) || (!ascending && pointerPrimary > midpoint))
            {
                return RealizedPositionToInsertionIndex(i);
            }
        }

        return RealizedPositionToInsertionIndex(closestLine.EndIndex);
    }

    private static List<FlowLine> BuildFlowLines(bool horizontalFlow)
    {
        var lines = new List<FlowLine>();
        if (SlotBounds.Count == 0)
        {
            return lines;
        }

        var lineStartIndex = 0;
        var lineCrossStart = GetCrossStart(SlotBounds[0], horizontalFlow);
        var lineCrossEnd = GetCrossEnd(SlotBounds[0], horizontalFlow);

        for (var i = 1; i < SlotBounds.Count; i++)
        {
            var slotCrossStart = GetCrossStart(SlotBounds[i], horizontalFlow);
            var slotCrossEnd = GetCrossEnd(SlotBounds[i], horizontalFlow);
            var overlapsCurrentLine = slotCrossStart < lineCrossEnd - 0.5 &&
                                      slotCrossEnd > lineCrossStart + 0.5;

            if (!overlapsCurrentLine)
            {
                lines.Add(new FlowLine(lineStartIndex, i, lineCrossStart, lineCrossEnd));
                lineStartIndex = i;
                lineCrossStart = slotCrossStart;
                lineCrossEnd = slotCrossEnd;
                continue;
            }

            lineCrossStart = Math.Min(lineCrossStart, slotCrossStart);
            lineCrossEnd = Math.Max(lineCrossEnd, slotCrossEnd);
        }

        lines.Add(new FlowLine(lineStartIndex, SlotBounds.Count, lineCrossStart, lineCrossEnd));
        return lines;
    }

    private static bool IsHorizontalFlowLayout()
    {
        if (_currentPanel is WrapPanel wrapPanel)
        {
            return wrapPanel.Orientation == global::Avalonia.Layout.Orientation.Horizontal;
        }

        // Multi-column panels used by the control are normally row-major.
        // Infer column-major layouts when the first two realized slots share a column.
        if (SlotBounds.Count >= 2)
        {
            var first = SlotBounds[0];
            var second = SlotBounds[1];
            var sameRow = Math.Abs(first.Y - second.Y) < 5;
            var sameColumn = Math.Abs(first.X - second.X) < 5;
            if (sameColumn && !sameRow)
            {
                return false;
            }
        }

        return true;
    }

    private static double GetPrimaryCenter(Rect bounds, bool horizontalFlow) =>
        horizontalFlow ? bounds.X + bounds.Width / 2 : bounds.Y + bounds.Height / 2;

    private static double GetCrossStart(Rect bounds, bool horizontalFlow) =>
        horizontalFlow ? bounds.Top : bounds.Left;

    private static double GetCrossEnd(Rect bounds, bool horizontalFlow) =>
        horizontalFlow ? bounds.Bottom : bounds.Right;

    private static void UpdatePreviewLayout()
    {
        var animationDuration = GetAnimationDurationSpan(_currentItemsControl);
        bool isCrossSwap = IsCrossCollectionSwapMode();
        bool isSameCollectionSort = IsSameCollectionSortPreview();
        var previewDuration = isSameCollectionSort && _currentPanel is WrapPanel
            ? TimeSpan.Zero
            : animationDuration;

        for (int r = 0; r < LogicalChildren.Count; r++)
        {
            var itemIndex = RealizedIndices[r];
            int previewIndex = MapItemIndexToPreviewSlot(itemIndex);
            ApplyPreviewTransform(LogicalChildren[r], itemIndex, previewIndex, previewDuration);

            // In cross-collection swap mode, dim the target item that will be swapped out
            if (isCrossSwap && itemIndex == _currentIndex)
            {
                LogicalChildren[r].Opacity = PlaceholderOpacity;
            }
            else if (isSameCollectionSort && itemIndex == _originalIndex && _originalIndex >= 0)
            {
                // WrapPanel siblings move immediately to fill this source slot;
                // the independent overlay renders the destination placeholder.
                LogicalChildren[r].Opacity = 0.0;
                LogicalChildren[r].ZIndex = 0;
            }
            else
            {
                // Restore full opacity for items not being swapped
                LogicalChildren[r].Opacity = 1.0;
                LogicalChildren[r].ZIndex = isSameCollectionSort ? 1 : 0;
            }
        }

        UpdateCrossCollectionPanelReserve();
    }

    private static bool IsSameCollectionSortPreview()
    {
        return ReferenceEquals(_sourceCollection, _targetCollection) &&
               _originalIndex >= 0 &&
               _currentItemsControl != null &&
               GetMode(_currentItemsControl) == SortableMode.Sort;
    }

    private static int MapItemIndexToPreviewSlot(int index)
    {
        // Ensure we have valid bounds
        if (index < 0 || index >= GetItemCount(_currentItemsControl)) return index;

        // Cross-collection drag
        if (_originalIndex < 0)
        {
            // Check if we're in cross-collection swap mode
            if (IsCrossCollectionSwapMode())
            {
                // In cross-collection swap: only the target item at _currentIndex is affected
                // It should stay in place visually (will be hidden by reduced opacity)
                // No items shift - we're doing a direct exchange
                return index;
            }
            
            // Cross-collection move/copy: existing target items at/after insertion shift down
            return index >= _currentIndex ? index + 1 : index;
        }

        // Same-collection operations
        var mode = _currentItemsControl != null ? GetMode(_currentItemsControl) : SortableMode.Sort;

        if (mode == SortableMode.Swap)
        {
            // Swap mode: only the dragged item and target item exchange positions
            if (index == _originalIndex)
            {
                // The dragged item goes to the target position
                return _currentIndex;
            }
            else if (index == _currentIndex)
            {
                // The target item goes to the original position
                return _originalIndex;
            }

            // All other items stay in place
            return index;
        }

        // Sort mode (default): the dragged item's translucent placeholder follows insertion slot.
        if (index == _originalIndex)
        {
            // Keep the real container faded in its layout slot. A separate overlay
            // displays the destination placeholder at _currentIndex.
            return index;
        }

        if (_originalIndex < _currentIndex)
        {
            // Dragging downward: items between original and insertion shift up.
            return (index > _originalIndex && index <= _currentIndex) ? index - 1 : index;
        }

        if (_originalIndex > _currentIndex)
        {
            // Dragging upward: items between insertion and original shift down.
            return (index >= _currentIndex && index < _originalIndex) ? index + 1 : index;
        }

        return index;
    }

    private static bool IsCrossCollectionSwapMode()
    {
        // Check if this is a cross-collection operation
        if (ReferenceEquals(_sourceCollection, _targetCollection))
        {
            return false;
        }

        if (_currentItemsControl == null)
        {
            return false;
        }

        // Check if the target ItemsControl has CrossCollectionTransferMode set to Swap
        var transferMode = GetCrossCollectionTransferMode(_currentItemsControl);
        return transferMode == SortableTransferMode.Swap;
    }

    private static void ApplyPreviewTransform(Control child, int currentItemIndex, int previewItemIndex,
        TimeSpan duration)
    {
        if (!TryGetSlotForItemIndex(currentItemIndex, out var currentSlot))
        {
            return;
        }

        Rect targetSlot;
        var itemCount = GetItemCount(_currentItemsControl);

        // Cross-collection insertion at the end targets the slot after the collection.
        if (previewItemIndex >= itemCount && previewItemIndex >= 0)
        {
            targetSlot = CalculateNextSlotPosition();
        }
        else if (previewItemIndex >= 0 && TryGetSlotForItemIndex(previewItemIndex, out var previewSlot))
        {
            targetSlot = previewSlot;
        }
        else
        {
            return;
        }

        var shiftX = targetSlot.X - currentSlot.X;
        var shiftY = targetSlot.Y - currentSlot.Y;

        if (duration <= TimeSpan.Zero)
        {
            child.Transitions = null;
            child.RenderTransform = TransformOperations.Parse($"translateX({shiftX.ToString(System.Globalization.CultureInfo.InvariantCulture)}px) translateY({shiftY.ToString(System.Globalization.CultureInfo.InvariantCulture)}px)");
            return;
        }

        child.Transitions = new Transitions
        {
            new TransformOperationsTransition
            {
                Property = Visual.RenderTransformProperty,
                Duration = duration,
                Easing = new CubicEaseOut()
            }
        };
        child.RenderTransform = TransformOperations.Parse($"translateX({shiftX.ToString(System.Globalization.CultureInfo.InvariantCulture)}px) translateY({shiftY.ToString(System.Globalization.CultureInfo.InvariantCulture)}px)");
    }

    private static Rect CalculateNextSlotPosition()
    {
        if (SlotBounds.Count == 0)
        {
            var width = _dragElementSize.Width > 0 ? _dragElementSize.Width : _draggedElement?.Bounds.Width ?? 120;
            var height = _dragElementSize.Height > 0 ? _dragElementSize.Height : _draggedElement?.Bounds.Height ?? 40;
            return new Rect(0, 0, Math.Max(1d, width), Math.Max(1d, height));
        }

        var lastSlot = SlotBounds[SlotBounds.Count - 1];

        // Detect panel layout type
        var panelLayout = DetectPanelLayout();

        switch (panelLayout)
        {
            case PanelLayoutType.VerticalStack:
                // Stack vertically - add below last item
                return new Rect(
                    lastSlot.X,
                    lastSlot.Y + lastSlot.Height + GetVerticalSpacing(),
                    lastSlot.Width,
                    lastSlot.Height
                );

            case PanelLayoutType.HorizontalStack:
                // Stack horizontally - add to right of last item
                return new Rect(
                    lastSlot.X + lastSlot.Width + GetHorizontalSpacing(),
                    lastSlot.Y,
                    lastSlot.Width,
                    lastSlot.Height
                );

            case PanelLayoutType.MultiColumn:
                // Multi-column grid layout
                return CalculateNextMultiColumnSlot(lastSlot);

            default:
                // Default to vertical stacking
                return new Rect(
                    lastSlot.X,
                    lastSlot.Y + lastSlot.Height + 8,
                    lastSlot.Width,
                    lastSlot.Height
                );
        }
    }

    private static Rect CalculateNextMultiColumnSlot(Rect lastSlot)
    {
        var horizontalFlow = IsHorizontalFlowLayout();
        var lines = BuildFlowLines(horizontalFlow);
        if (lines.Count == 0 || _currentPanel == null)
        {
            return lastSlot;
        }

        var itemSpacing = _currentPanel is WrapPanel wrapPanel
            ? Math.Max(0d, wrapPanel.ItemSpacing)
            : horizontalFlow ? GetHorizontalSpacing() : GetVerticalSpacing();
        var lineSpacing = _currentPanel is WrapPanel wrap
            ? Math.Max(0d, wrap.LineSpacing)
            : horizontalFlow ? GetVerticalSpacing() : GetHorizontalSpacing();
        var targetWidth = Math.Max(1d, _draggedElement?.Bounds.Width ?? lastSlot.Width);
        var targetHeight = Math.Max(1d, _draggedElement?.Bounds.Height ?? lastSlot.Height);
        var lastLine = lines[^1];

        if (horizontalFlow)
        {
            var candidateX = lastSlot.Right + itemSpacing;
            if (candidateX + targetWidth <= _currentPanel.Bounds.Width + 0.5)
            {
                return new Rect(candidateX, lastSlot.Y, targetWidth, targetHeight);
            }

            return new Rect(
                SlotBounds[0].X,
                lastLine.CrossEnd + lineSpacing,
                targetWidth,
                targetHeight);
        }

        var candidateY = lastSlot.Bottom + itemSpacing;
        if (candidateY + targetHeight <= _currentPanel.Bounds.Height + 0.5)
        {
            return new Rect(lastSlot.X, candidateY, targetWidth, targetHeight);
        }

        return new Rect(
            lastLine.CrossEnd + lineSpacing,
            SlotBounds[0].Y,
            targetWidth,
            targetHeight);
    }

    private enum PanelLayoutType
    {
        VerticalStack,
        HorizontalStack,
        MultiColumn
    }

    private static PanelLayoutType DetectPanelLayout()
    {
        if (_currentPanel == null)
        {
            return PanelLayoutType.VerticalStack;
        }

        // Check panel type first
        if (_currentPanel is VirtualizingStackPanel virtualizingStackPanel)
        {
            return virtualizingStackPanel.Orientation == global::Avalonia.Layout.Orientation.Horizontal
                ? PanelLayoutType.HorizontalStack
                : PanelLayoutType.VerticalStack;
        }

        if (_currentPanel is StackPanel stackPanel)
        {
            return stackPanel.Orientation == global::Avalonia.Layout.Orientation.Horizontal
                ? PanelLayoutType.HorizontalStack
                : PanelLayoutType.VerticalStack;
        }

        // A WrapPanel remains a two-dimensional flow even while it currently has
        // only one line. An incoming item can still create the next line.
        if (_currentPanel is WrapPanel)
        {
            return PanelLayoutType.MultiColumn;
        }

        if (SlotBounds.Count < 2)
        {
            return PanelLayoutType.VerticalStack;
        }

        // For other panel types, analyze the actual layout
        var firstSlot = SlotBounds[0];
        var secondSlot = SlotBounds[1];

        var sameRow = Math.Abs(firstSlot.Y - secondSlot.Y) < 5;
        var sameColumn = Math.Abs(firstSlot.X - secondSlot.X) < 5;

        if (sameRow && !sameColumn)
        {
            // Items are side-by-side
            // Check if there are multiple rows (multi-column grid)
            if (SlotBounds.Count > 2)
            {
                // Count items in first row
                var itemsInFirstRow = 1;
                for (int i = 1; i < SlotBounds.Count; i++)
                {
                    if (Math.Abs(SlotBounds[i].Y - firstSlot.Y) < 5)
                    {
                        itemsInFirstRow++;
                    }
                    else
                    {
                        break;
                    }
                }

                // If there are more items than fit in one row, it's a multi-column layout
                if (SlotBounds.Count > itemsInFirstRow)
                {
                    return PanelLayoutType.MultiColumn;
                }
            }

            return PanelLayoutType.HorizontalStack;
        }

        if (sameColumn && !sameRow)
        {
            // Items are stacked vertically
            return PanelLayoutType.VerticalStack;
        }

        // Default assumption
        return PanelLayoutType.VerticalStack;
    }

    private static double GetHorizontalSpacing()
    {
        if (_currentPanel == null || SlotBounds.Count < 2)
        {
            return 8; // Default spacing
        }

        // Try to detect horizontal spacing from actual layout
        var firstSlot = SlotBounds[0];

        // Find the next item in the same row
        for (int i = 1; i < SlotBounds.Count; i++)
        {
            var slot = SlotBounds[i];
            if (Math.Abs(slot.Y - firstSlot.Y) < 5) // Same row
            {
                var spacing = slot.X - (firstSlot.X + firstSlot.Width);
                return Math.Max(0d, spacing);
            }
        }

        return 8; // Default
    }

    private static double GetVerticalSpacing()
    {
        if (_currentPanel == null || SlotBounds.Count < 2)
        {
            return 8; // Default spacing
        }

        // Try to detect vertical spacing from actual layout
        var firstSlot = SlotBounds[0];

        // Find the next item in the same column
        for (int i = 1; i < SlotBounds.Count; i++)
        {
            var slot = SlotBounds[i];
            if (Math.Abs(slot.X - firstSlot.X) < 5) // Same column
            {
                var spacing = slot.Y - (firstSlot.Y + firstSlot.Height);
                return Math.Max(0d, spacing);
            }
        }

        return 8; // Default
    }

    private static void UpdateCrossCollectionPanelReserve()
    {
        if (ReferenceEquals(_sourceCollection, _targetCollection) || _currentPanel == null ||
            _currentPanel is VirtualizingPanel)
        {
            ClearCrossCollectionPanelReserve();
            return;
        }

        if (!_previewReserveApplied || !ReferenceEquals(_previewReservePanel, _currentPanel))
        {
            ClearCrossCollectionPanelReserve();
            _previewReservePanel = _currentPanel;
            _previewReserveOriginalMinWidth = _currentPanel.MinWidth;
            _previewReserveOriginalMinHeight = _currentPanel.MinHeight;
            _previewReserveApplied = true;
        }

        var requiredBounds = CalculateCrossCollectionPreviewBounds();
        var reservedMinWidth = Math.Max(_previewReserveOriginalMinWidth, Math.Ceiling(requiredBounds.Width));
        var reservedMinHeight = Math.Max(_previewReserveOriginalMinHeight, Math.Ceiling(requiredBounds.Height));

        if (Math.Abs(_previewReservePanel.MinWidth - reservedMinWidth) > 0.1 ||
            Math.Abs(_previewReservePanel.MinHeight - reservedMinHeight) > 0.1)
        {
            _previewReservePanel.MinWidth = reservedMinWidth;
            _previewReservePanel.MinHeight = reservedMinHeight;
            _previewReservePanel.InvalidateMeasure();
        }
    }

    private static Rect CalculateCrossCollectionPreviewBounds()
    {
        var maxRight = 0d;
        var maxBottom = 0d;

        for (int i = 0; i < SlotBounds.Count; i++)
        {
            var slot = SlotBounds[i];
            maxRight = Math.Max(maxRight, slot.Right);
            maxBottom = Math.Max(maxBottom, slot.Bottom);
        }

        for (int r = 0; r < LogicalChildren.Count; r++)
        {
            var itemIndex = RealizedIndices[r];
            int previewIndex = MapItemIndexToPreviewSlot(itemIndex);
            var previewSlot = ResolvePreviewSlotRect(previewIndex, itemIndex);
            maxRight = Math.Max(maxRight, previewSlot.Right);
            maxBottom = Math.Max(maxBottom, previewSlot.Bottom);
        }

        if (TryGetInsertionPreviewRect(out var insertionSlot))
        {
            maxRight = Math.Max(maxRight, insertionSlot.Right);
            maxBottom = Math.Max(maxBottom, insertionSlot.Bottom);
        }

        return new Rect(0, 0, Math.Max(1d, maxRight), Math.Max(1d, maxBottom));
    }

    private static Rect ResolvePreviewSlotRect(int previewSlotIndex, int fallbackSlotIndex)
    {
        var itemCount = GetItemCount(_currentItemsControl);
        if (previewSlotIndex >= itemCount)
        {
            return CalculateNextSlotPosition();
        }

        if (previewSlotIndex >= 0 && TryGetSlotForItemIndex(previewSlotIndex, out var previewSlot))
        {
            return previewSlot;
        }

        if (fallbackSlotIndex >= 0 && TryGetSlotForItemIndex(fallbackSlotIndex, out var fallbackSlot))
        {
            return fallbackSlot;
        }

        return CalculateNextSlotPosition();
    }

    private static void ClearCrossCollectionPanelReserve()
    {
        if (!_previewReserveApplied || _previewReservePanel == null)
        {
            return;
        }

        _previewReservePanel.MinWidth = _previewReserveOriginalMinWidth;
        _previewReservePanel.MinHeight = _previewReserveOriginalMinHeight;
        _previewReservePanel.InvalidateMeasure();

        _previewReservePanel = null;
        _previewReserveOriginalMinWidth = 0;
        _previewReserveOriginalMinHeight = 0;
        _previewReserveApplied = false;
    }

    private static void UpdateCrossCollectionPlaceholder()
    {
        if (ReferenceEquals(_sourceCollection, _targetCollection))
        {
            HideCrossCollectionPlaceholder();
            return;
        }

        UpdateCrossCollectionPanelReserve();

        if (_overlayCanvas == null || _draggedElement == null || _currentPanel == null)
        {
            return;
        }

        var topLevel = _dragTopLevel ?? TopLevel.GetTopLevel(_draggedElement);
        if (topLevel == null)
        {
            return;
        }

        var panelPosition = _currentPanel.TranslatePoint(new Point(0, 0), topLevel);
        if (!panelPosition.HasValue)
        {
            return;
        }

        if (_currentItemsControl != null && !GetShowDestinationGhost(_currentItemsControl))
        {
            RemoveCrossCollectionPlaceholder();
            return;
        }

        if (!TryGetInsertionPreviewRect(out var targetSlot))
        {
            RemoveCrossCollectionPlaceholder();
            return;
        }

        // Create placeholder for incoming item
        if (_crossCollectionPlaceholder == null)
        {
            _crossCollectionPlaceholder = new ContentPresenter
            {
                IsHitTestVisible = false
            };

            _overlayCanvas.Children.Insert(0, _crossCollectionPlaceholder);
        }

        // Keep template/content synced with the currently hovered target ItemsControl.
        var destinationTemplate = _currentItemsControl != null
            ? GetDestinationGhostTemplate(_currentItemsControl)
            : null;

        _crossCollectionPlaceholder.Opacity = destinationTemplate != null ? 1.0 : PlaceholderOpacity;
        _crossCollectionPlaceholder.Content = _draggedData;
        _crossCollectionPlaceholder.ContentTemplate = destinationTemplate ?? _currentItemsControl?.ItemTemplate;
        var overlayRect = new Rect(
            panelPosition.Value.X + targetSlot.X,
            panelPosition.Value.Y + targetSlot.Y,
            targetSlot.Width,
            targetSlot.Height);

        // Overlay is rendered at top-level, so clamp to the visible host viewport (ScrollViewer-aware).
        if (TryGetCrossCollectionViewportRect(topLevel) is { } viewportRect)
        {
            overlayRect = ClampRectToViewport(overlayRect, viewportRect);
        }

        _crossCollectionPlaceholder.Width = overlayRect.Width;
        _crossCollectionPlaceholder.Height = overlayRect.Height;

        var left = SnapToDevicePixels(overlayRect.X, topLevel.RenderScaling);
        var top = SnapToDevicePixels(overlayRect.Y, topLevel.RenderScaling);
        Canvas.SetLeft(_crossCollectionPlaceholder, left);
        Canvas.SetTop(_crossCollectionPlaceholder, top);
    }

    private static void UpdateSameCollectionPlaceholder()
    {
        if (!IsSameCollectionSortPreview() ||
            _overlayCanvas == null ||
            _draggedElement == null ||
            _currentPanel == null ||
            _currentIndex < 0)
        {
            HideSameCollectionPlaceholder();
            return;
        }

        var topLevel = _dragTopLevel ?? TopLevel.GetTopLevel(_draggedElement);
        if (topLevel == null)
        {
            HideSameCollectionPlaceholder();
            return;
        }

        if (_currentItemsControl != null && !GetShowDestinationGhost(_currentItemsControl))
        {
            HideSameCollectionPlaceholder();
            return;
        }

        if (!TryGetInsertionPreviewRect(out var targetSlot))
        {
            HideSameCollectionPlaceholder();
            return;
        }

        var panelPosition = _currentPanel.TranslatePoint(new Point(0, 0), topLevel);
        if (!panelPosition.HasValue)
        {
            HideSameCollectionPlaceholder();
            return;
        }

        if (_sameCollectionPlaceholder == null)
        {
            _sameCollectionPlaceholder = new ContentPresenter
            {
                IsHitTestVisible = false
            };

            // Keep the placeholder behind the opaque drag proxy.
            _overlayCanvas.Children.Insert(0, _sameCollectionPlaceholder);
        }

        var destinationTemplate = _currentItemsControl != null
            ? GetDestinationGhostTemplate(_currentItemsControl)
            : null;

        _sameCollectionPlaceholder.Opacity = destinationTemplate != null ? 1.0 : PlaceholderOpacity;
        _sameCollectionPlaceholder.Content = _draggedData;
        _sameCollectionPlaceholder.ContentTemplate = destinationTemplate ?? _currentItemsControl?.ItemTemplate;

        _sameCollectionPlaceholder.Width = Math.Max(1d, targetSlot.Width);
        _sameCollectionPlaceholder.Height = Math.Max(1d, targetSlot.Height);

        var left = SnapToDevicePixels(panelPosition.Value.X + targetSlot.X, topLevel.RenderScaling);
        var top = SnapToDevicePixels(panelPosition.Value.Y + targetSlot.Y, topLevel.RenderScaling);
        Canvas.SetLeft(_sameCollectionPlaceholder, left);
        Canvas.SetTop(_sameCollectionPlaceholder, top);

        // The real container keeps WrapPanel measurement stable while the shifted
        // sibling fills its source slot and this presenter marks the destination.
        var originalPosition = GetRealizedPosition(_originalIndex);
        if (originalPosition >= 0)
        {
            LogicalChildren[originalPosition].Opacity = 0.0;
            LogicalChildren[originalPosition].ZIndex = 0;
        }
    }

    private static Rect? TryGetCrossCollectionViewportRect(TopLevel topLevel)
    {
        if (_currentItemsControl is not Visual currentVisual)
        {
            return null;
        }

        var currentItemsControl = _currentItemsControl;
        var scrollStart = (Visual?)currentItemsControl?.ItemsPanelRoot ?? currentVisual;
        var scrollViewer = scrollStart.FindAncestorOfType<ScrollViewer>();
        var viewportVisual = (Visual?)scrollViewer ?? currentVisual;

        var viewportOrigin = viewportVisual.TranslatePoint(new Point(0, 0), topLevel);
        if (!viewportOrigin.HasValue)
        {
            return null;
        }

        return new Rect(viewportOrigin.Value, viewportVisual.Bounds.Size);
    }

    private static Rect ClampRectToViewport(Rect rect, Rect viewport)
    {
        if (viewport.Width <= 0 || viewport.Height <= 0)
        {
            return rect;
        }

        var width = Math.Min(rect.Width, viewport.Width);
        var height = Math.Min(rect.Height, viewport.Height);

        var clampedLeft = Math.Max(viewport.X, Math.Min(rect.X, viewport.Right - width));
        var clampedTop = Math.Max(viewport.Y, Math.Min(rect.Y, viewport.Bottom - height));

        return new Rect(clampedLeft, clampedTop, width, height);
    }

    private static bool TryGetInsertionPreviewRect(out Rect bounds)
    {
        if (SlotBounds.Count == 0)
        {
            var width = _dragElementSize.Width > 0 ? _dragElementSize.Width : _draggedElement?.Bounds.Width ?? 120;
            var height = _dragElementSize.Height > 0 ? _dragElementSize.Height : _draggedElement?.Bounds.Height ?? 40;
            bounds = new Rect(0, 0, Math.Max(1d, width), Math.Max(1d, height));
            return true;
        }

        var itemCount = GetItemCount(_currentItemsControl);
        if (_currentIndex >= itemCount)
        {
            // Appending after the last item.
            bounds = CalculateNextSlotPosition();
            return true;
        }

        if (_currentIndex < 0)
        {
            bounds = SlotBounds[0];
            return true;
        }

        return TryGetSlotForItemIndex(_currentIndex, out bounds);
    }

    private static void HideCrossCollectionPlaceholder()
    {
        ClearCrossCollectionPanelReserve();
        RemoveCrossCollectionPlaceholder();
    }

    private static void RemoveCrossCollectionPlaceholder()
    {
        if (_crossCollectionPlaceholder == null || _overlayCanvas == null)
        {
            return;
        }

        _overlayCanvas.Children.Remove(_crossCollectionPlaceholder);
        _crossCollectionPlaceholder = null;
    }

    private static void HideSameCollectionPlaceholder()
    {
        if (_sameCollectionPlaceholder == null)
        {
            return;
        }

        _overlayCanvas?.Children.Remove(_sameCollectionPlaceholder);
        _sameCollectionPlaceholder = null;
    }

    private static void CleanupProxyTransforms(Control? container)
    {
        HideSourceGhost();
        HideSameCollectionPlaceholder();

        foreach (var child in LogicalChildren)
        {
            child.Transitions = null;
            child.RenderTransform = TransformOperations.Parse("none");
            child.Opacity = 1.0; // Restore full opacity
            child.ZIndex = 0;
        }

        ClearCrossCollectionPanelReserve();

        if (container != null)
        {
            container.ZIndex = 0;
        }
    }

    private static void ResetDraggedElementVisuals()
    {
        if (_draggedElement != null)
        {
            _draggedElement.Transitions = null;
            _draggedElement.RenderTransform = TransformOperations.Parse("none");
            _draggedElement.Opacity = 1.0;
            _draggedElement.ZIndex = 0;
        }

        // Remove overlay canvas from whichever host currently contains it.
        if (_overlayCanvas != null)
        {
            HideSameCollectionPlaceholder();
            HideCrossCollectionPlaceholder();

            if (_overlayCanvas.Parent is Panel parentPanel)
            {
                parentPanel.Children.Remove(_overlayCanvas);
            }
            else if (_draggedElement != null)
            {
                var topLevel = TopLevel.GetTopLevel(_draggedElement);
                var overlayLayer = topLevel != null ? OverlayLayer.GetOverlayLayer(topLevel) : null;
                overlayLayer?.Children.Remove(_overlayCanvas);
            }

            _overlayCanvas = null;
        }

        _dragProxy = null;
        _dragProxyBitmap?.Dispose();
        _dragProxyBitmap = null;
    }

    private static void CommitDragOperation(ItemsControl? itemsControl)
    {
        if (_draggedData == null)
        {
            return;
        }

        object? selectedItem = null;
        if (itemsControl is SelectingItemsControl selectingItemsControl)
        {
            selectedItem = selectingItemsControl.SelectedItem;
        }

        if (_outsideDroppableAndSortableBounds)
        {
            ExecuteReleaseCommand(null);
        }
        else if (!ReferenceEquals(_sourceCollection, _targetCollection) && _targetCollection != null && !_outsideDroppableAndSortableBounds)
        {
            ExecuteDropCommand(itemsControl);
        }
        else if (ReferenceEquals(_sourceCollection, _targetCollection) && _isSortableOnly && _currentIndex != _originalIndex && !_outsideDroppableAndSortableBounds)
        {
            // Same-collection reorder is now fully command-driven.
            ExecuteUpdateCommand(null);
        }

        if (itemsControl is SelectingItemsControl selControl && selectedItem != null)
        {
            Dispatcher.UIThread.Post(() =>
            {
                selControl.SelectedItem = selectedItem;
            });
        }
    }

    private static void ExecuteDropCommand(ItemsControl? itemsControl)
    {
        if (itemsControl == null)
        {
            return;
        }

        var dropCmd = SortableCommandResolver.ResolveDropCommand(
            itemsControl,
            GetDropCommand(itemsControl),
            GetTransferCommand(itemsControl));

        if (dropCmd == null)
        {
            Console.WriteLine("[DROP ERROR] Could not find DropCommand or TransferCommand");
            return;
        }

        var dropEventArgs = new SortableDropEventArgs
        {
            Item = _draggedData,
            SourceCollection = _sourceCollection,
            TargetCollection = _targetCollection,
            OldIndex = _originalSourceIndex,
            NewIndex = _currentIndex,
            TransferMode = GetCrossCollectionTransferMode(itemsControl)
        };

        // Debug logging for cross-collection drop
        Console.WriteLine($"[DROP DEBUG] SourceCollection: {_sourceCollection?.GetType().Name}, TargetCollection: {_targetCollection?.GetType().Name}, OldIndex: {_originalSourceIndex}, NewIndex: {_currentIndex}, Item: {_draggedData}, TransferMode: {dropEventArgs.TransferMode}");

        if (dropCmd.CanExecute(dropEventArgs))
        {
            dropCmd.Execute(dropEventArgs);
        }
    }
    
    private static void ExecuteReleaseCommand(ICommand? releaseCmd)
    {
        // If no command passed, try to get it from the current ItemsControl
        if (releaseCmd == null && _originalItemsControl != null)
        {
            releaseCmd = GetReleaseCommand(_originalItemsControl);
        }

        var eventArgs = new SortableReleaseEventArgs()
        {
            Item = _draggedData,
            OldIndex = _originalSourceIndex,
            LastPreviewedIndex = _currentIndex,
            SourceCollection = _sourceCollection,
        };

        if (releaseCmd?.CanExecute(eventArgs) == true)
        {
            releaseCmd.Execute(eventArgs);
        }
    }
    
    private static void ExecuteUpdateCommand(ICommand? updateCmd)
    {
        // If no command passed, try to get it from the current ItemsControl
        if (updateCmd == null && _currentItemsControl != null)
        {
            updateCmd = GetUpdateCommand(_currentItemsControl);
        }

        if (_sourceCollection != null)
        {
            if (_sourceCollection.Count > 0)
            {
                _currentIndex = Math.Max(0, Math.Min(_currentIndex, _sourceCollection.Count - 1));
            }
            else
            {
                _currentIndex = 0;
            }
        }

        var eventArgs = new SortableUpdateEventArgs
        {
            Item = _draggedData,
            OldIndex = _originalIndex,
            NewIndex = _currentIndex,
            SourceCollection = _sourceCollection,
            Mode = _currentItemsControl != null ? GetMode(_currentItemsControl) : SortableMode.Sort
        };

        if (updateCmd?.CanExecute(eventArgs) == true)
        {
            updateCmd.Execute(eventArgs);
        }
    }

    private static void ResetEngineState()
    {
        ClearCrossCollectionPanelReserve();

        if (_originalItemsControl != null && _draggedElement != null)
        {
            var originalContainer = FindItemContainer(_originalItemsControl, _draggedElement);
            if (originalContainer != null)
            {
                originalContainer.Opacity = 1.0;
            }
        }

        SetIsDragSource(_originalItemsControl, false);
        HideSourceGhost();
        DetachActivePointerHandlers();
        UnsubscribeContainerClearing();
        _dragTopLevel = null;
        _dragElementSize = default;

        _isPressed = false;
        _isDragging = false;
        _activePointer = null;
        _draggedElement = null;
        _draggedData = null;
        _currentItemsControl = null;
        _originalItemsControl = null;
        _endDragInProgress = false;
        _sourceCollection = null;
        _targetCollection = null;
        _sourceGroup = null;
        _currentPanel = null;
        _overlayCanvas = null;
        _dragProxy = null;
        _sameCollectionPlaceholder = null;
        _crossCollectionPlaceholder = null;
        _isSortableOnly = false;
        _sourceGhost = null;
        LogicalChildren.Clear();
        SlotBounds.Clear();
        RealizedIndices.Clear();
    }

    private static void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_activePointer != null && !ReferenceEquals(e.Pointer, _activePointer)) return;
        EndDrag();
    }

    private static void OnPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        // Ignore capture lost on the original item visual when capture was intentionally
        // transferred to the ItemsControl for the active drag.
        if (_activePointerOwner != null && sender is Control senderControl &&
            !ReferenceEquals(senderControl, _activePointerOwner))
        {
            return;
        }

        // PointerCaptureLost is a Direct event, so this only fires on the element that held capture.
        if (_activePointer != null && !ReferenceEquals(e.Pointer, _activePointer)) return;
        EndDrag();
    }

    private static void EndDrag()
    {
        if (!_isPressed || _endDragInProgress) return;

        bool wasDragging = _isDragging;

        if (!wasDragging)
        {
            ResetEngineState();
            return;
        }

        _endDragInProgress = true;

        StopAutoScrollTimer();

        var itemsControl = _currentItemsControl ?? _draggedElement?.FindAncestorOfType<ItemsControl>();
        var container = itemsControl != null && _draggedElement != null ? FindItemContainer(itemsControl, _draggedElement) : null;
        var originalItemsControl = _originalItemsControl;

        try
        {
            CleanupProxyTransforms(container);
            CommitDragOperation(itemsControl);
        }
        finally
        {
            ResetDraggedElementVisuals();

            // Refresh snapshots for both current and original controls to keep programmatic animations stable.
            if (originalItemsControl != null)
            {
                RefreshStableBoundsSnapshot(originalItemsControl);
            }

            if (itemsControl != null && !ReferenceEquals(itemsControl, originalItemsControl))
            {
                RefreshStableBoundsSnapshot(itemsControl);
            }

            ResetEngineState();
        }
    }
}
