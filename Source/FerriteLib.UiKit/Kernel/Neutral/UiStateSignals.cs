using System;
using System.Collections.Generic;

namespace FerriteLib.UiKit.Kernel;
/// <summary>
/// Public-unstable (FL09-WAVE2A-TIER). One-line state entry points over the existing single-threaded
/// <see cref="UiReactiveRuntime"/>: explicit ownership only. No thread-global default, no implicit
/// first-bind migration, no static registry, no background dispatcher, no reflection, no deep compare.
/// A store wraps exactly one runtime; sharing a state graph across hosts means sharing the store (or
/// its runtime) explicitly. Host Close unsubscribes only that host's own observers (the existing
/// <see cref="UiReactiveObserver"/> disposal already guarantees this).
/// </summary>
public sealed class UiStateStore : IDisposable
{
    private readonly UiReactiveRuntime runtime;
    private readonly bool ownsRuntime;
    private readonly List<IDisposable> owned = new List<IDisposable>();
    private bool disposed;

    public UiStateStore() { runtime = new UiReactiveRuntime(); ownsRuntime = true; }
    /// <summary>Adopt an existing runtime so several bindings/hosts observe one state graph. The store
    /// never becomes a second scheduler; it stays on the runtime's creating serial context.</summary>
    public UiStateStore(UiReactiveRuntime runtime)
    {
        this.runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        ownsRuntime = false;
    }


    public UiReactiveRuntime Runtime { get { runtime.VerifyAccess(); return runtime; } }

    /// <summary>Mutable value with the built-in scalar equality policy. Pass an explicit comparer when the
    /// type has no approved built-in; no reference/deep default is inferred.</summary>
    public UiState<T> State<T>(T initial, Func<T, T, bool>? equal = null)
    {
        Check();
        Func<T, T, bool> policy = equal ?? UiValueEquality.BuiltIn<T>() ?? throw new ArgumentException(
            "UiState<" + typeof(T).Name + "> has no built-in equality policy; pass an explicit comparer.", nameof(equal));
        var state = new UiState<T>(runtime, initial, policy, this);
        return state;
    }

    /// <summary>Read-only lazy pure derivation with automatic dependency tracking (R1 pure-failure cache).</summary>
    public UiComputed<T> Computed<T>(Func<T> read)
    {
        Check();
        if (read == null) throw new ArgumentNullException(nameof(read));
        var computed = new UiComputed<T>(runtime, read, this);
        return computed;
    }

    /// <summary>Read-only bridge for sources whose code cannot change. Only a forward version (or explicit
    /// invalidation) re-reads; failures become pure failures, never a fabricated "unchanged".</summary>
    public UiExternalSnapshot<T> External<T>(Func<long> readVersion, Func<T> captureImmutable, Func<T, T, bool>? equal = null, Func<object?>? sourceIdentity = null)
    {
        Check();
        if (readVersion == null) throw new ArgumentNullException(nameof(readVersion));
        if (captureImmutable == null) throw new ArgumentNullException(nameof(captureImmutable));
        Func<T, T, bool>? policy = equal ?? UiValueEquality.BuiltIn<T>();
        if (policy == null) policy = (a, b) => EqualityComparer<T>.Default.Equals(a, b);
        var snapshot = new UiExternalSnapshot<T>(runtime, readVersion, captureImmutable, policy, sourceIdentity, this);
        return snapshot;
    }

    /// <summary>Nested batches defer automatic responses only, exactly like the runtime batch.</summary>
    public IDisposable Batch() { Check(); return runtime.Batch(); }

    internal void Track(IDisposable value) { if (disposed) throw new ObjectDisposedException(nameof(UiStateStore)); owned.Add(value); }
    internal void Release(IDisposable value) { owned.Remove(value); }
    private void Check() { runtime.VerifyAccess(); if (disposed) throw new ObjectDisposedException(nameof(UiStateStore)); }

    public void Dispose()
    {
        runtime.VerifyAccess();
        if (disposed) return;
        disposed = true;
        for (int i = owned.Count - 1; i >= 0; i--) owned[i].Dispose();
        owned.Clear();
        // Adopted runtimes belong to their creator; only a self-created runtime retires here, and the
        // runtime carries no disposable state beyond the graph edges already released above.
        if (ownsRuntime) { /* runtime keeps no finalizer or unmanaged state; nothing further to release */ }
    }
}

/// <summary>Approved built-in value-equality policies (FL09-STATE-SIGNAL): int/float/double/bool/string
/// (ordinal)/enum. Anything else requires an explicit comparer; no reference/deep default is inferred.</summary>
internal static class UiValueEquality
{
    public static Func<T, T, bool>? BuiltIn<T>()
    {
        Type t = typeof(T);
        if (t == typeof(string)) return (a, b) => string.Equals((string?)(object?)a, (string?)(object?)b, StringComparison.Ordinal);
        if (t == typeof(int) || t == typeof(float) || t == typeof(double) || t == typeof(bool) || t.IsEnum)
            // Constrained default comparer: unboxed for the numeric/bool primitives on both targets;
            // enums may box per compare on net472, acceptable on a write-only dirty gate.
            return EqualityComparer<T>.Default.Equals;
        return null;
    }
}

/// <summary>Public-unstable. A tracked mutable value: reads inside a tracking context register the
/// dependency automatically; writes publish through the owning runtime and dirty only dependents.</summary>
public sealed class UiState<T>
{
    private readonly UiReactiveValue<T> value;
    private readonly UiStateStore? store;
    internal UiState(UiReactiveRuntime runtime, T initial, Func<T, T, bool> equal, UiStateStore? store)
    {
        value = runtime.Value(initial, equal);
        this.store = store;
        store?.Track(new Releaser(this));
    }

    public T Value
    {
        get => value.Value;
        set => this.value.Value = value;
    }

    /// <summary>Explicit republish of the current value for in-place item mutation (structural change is
    /// still the caller's decision; no comparison is performed here).</summary>
    public void NotifyChanged() => value.NotifyCurrent();

    internal UiReactiveValue<T> Source => value;
    private sealed class Releaser : IDisposable { private UiState<T>? state; internal Releaser(UiState<T> s) => state = s; public void Dispose() { state?.store?.Release(this); state = null; } }
}

/// <summary>Public-unstable. Read-only lazy pure derivation over actually-read sources; upstream
/// unchanged means no recomputation. R1 pure-failure cache and FL08-U6 pure-read write ban apply.</summary>
public sealed class UiComputed<T> : IDisposable
{
    private readonly UiReactiveComputed<T> computed;
    private readonly UiStateStore? store;
    internal UiComputed(UiReactiveRuntime runtime, Func<T> read, UiStateStore? store)
    {
        computed = new UiReactiveComputed<T>(runtime, "state-signal", read);
        this.store = store;
        store?.Track(this);
    }

    public T Value => computed.Value;
    public bool HasValue => computed.HasValue;
    /// <summary>The last actual failure of this derivation, separate from the retained previous value.</summary>
    public Exception? Fault => computed.Fault;

    public void Dispose() { store?.Release(this); computed.Dispose(); }
}

/// <summary>Public-unstable. Read-only bridge for an external model that cannot add notifications.
/// The cheap version probe runs independently before any synchronization-skip decision (host pre-check);
/// a forward version or an explicit invalidation re-captures, and a changed capture dirties dependents.
/// Probe/capture failures become pure failures: the last successful value remains, dependents see the
/// fault, and nothing is ever reported as "unchanged" on a failed probe.</summary>
public sealed class UiExternalSnapshot<T> : IDisposable, IUiExternalProbe
{
    private readonly UiReactiveRuntime runtime;
    private readonly Func<long> readVersion;
    private readonly Func<T> captureImmutable;
    private readonly Func<T, T, bool> equal;
    private readonly UiReactiveValue<T> cache;
    private readonly UiStateStore? store;
    private readonly Func<object?>? sourceIdentity;
    private long version;
    private bool probed;
    private object? lastIdentity;
    private T lastCaptured;
    private UiReactiveFault? fault;

    internal UiExternalSnapshot(UiReactiveRuntime runtime, Func<long> readVersion, Func<T> captureImmutable, Func<T, T, bool> equal, Func<object?>? sourceIdentity, UiStateStore? store)
    {
        this.runtime = runtime;
        this.readVersion = readVersion;
        this.captureImmutable = captureImmutable;
        this.equal = equal;
        this.sourceIdentity = sourceIdentity;
        this.store = store;
        lastCaptured = default!; // The eager first Probe below assigns the real capture on its success path.
        cache = runtime.Value(lastCaptured, equal);
        // PATCH1 item 4: the eager first probe goes through the SAME pure-failure channel as every later
        // probe - no sentinel value, no swallowed error, no fabricated baseline.
        Probe();
        store?.Track(this);
    }

    /// <summary>The captured immutable value; inside a tracking context it registers the dependency.
    /// A failed last probe throws the located fault so dependents enter the pure-failure path (R1).</summary>
    public T Value
    {
        get
        {
            if (fault != null) throw fault;
            return cache.Value;
        }
    }

    /// <summary>True while the last probe succeeded; the display side keeps the previous capture.</summary>
    public bool IsCurrent => fault == null;
    public Exception? Fault => fault;

    void IUiExternalProbe.Probe() => Probe();

    /// <summary>Called by the host before evaluating any synchronization skip, and by presentation
    /// synchronization. Cheap: one version read; recaptures only on a forward version. Never throws.</summary>
    internal void Probe()
    {
        runtime.VerifyAccess();
        try
        {
            // PATCH1 item 4 (ruling 4): the version read runs directly; an exception propagates into the
            // pure-failure channel below. A failure NEVER clears the fault, never reports "unchanged" and
            // never touches the retained value. "fault = null" only ever runs on a SUCCESSFUL read.
            long next = readVersion();
            object? identity = sourceIdentity?.Invoke();
            // Version equality is not enough when an identity provider exists: an equal version with a
            // DIFFERENT source identity forces a re-capture (spec: "含 source 身份相等").
            bool identityMoved = sourceIdentity != null && !ReferenceEquals(lastIdentity, identity);
            if (probed && next == version && !identityMoved) { fault = null; return; }
            T captured = captureImmutable();
            version = next;
            lastIdentity = identity;
            probed = true;
            bool same = equal(lastCaptured, captured);
            lastCaptured = captured;
            // Value unchanged: re-read happened, nothing is dirtied (no second authority, no fake "new").
            if (!same) cache.Value = captured; // Publishes on the owner runtime and dirties only dependents.
            fault = null;
        }
        catch (Exception error) when (!(error is OutOfMemoryException))
        {
            fault = new UiReactiveFault("external-snapshot", "probe", "Retry after the source recovers", error);
        }
    }

    /// <summary>Explicit invalidation: the next probe re-reads regardless of the version.</summary>
    public void Invalidate()
    {
        runtime.VerifyAccess();
        probed = false;
    }

    public void Dispose() { store?.Release(this); }
}
