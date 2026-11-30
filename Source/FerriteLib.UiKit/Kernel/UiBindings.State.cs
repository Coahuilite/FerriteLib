using System;
using System.Collections.Generic;

namespace FerriteLib.UiKit.Kernel;
/// <summary>
/// Public-unstable (FL09-STATE-SIGNAL / FL09-WAVE2A-TIER). One-line factory methods that create a state
/// signal on this bindings' own reactive runtime and register it as a tracked binding in the same call.
/// The binding key joins the dirty-dependency tracking automatically; consumers never hand-write
/// NotifyChanged for these paths. Pure construction injection only: no reflection, no container.
/// </summary>
public sealed partial class UiBindings
{
    private readonly List<IUiExternalProbe> externalSnapshots = new List<IUiExternalProbe>();

    /// <summary>Mutable tracked value bound directly to this key (the UI's Set path writes through).</summary>
    public UiState<T> State<T>(string key, T initial, Func<T, T, bool>? equal = null)
    {
        if (key == null) throw new ArgumentNullException(nameof(key));
        UiState<T> state = Store.State(initial, equal);
        BindTracked(key, () => state.Value, v => state.Value = v);
        return state;
    }

    /// <summary>Read-only tracked derivation registered under the key; recomputes only when actually-read
    /// upstream sources moved (R1 pure-failure cache applies).</summary>
    public UiComputed<T> Computed<T>(string key, Func<T> read)
    {
        if (key == null) throw new ArgumentNullException(nameof(key));
        UiComputed<T> computed = Store.Computed(read);
        BindTracked(key, () => computed.Value);
        return computed;
    }

    /// <summary>Read-only tracked snapshot of an external source. The host probes the version independently
    /// before any synchronization-skip decision; a forward version re-reads, failures become pure failures.</summary>
    public UiExternalSnapshot<T> Snapshot<T>(string key, Func<long> readVersion, Func<T> captureImmutable, Func<T, T, bool>? equal = null, Func<object?>? sourceIdentity = null)
    {
        if (key == null) throw new ArgumentNullException(nameof(key));
        UiExternalSnapshot<T> snapshot = Store.External(readVersion, captureImmutable, equal, sourceIdentity);
        BindTracked(key, () => snapshot.Value);
        externalSnapshots.Add(snapshot);
        return snapshot;
    }

    private UiStateStore? store;
    /// <summary>The bindings' own store on its own runtime; a state graph shared with other hosts means
    /// passing this runtime (or store) explicitly, never a thread-global default.</summary>
    public UiStateStore Store => store ??= new UiStateStore(Reactive);

    internal bool HasClosedModernDomain => reactiveEnabled && !HasOrdinaryReads;

    /// <summary>PATCH1 item 1: true when this page registered external snapshots at all; the modern
    /// track then runs the independent pre-skip version probe even without a closed binding domain.</summary>
    internal bool HasExternalSnapshots => externalSnapshots.Count > 0;

    /// <summary>Runs before any synchronization-skip evaluation (FL09-TIERED): every registered external
    /// snapshot probes its cheap version on the owner context. Never throws; a failure stays inside that
    /// snapshot's pure-failure channel and can never fabricate "unchanged" for the skip decision.</summary>
    internal void ProbeExternalSources()
    {
        if (externalSnapshots.Count == 0) return;
        Reactive.VerifyAccess();
        for (int i = 0; i < externalSnapshots.Count; i++) externalSnapshots[i].Probe();
    }
}

/// <summary>Registration edge for external snapshots so the host probe loop runs without reflection
/// (the public surface stays on UiExternalSnapshot&lt;T&gt;).</summary>
internal interface IUiExternalProbe
{
    void Probe();
}
