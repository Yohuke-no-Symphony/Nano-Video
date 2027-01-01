using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class TimelineBoard
{
    private TimelineGesture gesture;
    private TimelineRow? origin;
    private Point pressed;
    private double pressTime;
    private Clip? dragged;
    private Clip? neighbour;
    private Transition? transition;
    private Keyframe? keyframe;
    private int effectEdge;
    private IPointer? pointer;
    private TimelineSequence? baseline;
    private TimelineSequence? keyPreview;
    private HashSet<TimelineSelection>? previewKeys;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        var p = e.GetPosition(this);
        var props = e.GetCurrentPoint(this).Properties;
        if (pointer is not null || !props.IsLeftButtonPressed && !props.IsRightButtonPressed)
        {
            return;
        }
        e.Handled = true;
        if (props.IsLeftButtonPressed && ReferenceAt(p) is { } id)
        {
            Reset();
            referencePress = (e, new(editor.ProjectId, editor.Document, id));
            pressed = p;
            pointer = e.Pointer;
            pointer.Capture(this);
            return;
        }
        Focus();
        var target = Row(p);
        var t = At(p);
        if (target is null && (p.X < HeaderWidth || props.IsRightButtonPressed))
        {
            TimelinePanel.TrackMenu(editor, null).ShowAt(this, true);
            return;
        }
        var clip = target?.IsTrack == true ? ClipAt(target.Track, t) : target?.Clip;
        if (props.IsRightButtonPressed && target is not null)
        {
            CreateContextMenu(target, p.X < HeaderWidth && target.IsTrack ? null : clip, t).ShowAt(this, true);
            return;
        }
        Reset();
        origin = target;
        pressed = p;
        pressTime = t;
        baseline = editor.Sequence;
        pressOffset = offset;
        extendSelection = (e.KeyModifiers & (KeyModifiers.Meta | KeyModifiers.Control | KeyModifiers.Shift)) != 0;
        if (target is null)
        {
            gesture = TimelineGesture.SelectClips;
        }
        else if (p.X < HeaderWidth)
        {
            PressHeader(target, p, e.ClickCount);
        }
        else if (!target.IsTrack)
        {
            PressDetail(target, e.ClickCount);
        }
        else
        {
            PressClip(target, clip, e.KeyModifiers, e.ClickCount);
        }
        if (gesture != TimelineGesture.None && (IsSelecting || target?.Locked == false))
        {
            pointer = e.Pointer;
            e.Pointer.Capture(this);
        }
        else
        {
            Reset();
        }
    }

    private void PressHeader(TimelineRow row, Point p, int clicks)
    {
        var track = row.Track;
        if (!row.IsTrack)
        {
            editor.Select(row.Selection);
            if (p.X >= DetailAction && !row.Locked)
            {
                if (row.Property is not null && editor.Now >= row.Start && editor.Now <= row.Start + row.Duration(editor.End))
                {
                    if (CurrentKey(row) is { } key)
                    {
                        editor.EditKey(row, key.Time, null);
                    }
                    else
                    {
                        editor.AddKey(row, editor.Now);
                    }
                }
                else if (row.Property is null && row.Effect is { } effect)
                {
                    editor.Commit(s => TimelineProperties.ChangeEffect(s, effect.Id, e => e with { Enabled = !e.Enabled }));
                }
            }
            else if (row.CanExpand && (p.X < Left(row) + 18 || clicks == 2))
            {
                editor.ToggleChannels(row);
            }
            else if (row is { Effect: not null, Property: null })
            {
                gesture = TimelineGesture.Effect;
                effectEdge = 0;
            }
            return;
        }
        if (p.X < Left(row) + 18 && row.CanExpand)
        {
            editor.ToggleExpanded(track.Id);
            return;
        }
        if (AudioButtonHit(row, p))
        {
            var menu = new MenuFlyout();
            AddAudioItems(menu.Items, track.Id);
            menu.ShowAt(this, true);
            return;
        }
        if (p.X >= ActionsLeft(track))
        {
            switch (HeaderAction(p))
            {
                case SYNC when !row.Locked:
                    editor.ToggleSyncLock(track.Id);
                    break;
                case VISIBLE:
                    editor.Commit(s => TimelineProperties.ChangeTrack(s, track.Id, t => t with { Visible = !t.Visible }));
                    break;
                case MUTE:
                    editor.Commit(s => TimelineProperties.ChangeTrack(s, track.Id, t => t with { Muted = !t.Muted }));
                    break;
                case SOLO:
                    editor.Commit(s => TimelineProperties.ChangeTrack(s, track.Id, t => t with { Solo = !t.Solo }));
                    break;
                case FILTER:
                    editor.Filter(track.Id);
                    break;
                case LOCK:
                    editor.Commit(s => TimelineProperties.ChangeTrack(s, track.Id, t => t with { Locked = !t.Locked }));
                    break;
            }
            return;
        }
        editor.Select(new(track.Id));
        if (clicks == 2 && !row.Locked)
        {
            editor.Rename(track.Id);
        }
        else if (editor.FilterId is null)
        {
            gesture = TimelineGesture.Track;
        }
    }

    private void PressDetail(TimelineRow row, int clicks)
    {
        if (row.Property is not null)
        {
            keyframe = row.Curve?.Keys.Where(k => k.Time >= 0 && k.Time <= row.Duration(editor.End))
                .MinBy(k => Math.Abs(k.Time + row.Start - pressTime));
            if (keyframe is not null && Math.Abs(keyframe.Time + row.Start - pressTime) < Units * 7)
            {
                var selection = row.Selection with { KeyTime = keyframe.Time };
                if (extendSelection || !editor.SelectedKeys.Contains(selection) || editor.SelectedKeys.Count <= 1)
                {
                    editor.Select(selection, extendSelection);
                }
                if (editor.SelectedKeys.Contains(selection))
                {
                    gesture = TimelineGesture.Key;
                }
            }
            else if (clicks == 2 && !row.Locked)
            {
                editor.AddKey(row, pressTime);
            }
            else
            {
                gesture = TimelineGesture.SelectKeys;
            }
            return;
        }
        editor.Select(row.Selection);
        var end = row.Start + row.Duration(editor.End);
        if (clicks == 2 && row.CanExpand)
        {
            editor.ToggleChannels(row);
        }
        else if (row.Effect is not null && pressTime >= row.Start - 4 * Units && pressTime <= end + 4 * Units)
        {
            effectEdge = OrderOnly(row) ? 0 : Math.Abs(pressTime - row.Start) <= 5 * Units ? -1 :
                Math.Abs(end - pressTime) <= 5 * Units ? 1 : 0;
            gesture = TimelineGesture.Effect;
        }
    }

    private void PressClip(TimelineRow row, Clip? clip, KeyModifiers modifiers, int clicks)
    {
        var track = row.Track;
        var cut = CutAt(track, pressTime);
        if (cut is { } pair)
        {
            transition = editor.TransitionInto(pair.Right.Id);
            if (transition is not null)
            {
                editor.Select(new(track.Id, pair.Right.Id, transition.Effect.Id, transition.Id));
                gesture = TimelineGesture.Transition;
                dragged = pair.Left;
                neighbour = pair.Right;
                return;
            }
            if ((modifiers & KeyModifiers.Control) == 0)
            {
                editor.Select(new(track.Id, pair.Left.Id));
                dragged = pair.Left;
                neighbour = pair.Right;
                gesture = TimelineGesture.Roll;
                return;
            }
        }
        clip ??= track.Clips.FirstOrDefault(c => Math.Abs(c.Start - pressTime) <= 4 * Units || Math.Abs(c.End - pressTime) <= 4 * Units);
        if (clip is null)
        {
            gesture = TimelineGesture.SelectClips;
            return;
        }
        if (clicks == 2 && clip.CompositionId is { } child)
        {
            editor.Select(new(track.Id, clip.Id));
            editor.EnterComposition(child);
            return;
        }
        if (clicks == 2 && clip.Generator is { } generator)
        {
            editor.Select(new(track.Id, clip.Id));
            editor.Open(generator.GraphId);
            return;
        }
        var edge = Math.Abs(clip.Start - pressTime) <= 5 * Units ? TimelineGesture.Left :
            Math.Abs(clip.End - pressTime) <= 5 * Units ? TimelineGesture.Right : TimelineGesture.Move;
        if (!editor.SelectedClips.Contains(clip.Id) || extendSelection || editor.SelectedClips.Count <= 1)
        {
            editor.Select(new(track.Id, clip.Id), extendSelection && edge == TimelineGesture.Move);
        }
        if (editor.SelectedClips.Contains(clip.Id))
        {
            gesture = edge;
            dragged = clip;
        }
    }

    protected override async void OnPointerMoved(PointerEventArgs e)
    {
        var p = e.GetPosition(this);
        var row = Row(p);
        if (pointer is null)
        {
            UpdateCursor(p, row);
            return;
        }
        if (pointer != e.Pointer)
        {
            return;
        }
        if (selectionBox is null && ((Vector)(p - pressed)).Length < 3)
        {
            if (gesture == TimelineGesture.Key)
            {
                EndKeyPreview();
                guide = null;
                invalid = false;
                InvalidateVisual();
            }
            return;
        }
        if (referencePress is { } pending)
        {
            e.Handled = true;
            Reset();
            await pending.Drag.StartAsync(pending.Press);
            return;
        }
        if (p.Y < 4 || p.Y > Bounds.Height - 4)
        {
            Scroll(p.Y < 4 ? -8 : 8);
        }
        if (IsSelecting)
        {
            selectionBox = SelectionBounds(p);
            InvalidateVisual();
            e.Handled = true;
            return;
        }
        hover = row;
        var delta = At(p) - pressTime;
        VideoTime initial = gesture switch
        {
            TimelineGesture.Move or TimelineGesture.Left => dragged!.Start,
            TimelineGesture.Right or TimelineGesture.Roll => dragged!.End,
            TimelineGesture.Effect => origin!.Start + (effectEdge > 0 ? origin.Duration(editor.End) : 0),
            TimelineGesture.Key => origin!.Start + keyframe!.Time,
            TimelineGesture.Transition => neighbour!.Start,
            _ => pressTime
        };
        var bypass = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        double target;
        if (gesture == TimelineGesture.Move && dragged is { } nested && editor.AlignmentPoint(nested) is { } alignment)
        {
            alignmentOffset = alignment.Offset;
            target = editor.SnapComposition(initial + delta, nested.Duration, alignment.Offset, 7 * Units,
                bypass, nested.Id, out alignmentGuide);
        }
        else
        {
            target = editor.SnapTime(initial + delta, 7 * Units, bypass, dragged?.Id);
            if (gesture == TimelineGesture.Move && dragged is { } clip && Math.Abs(target - initial - delta) < 1e-9)
            {
                var end = editor.SnapTime(clip.End + delta, 7 * Units, bypass, clip.Id);
                target = Math.Max(0, end - clip.Duration);
            }
        }
        guide = target;
        invalid = gesture == TimelineGesture.Key
            ? !MoveKeys(p, target, true)
            : row?.Locked == true || !CanPlace(row, target, e.KeyModifiers.HasFlag(KeyModifiers.Control));
        reorderY = null;
        if (gesture == TimelineGesture.Track)
        {
            reorderY = row is null ? ContentHeight - 38 - offset : Top(row) + (p.Y > Top(row) + row.Height / 2 ? row.Height : 0);
            guide = null;
        }
        else if (IsReorder(p))
        {
            guide = null;
            if (!invalid && row is { Effect: not null, Property: null } && row.HostId == origin!.HostId &&
                row.Effect.Id != origin.Effect?.Id)
            {
                reorderY = Top(row) + (AfterEffect(row, p) ? row.Height : 0);
            }
        }
        else if (gesture == TimelineGesture.Effect && OrderOnly(origin!))
        {
            guide = null;
        }
        InvalidateVisual();
    }

    private bool CanPlace(TimelineRow? row, double time, bool stretch)
    {
        if (dragged is not { } clip || origin is null || baseline != editor.Sequence)
        {
            return baseline == editor.Sequence;
        }
        try
        {
            if (gesture == TimelineGesture.Move)
            {
                if (row is null || row.Track.Kind != TrackKind.Standard)
                {
                    return false;
                }
                if (editor.SelectedClips.Count <= 1 && !editor.Overwrite && !editor.Ripple)
                {
                    if (row.Track.Id == origin.Track.Id && Math.Abs(clip.Start - time) < 1e-8)
                    {
                        return true;
                    }
                    return !Overlaps(row.Track, time, clip.Duration, clip.Id);
                }
                editor.MoveSelection(editor.Sequence, clip, origin.Track.Id, row.Track.Id, time);
            }
            else
            {
                EditEdge(editor.Sequence, clip, time, stretch);
            }
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or ArgumentException)
        {
            return false;
        }
    }

    private bool MoveKeys(Point point, double time, bool preview)
    {
        if (origin?.Curve is not { } curve || keyframe is not { } key || baseline is null || baseline != editor.Sequence)
        {
            return false;
        }
        var source = origin.Selection with { KeyTime = key.Time };
        var delta = time - (origin.Start + key.Time);
        if (Math.Abs(delta) < 1e-10)
        {
            delta = 0;
        }
        var moved = key with { Time = key.Time + delta };
        if (editor.SelectedKeys.Count == 1)
        {
            var (_, span) = TimelineDrawing.ValueRange(curve);
            var value = (pressed.Y - point.Y) * span / 36;
            if (!key.IsVector)
            {
                moved = moved with { Value = key.Value + value };
            }
            else if (editor.CurveAxis >= 0 && editor.CurveAxis < key.Channels)
            {
                var axis = editor.CurveAxis;
                moved = moved.WithValue(key.NumericValue.WithComponent(axis, key.NumericValue[axis] + value));
            }
        }
        var next = editor.MoveSelectedKeys(baseline, source, delta, moved, preview);
        if (preview && next is not null)
        {
            keyPreview = next;
            editor.FieldPreview = next;
            previewKeys = editor.SelectedKeys.Select(item => item with { KeyTime = item.KeyTime + delta }).ToHashSet();
        }
        else if (next is null)
        {
            EndKeyPreview();
        }
        return next is not null;
    }

    private void EndKeyPreview()
    {
        if (keyPreview is null)
        {
            return;
        }
        if (editor.FieldPreview == keyPreview)
        {
            editor.FieldPreview = null;
        }
        keyPreview = null;
        previewKeys = null;
        if (baseline == editor.Sequence)
        {
            editor.RestorePreview();
        }
    }

    private static bool Overlaps(Track track, double start, double duration, Guid? ignore = null)
    {
        var clips = track.Clips;
        for (var i = FirstEndingAtOrAfter(clips, start + 1e-8); i < clips.Length; i++)
        {
            if (clips[i].Start >= start + duration - 1e-8)
            {
                break;
            }
            if (clips[i].Id != ignore)
            {
                return true;
            }
        }
        return false;
    }

    private TimelineSequence EditEdge(TimelineSequence sequence, Clip clip, double time, bool stretch) => gesture switch
    {
        TimelineGesture.Left => TimelineEdit.Resize(sequence, clip.Id, time, clip.End - time,
            stretch, editor.Ripple, editor.Overwrite),
        TimelineGesture.Right => TimelineEdit.Resize(sequence, clip.Id, clip.Start, time - clip.Start,
            stretch, editor.Ripple, editor.Overwrite),
        TimelineGesture.Roll => TimelineEdit.Roll(sequence, clip.Id, neighbour!.Id, time - clip.End),
        TimelineGesture.Transition when transition is { } cut => TimelineEdit.SetTransition(sequence,
            cut.LeftId, cut.RightId, Math.Max(0, clip.End - time), cut.Effect, editor.Ripple),
        _ => sequence
    };

    private bool IsReorder(Point p) => gesture == TimelineGesture.Effect && effectEdge == 0 &&
        Math.Abs(p.Y - pressed.Y) > Math.Max(Math.Abs(p.X - pressed.X), 8);

    private bool OrderOnly(TimelineRow row) =>
        pressed.X < HeaderWidth || row.Transition is not null || row.Effect?.Id == row.Clip?.Generator?.Id;

    private bool AfterEffect(TimelineRow row, Point p)
    {
        var center = Top(row) + row.Height / 2;
        return p.Y > center || p.Y == center && p.Y > pressed.Y;
    }

    private StandardCursorType currentCursor;

    private void UpdateCursor(Point p, TimelineRow? row)
    {
        var tip = "";
        var cursor = StandardCursorType.Arrow;
        if (row is not null && p.X < HeaderWidth && row.IsTrack && p.X >= ActionsLeft(row.Track))
        {
            var action = HeaderAction(p);
            tip = action switch
            {
                SYNC when row.Locked => UiLanguage.Get("SequenceTrackLocked"),
                SYNC => UiLanguage.Get(row.Track.SyncLock ? "SequenceSyncOff" : "SequenceSyncOn"),
                VISIBLE => UiLanguage.Get("SequenceEye"),
                MUTE => UiLanguage.Get("SequenceMute"),
                SOLO => UiLanguage.Get("SequenceSolo"),
                FILTER => UiLanguage.Get("SequenceFilter"),
                _ => UiLanguage.Get("SequenceToggleLock")
            };
            cursor = action == SYNC && row.Locked ? StandardCursorType.Arrow : StandardCursorType.Hand;
        }
        else if (row is not null && p.X < HeaderWidth)
        {
            if (p.X < Left(row) + 18 && row.CanExpand)
            {
                cursor = StandardCursorType.Hand;
                tip = UiLanguage.Get("SequenceExpand");
            }
            else if (AudioButtonHit(row, p))
            {
                cursor = StandardCursorType.Hand;
                tip = UiLanguage.Get("TimelineAudioDisplay");
            }
            else if (!row.IsTrack && p.X >= DetailAction && !row.Locked)
            {
                if (row.Property is not null && editor.Now >= row.Start && editor.Now <= row.Start + row.Duration(editor.End))
                {
                    cursor = StandardCursorType.Hand;
                    tip = CurrentKey(row) is null ? UiLanguage.Get("SequenceAddKey") : UiLanguage.Get("SequenceDeleteKey");
                }
                else if (row.Property is null && row.Effect is not null)
                {
                    cursor = StandardCursorType.Hand;
                    tip = row.Effect.Enabled ? UiLanguage.Get("SequenceDisableEffect") : UiLanguage.Get("SequenceEnableEffect");
                }
            }
            else
            {
                tip = row.Label ?? row.Track.Name;
            }
        }
        else if (row is { IsTrack: true } && row.Track.Transitions.Length > 0 &&
                 CutAt(row.Track, At(p)) is { } pair && editor.TransitionInto(pair.Right.Id) is { } cut)
        {
            tip = $"{editor.EffectTitle(cut.Effect)} · {TimelineRange.Format(cut.Duration)}";
            cursor = row.Locked ? StandardCursorType.Arrow : StandardCursorType.SizeWestEast;
        }
        else if (row is not null && !row.Locked && p.X >= HeaderWidth)
        {
            var t = At(p);
            var clip = row.IsTrack ? ClipAt(row.Track, t) : null;
            var left = clip?.Start ?? row.Start;
            var right = clip?.End ?? row.Start + row.Duration(editor.End);
            if (row.Property is not null)
            {
                tip = UiLanguage.Get("SequenceKeyTip");
                cursor = StandardCursorType.Cross;
            }
            else if (!row.IsTrack && (row.Effect is null || row.Transition is not null || row.Effect.Id == row.Clip?.Generator?.Id))
            {
                tip = row.Clip?.Name ?? row.Label ?? "";
            }
            else if (Math.Abs(t - left) < 5 * Units || Math.Abs(t - right) < 5 * Units)
            {
                cursor = StandardCursorType.SizeWestEast;
            }
            else if (clip is not null || row.Effect is not null)
            {
                cursor = StandardCursorType.SizeAll;
            }
        }
        if (row is { IsTrack: true } && p.X >= HeaderWidth)
        {
            var at = At(p);
            var clips = row.Track.Clips;
            for (var i = FirstEndingAtOrAfter(clips, at - 6 * Units); i < clips.Length && clips[i].Start <= at + 6 * Units; i++)
            {
                var candidate = clips[i];
                if (editor.AlignmentPoint(candidate) is { } point && Math.Abs(at - candidate.Start - point.Offset) <= 6 * Units)
                {
                    tip = UiLanguage.Format("CompositionAlignmentTip", point.Marker.Name,
                        TimelineRange.Format(candidate.Start + point.Offset - editor.Origin, microseconds: Units < .001));
                    break;
                }
            }
        }
        if (ReferenceAt(p).HasValue)
        {
            tip = UiLanguage.Get("PickerDragReference");
            cursor = StandardCursorType.Hand;
        }
        if (currentCursor != cursor)
        {
            currentCursor = cursor;
            Cursor = cursor == StandardCursorType.Arrow ? Cursor.Default : new(cursor);
        }
        ToolTip.SetTip(this, tip.Length == 0 ? null : tip);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (pointer != e.Pointer)
        {
            return;
        }
        var p = e.GetPosition(this);
        try
        {
            if (baseline == editor.Sequence && IsSelecting)
            {
                FinishSelection(p);
            }
            else if (baseline == editor.Sequence && gesture == TimelineGesture.Key && invalid)
            {
                editor.ReportRejectedKeyMove();
            }
            else if (baseline == editor.Sequence && origin is not null && !invalid && ((Vector)(p - pressed)).Length >= 3)
            {
                ApplyGesture(p, origin, e.KeyModifiers.HasFlag(KeyModifiers.Control));
            }
        }
        finally
        {
            Reset();
        }
        e.Handled = true;
    }

    private void ApplyGesture(Point p, TimelineRow source, bool stretch)
    {
        var time = guide ?? At(p);
        var clip = dragged;
        var target = Row(p);
        switch (gesture)
        {
            case TimelineGesture.Track:
                MoveHeader(source, target, p);
                break;
            case TimelineGesture.Move when clip is not null && target is not null:
                editor.Move(clip, source.Track.Id, target.Track.Id, time);
                break;
            case TimelineGesture.Left or TimelineGesture.Right or TimelineGesture.Roll or TimelineGesture.Transition
                when clip is not null:
                editor.Commit(s => EditEdge(s, clip, time, stretch));
                break;
            case TimelineGesture.Effect when source.Effect is { } effect:
                if (IsReorder(p))
                {
                    if (target is { Effect: { } other, Property: null } && target.HostId == source.HostId)
                    {
                        var after = AfterEffect(target, p);
                        editor.Commit(s => ComponentOrder.Move(s, source.HostId, new("Effect", effect.Id),
                            new("Effect", other.Id), after));
                    }
                    break;
                }
                if (OrderOnly(source))
                {
                    break;
                }
                var duration = source.Duration(editor.End);
                if (source.Clip is { } owner && effect.Role is EffectRole.Entrance or EffectRole.Exit)
                {
                    var span = effect.Role == EffectRole.Entrance ? time - owner.Start : owner.End - time;
                    var bounded = Math.Clamp(span, Math.Min(owner.Duration, editor.Frame), owner.Duration);
                    editor.Commit(s => TimelineProperties.ChangeEffect(s, effect.Id, f => f with { Duration = bounded }));
                    break;
                }
                var from = source.Start - effect.Start;
                var length = source.Clip?.Duration ?? editor.End;
                var local = Math.Clamp(time - from, 0, length);
                VideoTime nextStart = effectEdge == 1 ? effect.Start : Math.Min(local, effectEdge == -1
                    ? effect.Start + duration - editor.Frame : Math.Max(0, length - duration));
                var nextDuration = effectEdge == 1 ? local - effect.Start :
                    effectEdge == -1 ? effect.Start + duration - nextStart : duration;
                editor.Commit(s => TimelineProperties.ChangeEffect(s, effect.Id,
                    f => f with { Start = nextStart, Duration = nextDuration }));
                break;
            case TimelineGesture.Key:
                MoveKeys(p, time, false);
                break;
        }
    }

    private void MoveHeader(TimelineRow source, TimelineRow? row, Point p)
    {
        if (row?.Track.Id == source.Track.Id)
        {
            return;
        }
        var parent = row?.Track.ParentId;
        var index = int.MaxValue;
        if (row is not null)
        {
            var dy = (p.Y - Top(row)) / row.Height;
            if (row.Track.Kind == TrackKind.Group && dy is > .25 and < .75)
            {
                parent = row.Track.Id;
            }
            else
            {
                var siblings = editor.Sequence.Tracks.Where(t => t.Id != source.Track.Id && t.ParentId == parent).ToArray();
                index = Array.FindIndex(siblings, t => t.Id == row.Track.Id) + (dy > .5 ? 1 : 0);
            }
        }
        editor.Commit(s => TimelineEdit.MoveTrack(s, source.Track.Id, parent, index));
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        Reset();
        base.OnPointerCaptureLost(e);
    }

    private void Reset()
    {
        EndKeyPreview();
        var current = pointer;
        pointer = null;
        referencePress = null;
        if (current?.Captured == this)
        {
            current.Capture(null);
        }
        baseline = null;
        selectionBox = null;
        origin = hover = null;
        guide = reorderY = null;
        alignmentGuide = alignmentOffset = compositionDropDuration = null;
        sourceDrop = null;
        resourceDropHint = null;
        componentTarget = null;
        invalid = false;
        keyframe = null;
        transition = null;
        dragged = neighbour = null;
        gesture = TimelineGesture.None;
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (pointer is not null && e.Key != Key.Escape)
        {
            return;
        }
        var ctrl = (e.KeyModifiers & (KeyModifiers.Meta | KeyModifiers.Control)) != 0;
        switch (e.Key)
        {
            case Key.Escape:
                Reset();
                break;
            case Key.Delete or Key.Back:
                editor.Delete();
                break;
            case Key.C when ctrl:
                editor.Copy();
                break;
            case Key.V when ctrl:
                editor.Paste(e.KeyModifiers.HasFlag(KeyModifiers.Shift));
                break;
            case Key.B when ctrl:
                editor.Split(editor.Now);
                break;
            case Key.F2 when editor.Selection.TrackId is { } id:
                editor.Rename(id);
                break;
            case Key.M:
                editor.AddMarker(MarkerKind.Point, editor.Now);
                break;
            default:
                return;
        }
        e.Handled = true;
    }
}
