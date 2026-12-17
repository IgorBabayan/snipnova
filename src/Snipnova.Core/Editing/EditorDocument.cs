using System.Collections;
using Snipnova.Core.Geometry;
using Snipnova.Core.Selection;

namespace Snipnova.Core.Editing;

/// <summary>
/// The ordered annotations of an editing session; later items are drawn on top. The backing array is replaced,
/// never modified, on every change, so <see cref="Snapshot"/> costs nothing and a snapshot handed to the
/// render thread or the undo history can never change underneath its reader.
/// </summary>
public sealed class AnnotationCollection : IReadOnlyList<Annotation>
{
    private Annotation[] _items = [];

    public event Action? Changed;

    public int Count => _items.Length;
    public Annotation this[int index] => _items[index];
    /// <summary>Incremented on every change; lets caches notice that they are stale.</summary>
    public int Version { get; private set; }

    public Annotation[] Snapshot() => _items;

    public int IndexOf(Guid id)
    {
        var items = _items;
        for (var i = 0; i < items.Length; i++)
            if (items[i].Id == id) return i;
        return -1;
    }

    public Annotation? Find(Guid id) => IndexOf(id) is >= 0 and var i ? _items[i] : null;

    public void Add(Annotation annotation) => Set([.. _items, annotation]);

    public void AddRange(IReadOnlyCollection<Annotation> annotations)
    {
        if (annotations.Count > 0) Set([.. _items, .. annotations]);
    }

    /// <summary>Replaces the annotation with the same id. Returns false when it is not in the collection.</summary>
    public bool Replace(Annotation annotation)
    {
        var index = IndexOf(annotation.Id);
        if (index < 0) return false;
        if (ReferenceEquals(_items[index], annotation)) return true;
        var copy = (Annotation[])_items.Clone();
        copy[index] = annotation;
        Set(copy);
        return true;
    }

    public int Remove(IReadOnlySet<Guid> ids)
    {
        if (ids.Count == 0) return 0;
        var kept = Array.FindAll(_items, a => !ids.Contains(a.Id));
        var removed = _items.Length - kept.Length;
        if (removed > 0) Set(kept);
        return removed;
    }

    public void Clear()
    {
        if (_items.Length > 0) Set([]);
    }

    /// <summary>Replaces the whole content, for example when an undo step is applied.</summary>
    public void Reset(Annotation[] items)
    {
        if (!ReferenceEquals(items, _items)) Set(items);
    }

    /// <summary>Moves the given annotations one step towards the top, keeping their relative order.</summary>
    public void BringForward(IReadOnlySet<Guid> ids)
    {
        var copy = (Annotation[])_items.Clone();
        var changed = false;
        for (var i = copy.Length - 2; i >= 0; i--)
        {
            if (!ids.Contains(copy[i].Id) || ids.Contains(copy[i + 1].Id)) continue;
            (copy[i], copy[i + 1]) = (copy[i + 1], copy[i]);
            changed = true;
        }

        if (changed) Set(copy);
    }

    /// <summary>Moves the given annotations one step towards the bottom, keeping their relative order.</summary>
    public void SendBackward(IReadOnlySet<Guid> ids)
    {
        var copy = (Annotation[])_items.Clone();
        var changed = false;
        for (var i = 1; i < copy.Length; i++)
        {
            if (!ids.Contains(copy[i].Id) || ids.Contains(copy[i - 1].Id)) continue;
            (copy[i], copy[i - 1]) = (copy[i - 1], copy[i]);
            changed = true;
        }

        if (changed) Set(copy);
    }

    public void BringToFront(IReadOnlySet<Guid> ids) => Partition(ids, selectedLast: true);

    public void SendToBack(IReadOnlySet<Guid> ids) => Partition(ids, selectedLast: false);

    public IEnumerator<Annotation> GetEnumerator() => ((IEnumerable<Annotation>)_items).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => _items.GetEnumerator();

    private void Partition(IReadOnlySet<Guid> ids, bool selectedLast)
    {
        var selected = Array.FindAll(_items, a => ids.Contains(a.Id));
        if (selected.Length == 0 || selected.Length == _items.Length) return;
        var others = Array.FindAll(_items, a => !ids.Contains(a.Id));
        Annotation[] result = selectedLast ? [.. others, .. selected] : [.. selected, .. others];
        if (!result.AsSpan().SequenceEqual(_items, ReferenceEqualityComparer.Instance)) Set(result);
    }

    private void Set(Annotation[] items)
    {
        _items = items;
        Version++;
        Changed?.Invoke();
    }
}

/// <summary>Everything an undo step has to bring back. Cheap to keep: annotations are shared, not copied.</summary>
public readonly record struct DocumentState(Annotation[] Annotations, ScreenRect Region, int NextStep)
{
    public bool SameAs(DocumentState other) =>
        ReferenceEquals(Annotations, other.Annotations) && Region == other.Region && NextStep == other.NextStep;
}

/// <summary>
/// The editable content of one screenshot: the annotations, the capture region and the step counter.
/// The screenshot itself is not part of the document and is never written to.
/// </summary>
public sealed class EditorDocument(SelectionEditor region)
{
    public AnnotationCollection Annotations { get; } = new();
    /// <summary>The capture region; shared with the selection the overlay draws.</summary>
    public SelectionEditor RegionEditor { get; } = region;
    public ScreenRect Region => RegionEditor.Selection;
    /// <summary>The number the next step marker gets.</summary>
    public int NextStep { get; set; } = 1;

    public DocumentState Capture() => new(Annotations.Snapshot(), Region, NextStep);

    public void Restore(DocumentState state)
    {
        Annotations.Reset(state.Annotations);
        RegionEditor.Set(state.Region);
        NextStep = state.NextStep;
    }
}

/// <summary>An editing operation that can be taken back and applied again.</summary>
public interface IEditCommand
{
    string Name { get; }
    void Execute(EditorDocument document);
    void Undo(EditorDocument document);
}

/// <summary>The command behind every edit: it moves the document between the state before and after the operation.</summary>
public sealed class StateChangeCommand(string name, DocumentState before, DocumentState after, string? mergeKey = null) : IEditCommand
{
    public string Name { get; } = name;
    public DocumentState Before { get; } = before;
    public DocumentState After { get; private set; } = after;
    public string? MergeKey { get; } = mergeKey;

    public void Execute(EditorDocument document) => document.Restore(After);
    public void Undo(EditorDocument document) => document.Restore(Before);

    /// <summary>Folds a later change of the same kind into this one, so a slider drag is one history entry.</summary>
    public void Absorb(DocumentState after) => After = after;
}

/// <summary>Command based undo and redo history for one <see cref="EditorDocument"/>.</summary>
public sealed class UndoRedoService(EditorDocument document, int capacity = 200)
{
    private readonly List<IEditCommand> _undo = [];
    private readonly List<IEditCommand> _redo = [];
    private DocumentState? _interactive;

    public event Action? Changed;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public int UndoCount => _undo.Count;
    public string? NextUndoName => _undo.Count > 0 ? _undo[^1].Name : null;
    /// <summary>True between <see cref="BeginInteractive"/> and its commit or cancel.</summary>
    public bool IsInteractive => _interactive is not null;

    /// <summary>Executes the command and records it.</summary>
    public void Execute(IEditCommand command)
    {
        command.Execute(document);
        Push(command);
    }

    /// <summary>
    /// Runs <paramref name="mutate"/> against the document and records the difference as one history entry.
    /// Returns false, recording nothing, when the document did not change. Consecutive runs with the same
    /// <paramref name="mergeKey"/> collapse into a single entry.
    /// </summary>
    public bool Run(string name, Action mutate, string? mergeKey = null)
    {
        var before = document.Capture();
        mutate();
        return Record(name, before, mergeKey);
    }

    /// <summary>Records a change that was already applied to the document.</summary>
    public bool Record(string name, DocumentState before, string? mergeKey = null)
    {
        var after = document.Capture();
        if (before.SameAs(after)) return false;

        if (mergeKey is not null && _undo.Count > 0 && _undo[^1] is StateChangeCommand last && last.MergeKey == mergeKey)
        {
            last.Absorb(after);
            _redo.Clear();
            Changed?.Invoke();
            return true;
        }

        Push(new StateChangeCommand(name, before, after, mergeKey));
        return true;
    }

    /// <summary>Starts a continuous operation such as a drag: changes made until the commit form one history entry.</summary>
    public void BeginInteractive() => _interactive ??= document.Capture();

    public bool CommitInteractive(string name)
    {
        if (_interactive is not { } before) return false;
        _interactive = null;
        return Record(name, before);
    }

    /// <summary>Abandons a continuous operation and puts the document back the way it was.</summary>
    public void CancelInteractive()
    {
        if (_interactive is not { } before) return;
        _interactive = null;
        document.Restore(before);
    }

    /// <summary>Stops the next change from merging into the previous history entry.</summary>
    public void SealMerge()
    {
        if (_undo.Count > 0 && _undo[^1] is StateChangeCommand { MergeKey: not null } last)
            _undo[^1] = new StateChangeCommand(last.Name, last.Before, last.After);
    }

    public bool Undo()
    {
        if (_undo.Count == 0 || IsInteractive) return false;
        var command = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        command.Undo(document);
        _redo.Add(command);
        Changed?.Invoke();
        return true;
    }

    public bool Redo()
    {
        if (_redo.Count == 0 || IsInteractive) return false;
        var command = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        command.Execute(document);
        _undo.Add(command);
        Changed?.Invoke();
        return true;
    }

    private void Push(IEditCommand command)
    {
        _undo.Add(command);
        if (_undo.Count > capacity) _undo.RemoveAt(0);
        _redo.Clear();
        Changed?.Invoke();
    }
}
