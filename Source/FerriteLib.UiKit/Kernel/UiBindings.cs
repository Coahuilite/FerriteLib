using System;
using System.Collections.Generic;

namespace FerriteLib.UiKit.Kernel;

/// <summary>
/// Explicit typed binding registry. Every binding is registered with a concrete <c>T</c>; all
/// widget access is generic, so type mismatches surface at Host creation time rather than Draw.
/// <para>
/// This is also the notification side: every key carries a monotonic revision and an invalidation class,
/// and <see cref="NotifyChanged"/> is the one entry point a consumer calls when its authoritative model
/// moved. Ordinary getters retain that announcement contract; explicit tracked registrations additionally
/// derive dependencies from connected sources and synchronize projected presentation values/options.
/// Neither path polls arbitrary business objects. The engine folds announcements at arrangement boundaries.
/// </para>
/// </summary>
public sealed partial class UiBindings : IUiBindingAccess
{
    public UiBindings BindingOwner => this;
    internal void PublishOptionHelp(UiValueEndpoint endpoint, UiNode node, string binding, string helpRef)
        => RunOperation(() =>
        {
            ValueDescriptor descriptor = values[binding];
            long stamp = descriptor.OptionHelpStamp;
            string current = endpoint.Read<string>();
            if (descriptor.OptionHelpStamp != stamp || !values.TryGetValue(binding, out ValueDescriptor? currentDescriptor)
                || !ReferenceEquals(descriptor, currentDescriptor)) return;
            if (!string.Equals(current, helpRef, StringComparison.Ordinal))
            {
                if (!endpoint.TryWrite(helpRef)) throw new InvalidOperationException("Option help output is no longer writable: '" + binding + "'.");
                // A nested publisher/write takes precedence, even for the same topic.
                if (descriptor.OptionHelpStamp != stamp + 1) return;
                if (!string.Equals(endpoint.Read<string>(), helpRef, StringComparison.Ordinal)) return;
                if (descriptor.OptionHelpStamp != stamp + 1) return;
            }
            descriptor.OptionHelpStamp++;
            descriptor.OptionHelpPublisher = new WeakReference<UiNode>(node);
            node.OptionHelpOwner = this;
            node.OptionHelpEndpoint = endpoint;
            node.OptionHelpBind = binding;
            node.OptionHelpRef = helpRef;
            if (!node.Owner.IsActive) Widgets.OptionHelp.Release(node);
        });

    internal void ReleaseOptionHelp(UiValueEndpoint endpoint, UiNode node, string binding, string helpRef)
    {
        bool Owns(ValueDescriptor descriptor) => values.TryGetValue(binding, out ValueDescriptor? currentDescriptor)
            && ReferenceEquals(currentDescriptor, descriptor) && descriptor.OptionHelpPublisher != null
            && descriptor.OptionHelpPublisher.TryGetTarget(out UiNode? publisher) && ReferenceEquals(node, publisher);
        if (!values.TryGetValue(binding, out ValueDescriptor? descriptor) || !Owns(descriptor)) return;
        RunOperation(() =>
        {
            string current = endpoint.Read<string>();
            // Getters/notifications may invoke consumer code. Recheck actual publisher after reading.
            if (!Owns(descriptor)) return;
            descriptor.OptionHelpPublisher = null;
            if (string.Equals(current, helpRef, StringComparison.Ordinal) && !endpoint.TryWrite(""))
                throw new InvalidOperationException("Option help output is no longer writable: '" + binding + "'.");
        });
    }
    internal static UiBindings OwnerOf(IUiBindingAccess reader) =>
        reader.BindingOwner ?? throw new InvalidOperationException("IUiBindingAccess must identify its current BindingOwner; forwarding without the backing capabilities cannot preserve tracked presentation or DisplayOnly.");
    internal static void VerifyReaderKey(IUiBindingAccess reader, string key, UiBindingRole role)
    {
        if (key.Length == 0 || (role != UiBindingRole.Value && role != UiBindingRole.Choices)) return;
        UiBindings owner = OwnerOf(reader);
        UiBindings? endpointOwner = null;
        if (role == UiBindingRole.Value && reader.TryValue(key, out UiValueEndpoint? value))
            endpointOwner = value!.Owner;
        else if (role == UiBindingRole.Choices)
            endpointOwner = reader.Choices(key).Owner;
        if (endpointOwner != null && !ReferenceEquals(endpointOwner, owner))
            throw new InvalidOperationException("Binding endpoint '" + key + "' does not belong to the reader's current BindingOwner. Forward endpoints and capabilities from the same backing.");
    }

    /// <summary>
    /// The value-binding key the layout engine reads to decide which <c>Tab</c>-attributed elements are
    /// visible. The engine used to hard-read this magic string out of consumer-supplied bindings without
    /// ever declaring it, so a consumer had to guess the spelling and a wrong guess was a silently
    /// invisible page (US→FL round 1, P4). Register it as a <c>string</c> value binding; a consumer that
    /// never registers it is not broken — <c>Tab</c> simply reads as no active tab, as before.
    /// </summary>
    public const string ActiveTabBind = "active-tab";
    private abstract class ValueDescriptor
    {
        // Output ownership is binding-local, never process-wide. A write/announcement (even the same
        // value) invalidates an old option publisher; weak identity cannot keep its Host alive.
        public long OptionHelpStamp;
        public WeakReference<UiNode>? OptionHelpPublisher;
        public abstract Type ValueType { get; }
        public abstract bool CanWrite { get; }
        public bool Tracked;
        public Func<object?, object?, bool>? Equal;
        public abstract object? GetBoxed();
        public abstract void SetBoxed(object? value);
    }

    private sealed class ValueDescriptor<T> : ValueDescriptor
    {
        private readonly Func<T> get;
        private readonly Action<T>? set;

        public ValueDescriptor(Func<T> get, Action<T>? set)
        {
            this.get = get ?? throw new ArgumentNullException(nameof(get));
            this.set = set;
        }

        public override Type ValueType => typeof(T);

        public override bool CanWrite => set != null;

        public override object? GetBoxed() => get();

        public override void SetBoxed(object? value)
        {
            if (set == null)
            {
                throw new InvalidOperationException("Binding is read-only and cannot be set.");
            }

            set((T)value!);
        }
    }

    private abstract class OptionsDescriptor
    {
        public bool Tracked;
        public Func<object?, object?, bool>? Equal;
        public abstract Type ItemType { get; }
        public abstract object GetListBoxed();
        public abstract object CaptureBoxed();
        public abstract IReadOnlyList<object?> ReadPrefix(object list, int maximum, out int count);

        /// <summary>The value type those choices declare, or null when this is not a choices list.</summary>
        public virtual Type? ChoiceValueType => null;
public virtual IReadOnlyList<UiChoice<object?>> ChoicePrefix(object list,int maximum,out int count){count=0;throw new InvalidOperationException("This binding is not a choice source.");}
    public virtual IReadOnlyList<UiChoice<object?>> Choices(object list) => throw new InvalidOperationException("This binding is not a choice source.");

        // FL09-CLOSED-DROPDOWN: optional cheap closed-state probes over an ALREADY-CAPTURED representation.
        // Descriptors that cannot answer cheaply keep returning false; the caller then reads the full list,
        // which is the verbatim pre-Wave-2A behavior.
        public virtual bool TryCountFromCaptured(object captured, out int count) { count = 0; return false; }
        public virtual bool TrySummaryFromCaptured(object captured, object? current, IUiTranslation translation, out UiChoiceSummary summary)
        {
            summary = default;
            return false;
        }
    }

    private sealed class OptionsDescriptor<T> : OptionsDescriptor
    {
        private readonly Func<IReadOnlyList<T>> get;

        public OptionsDescriptor(Func<IReadOnlyList<T>> get)
        {
            this.get = get ?? throw new ArgumentNullException(nameof(get));
        }

        public override Type ItemType => typeof(T);

        public override object GetListBoxed() => get();
        public override object CaptureBoxed() => new List<T>(get()).AsReadOnly();
        public override IReadOnlyList<object?> ReadPrefix(object list, int maximum, out int count)
        {
            IReadOnlyList<T> current = (IReadOnlyList<T>)list;
            count = current.Count;
            var prefix = new List<object?>(Math.Min(maximum, count));
            for (int i = 0; i < Math.Min(maximum, count); i++) prefix.Add(current[i]);
            return prefix.AsReadOnly();
        }
    }

    private abstract class ActionDescriptor
    {
        public abstract Type PayloadType { get; }
        public abstract void InvokeBoxed(object? payload);
    }

    private sealed class ActionDescriptor<T> : ActionDescriptor
    {
        private readonly Action<T> action;

        public ActionDescriptor(Action<T> action)
        {
            this.action = action ?? throw new ArgumentNullException(nameof(action));
        }

        public override Type PayloadType => typeof(T);

        public override void InvokeBoxed(object? payload) => action((T)payload!);
    }

    private sealed class CommandDescriptor
    {
        public CommandDescriptor(Action action, Func<bool>? canExecute)
        {
            Action = action ?? throw new ArgumentNullException(nameof(action));
            CanExecute = canExecute;
        }

        public Action Action { get; }

        /// <summary>Null means "no predicate": a registered command runs whenever it is invoked.</summary>
        public Func<bool>? CanExecute { get; }
    }

    private readonly Dictionary<string, ValueDescriptor> values = new(StringComparer.Ordinal);
    private readonly Dictionary<string, OptionsDescriptor> options = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ActionDescriptor> actions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CommandDescriptor> commands = new(StringComparer.Ordinal);
    private readonly HashSet<UiBindingPresentation> presentations = new();
    internal void AttachPresentation(UiBindingPresentation value) => presentations.Add(value);
    internal void DetachPresentation(UiBindingPresentation value) => presentations.Remove(value);
    // Unenrolled value/option reads retain their original synchronization call conditions.
    // Command predicates keep the separate immediate eligibility path in CanRun/Draw.
    private bool? ordinaryReads;
    internal bool HasOrdinaryReads
    {
        get
        {
            if (ordinaryReads.HasValue) return ordinaryReads.Value;
            foreach (var value in values.Values) if (!value.Tracked) { ordinaryReads = true; return true; }
            foreach (var option in options.Values) if (!option.Tracked) { ordinaryReads = true; return true; }
            ordinaryReads = false; return false;
        }
    }
    internal bool ContainsBinding(string key) => values.ContainsKey(key) || options.ContainsKey(key) || actions.ContainsKey(key) || commands.ContainsKey(key);
    internal bool IsTrackedValue(string key) => values.TryGetValue(key, out ValueDescriptor? value) && value.Tracked;
    internal long CompletedOperationRevision { get; private set; }
    // Registration lifetime, independent of business value/choice notifications. A direct
    // reader's typed endpoint validation can only change when its registration set changes.
    internal long RegistrationRevision { get; private set; }
    internal void RemoveItemBinding(string key)
    {
        Reactive.AssertWritable();
        RegistrationRevision++;
        trackedReads = null; ordinaryReads = null;
        values.Remove(key); options.Remove(key); actions.Remove(key); commands.Remove(key);
        declaredInvalidation.Remove(key); revisions.Remove(key);
        foreach (var view in presentations) view.Forget(key);
    }

    // The notification side. declaredInvalidation is what each key says an announcement of it means;
    // a key with no entry answers UiInvalidation.Everything. revisions is the monotonic per-key counter
    // NotifyChanged moves, read through GetRevision.
    private readonly Dictionary<string, UiInvalidation> declaredInvalidation = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> revisions = new(StringComparer.Ordinal);

    public void BindValue<T>(
        string binding, Func<T> get, Action<T> set, UiInvalidation invalidates = UiInvalidation.Everything)
    {
        if (binding == null) throw new ArgumentNullException(nameof(binding));
        if (get == null) throw new ArgumentNullException(nameof(get));
        if (set == null) throw new ArgumentNullException(nameof(set));
        AddValue(binding, new ValueDescriptor<T>(get, set), invalidates);
    }

    public void BindReadOnly<T>(
        string binding, Func<T> get, UiInvalidation invalidates = UiInvalidation.Everything)
    {
        if (binding == null) throw new ArgumentNullException(nameof(binding));
        if (get == null) throw new ArgumentNullException(nameof(get));
        AddValue(binding, new ValueDescriptor<T>(get, null), invalidates);
    }

    public void BindOptions<T>(
        string binding, Func<IReadOnlyList<T>> get, UiInvalidation invalidates = UiInvalidation.Everything)
    {
        if (binding == null) throw new ArgumentNullException(nameof(binding));
        if (get == null) throw new ArgumentNullException(nameof(get));
        if (options.ContainsKey(binding))
        {
            throw new InvalidOperationException($"Duplicate options binding '{binding}'.");
        }

        options.Add(binding, new OptionsDescriptor<T>(get));
        DeclareInvalidation(binding, invalidates);
    }

    public void BindAction<T>(
        string actionBind, Action<T> action, UiInvalidation invalidates = UiInvalidation.Everything)
    {
        if (actionBind == null) throw new ArgumentNullException(nameof(actionBind));
        if (action == null) throw new ArgumentNullException(nameof(action));
        if (actions.ContainsKey(actionBind))
        {
            throw new InvalidOperationException($"Duplicate action binding '{actionBind}'.");
        }

        actions.Add(actionBind, new ActionDescriptor<T>(action));
        DeclareInvalidation(actionBind, invalidates);
    }

    public void BindCommand(
        string actionBind,
        Action action,
        Func<bool>? canExecute = null,
        UiInvalidation invalidates = UiInvalidation.Paint)
    {
        if (actionBind == null) throw new ArgumentNullException(nameof(actionBind));
        if (action == null) throw new ArgumentNullException(nameof(action));
        if (commands.ContainsKey(actionBind))
        {
            throw new InvalidOperationException($"Duplicate command binding '{actionBind}'.");
        }

        commands.Add(actionBind, new CommandDescriptor(action, canExecute));
        DeclareInvalidation(actionBind, invalidates);
    }

    public UiReactiveRuntime Reactive { get; }

    private bool reactiveEnabled;
    public UiBindings() { Reactive = new UiReactiveRuntime(); }
    public UiBindings(UiReactiveRuntime runtime) { Reactive = runtime ?? throw new ArgumentNullException(nameof(runtime)); reactiveEnabled = true; }

    partial void ReportStyleFallback(string path, string kind, string attribute, string supplied, string fallback);

    /// <summary>Explicit opt-in; ordinary bindings retain their original live getter contract.</summary>
    public void BindTracked<T>(string key, Func<T> get, Action<T>? set = null, Func<T, T, bool>? equal = null)
    {
        if (key == null) throw new ArgumentNullException(nameof(key));
        Reactive.VerifyAccess(); reactiveEnabled = true;
        Func<object?, object?, bool>? compare = equal == null ? ScalarEquality<T>() : (a, b) => equal((T)a!, (T)b!);
        AddValue(key, new ValueDescriptor<T>(get, set) { Tracked = true, Equal = compare }, UiInvalidation.Everything);
    }

    private static Func<object?, object?, bool>? ScalarEquality<T>()
    {
        // Only the already-approved scalar policies; arbitrary Equals/reference/deep defaults remain undecided.
        if (typeof(T) == typeof(int)) return (a, b) => (int)a! == (int)b!;
        if (typeof(T) == typeof(bool)) return (a, b) => (bool)a! == (bool)b!;
        if (typeof(T) == typeof(string)) return (a, b) => string.Equals((string?)a, (string?)b, StringComparison.Ordinal);
        return null;
    }

    /// <summary>Pure options projection. Copies the outer list during tracking; projected items must be
    /// immutable presentation values, not live mutable business objects. Item equality is explicit.</summary>
    public void BindTrackedOptions<T>(string key, Func<IReadOnlyList<T>> get, Func<T, T, bool> equal)
    {
        if (key == null) throw new ArgumentNullException(nameof(key));
        if (get == null) throw new ArgumentNullException(nameof(get));
        if (equal == null) throw new ArgumentNullException(nameof(equal));
        Reactive.VerifyAccess();
        if (options.ContainsKey(key)) throw new InvalidOperationException($"Duplicate options binding '{key}'.");
        var descriptor = new OptionsDescriptor<T>(get) { Tracked = true };
        descriptor.Equal = (a, b) =>
        {
            var left = (IReadOnlyList<T>)a!; var right = (IReadOnlyList<T>)b!;
            if (left.Count != right.Count) return false;
            for (int i = 0; i < left.Count; i++) if (!equal(left[i], right[i])) return false;
            return true;
        };
        options.Add(key, descriptor); reactiveEnabled = true;
        DeclareInvalidation(key, UiInvalidation.Everything);
    }

    public IDisposable BeginOperation()
    {
        reactiveEnabled = true;
        IDisposable batch = Reactive.Batch();
        UiBindingPresentation? previous = presentation;
        presentation = null;
        return new UiReactiveScope(() => { try { batch.Dispose(); } finally { presentation = previous; CompletedOperationRevision++; } });
    }
    internal void RunOperation(Action action) => RunOperation(() => { action(); return true; });
    private T RunOperation<T>(Func<T> action, string? operation = null, string? binding = null)
    {
        if (!reactiveEnabled)
        {
            UiReactiveRuntime.Current?.AssertWritable();
            try { return action(); }
            finally { CompletedOperationRevision++; }
        }
        IDisposable scope = BeginOperation();
        T result;
        try { result = action(); }
        catch (Exception businessFailure)
        {
            try { scope.Dispose(); }
            catch (Exception responseFailure)
            {
                throw new AggregateException("Business operation and its response drain both failed. Neither is retried.", businessFailure, responseFailure);
            }
            throw businessFailure is UiReactiveFault or UiRequestFailure ? businessFailure : new UiRequestFailure(businessFailure, operation, binding);
        }
        scope.Dispose();
        return result;
    }

    public UiBindingPresentation CreatePresentation() { reactiveEnabled = true; return new(this); }
    internal UiBindingPresentation? CreateHostPresentation(string owner) => reactiveEnabled ? new UiBindingPresentation(this, owner) : null;
    private UiBindingPresentation? presentation;
    internal sealed class DisplayScope : IDisposable
    {
        private readonly UiBindings bindings;
        private readonly DisplayScope? previous;
        internal UiReactiveFault? Fault;
        internal DisplayScope(UiBindings bindings) { this.bindings = bindings; previous = bindings.displayScope; bindings.displayScope = this; }
        public void Dispose() { bindings.displayScope = previous; }
    }
    private DisplayScope? displayScope;
    internal DisplayScope DisplayOnly() => new(this);
    internal void NoteDisplayFault(UiReactiveFault fault) { if (displayScope != null) displayScope.Fault = fault; }
    internal void PreparePresentation(string key) { if (UsesPresentation) presentation!.Prepare(key); }
    internal void PrepareAllPresentation() { if (UsesPresentation) presentation!.PrepareAll(); }
    // A graph evaluation is a business/derived read even if external application occurs inside Draw.
    // Only ordinary presentation consumers use the frozen view; responses never observe stale UI input.
    private bool UsesPresentation => presentation != null && Reactive.Observer == null;
    internal IDisposable UsePresentation(UiBindingPresentation? value)
    {
        UiBindingPresentation? previous = presentation;
        presentation = value;
        return new UiReactiveScope(() => presentation = previous);
    }
    private Dictionary<string, UiTrackedBindingRead>? trackedReads;
    internal Dictionary<string, UiTrackedBindingRead> TrackedReads()
    {
        if (trackedReads != null) return trackedReads;
        var reads = new Dictionary<string, UiTrackedBindingRead>(StringComparer.Ordinal);
        foreach (var item in values) if (item.Value.Tracked)
            reads.Add("value:" + item.Key, new UiTrackedBindingRead(item.Key, item.Value.GetBoxed, item.Value.Equal));
        foreach (var item in options) if (item.Value.Tracked)
            reads.Add("options:" + item.Key, new UiTrackedBindingRead(item.Key, () => item.Value.CaptureBoxed(), item.Value.Equal));
        return trackedReads = reads;
    }
    private object? ReadValue(string key, ValueDescriptor descriptor)
    {
        if (!descriptor.Tracked) return descriptor.GetBoxed();
        Reactive.VerifyAccess();
        if (UsesPresentation) return presentation!.Read("value:" + key, displayScope != null);
        using IDisposable pure = Reactive.Pure();
        return descriptor.GetBoxed();
    }

    private object ReadOptions(string key, OptionsDescriptor descriptor)
    {
        if (!descriptor.Tracked) return descriptor.GetListBoxed();
        Reactive.VerifyAccess();
        if (UsesPresentation) return presentation!.Read("options:" + key)!;
        using IDisposable pure = Reactive.Pure();
        return descriptor.CaptureBoxed();
    }

    public T Get<T>(string binding)
    {
        if (!TryGetValueDescriptor(binding, out ValueDescriptor? descriptor))
        {
            throw new KeyNotFoundException($"No value binding registered for '{binding}'.");
        }

        EnsureType<T>(descriptor!.ValueType, binding, "value");
        return (T)ReadValue(binding, descriptor)!;
    }

    public bool TryGet<T>(string binding, out T value)
    {
        if (!values.TryGetValue(binding, out ValueDescriptor? descriptor))
        {
            value = default!;
            return false;
        }

        EnsureType<T>(descriptor!.ValueType, binding, "value");
        value = (T)ReadValue(binding, descriptor)!;
        return true;
    }

    /// <summary>
    /// The probe <see cref="IUiBindingAccess.TryGetBool"/> documents: a missing key and a key bound to another
    /// type are both "not resolved", because the caller here is a per-frame visibility query rather than
    /// a caller that knows what it bound.
    /// </summary>
    public bool TryGetBool(string key, out bool value)
    {
        if (key == null) throw new ArgumentNullException(nameof(key));
        if (values.TryGetValue(key, out ValueDescriptor? descriptor) && descriptor!.ValueType == typeof(bool))
        {
            value = (bool)ReadValue(key, descriptor)!;
            return true;
        }

        value = false;
        return false;
    }

    public void Set<T>(string binding, T value) => RunOperation(() => { SetCore(binding, value); return true; }, "Set", binding);

    private void SetCore<T>(string binding, T value)
    {
        if (!TryGetValueDescriptor(binding, out ValueDescriptor? descriptor))
        {
            throw new KeyNotFoundException($"No value binding registered for '{binding}'.");
        }

        EnsureType<T>(descriptor!.ValueType, binding, "value");
        descriptor.OptionHelpPublisher = null;
        descriptor.OptionHelpStamp++;
        descriptor.SetBoxed(value);
    }

    /// <summary>
    /// The read side of <see cref="Set{T}"/>: a bind registered through <see cref="BindReadOnly{T}"/>
    /// answers false, a key nobody bound answers false (the conservative answer for "may this write?"),
    /// and a null key throws like the rest of the surface.
    /// </summary>
    public bool IsWritable(string binding)
    {
        if (binding == null) throw new ArgumentNullException(nameof(binding));
        return values.TryGetValue(binding, out ValueDescriptor? descriptor) && descriptor!.CanWrite;
    }

    public IReadOnlyList<T> GetOptions<T>(string binding)
    {
        if (!options.TryGetValue(binding, out OptionsDescriptor? descriptor))
        {
            throw new KeyNotFoundException($"No options binding registered for '{binding}'.");
        }

        if (descriptor!.ItemType != typeof(T))
        {
            // FL-23: the throw already names the wrong element type, but a consumer that catches it keeps
            // rendering a degraded control with nothing on the library's audit surface to explain why. The
            // refusal is unchanged; what is added is that it is REPORTED, once per distinct mismatch, on the
            // same fail-soft channel the appearance and overflow findings use (FL-21/FL-22).
            ReportStyleFallback(
                binding, "binding", "OptionsBind", descriptor.ItemType.Name, typeof(T).Name);
            throw new InvalidOperationException(
                $"Options binding '{binding}' is '{descriptor.ItemType.Name}', not '{typeof(T).Name}'.");
        }

        return (IReadOnlyList<T>)ReadOptions(binding, descriptor);
    }
internal bool TryGetTypedValue(string key, out object? value)
    {
        if (key == null) throw new ArgumentNullException(nameof(key));
        if (values.TryGetValue(key, out ValueDescriptor? descriptor))
        {
            value = ReadValue(key, descriptor!);
            return true;
        }

        value = null;
        return false;
    }
internal bool AcceptsValue(string key, object? value)
    {
        if (key == null) throw new ArgumentNullException(nameof(key));
        return values.TryGetValue(key, out ValueDescriptor? descriptor) && Accepts(descriptor!.ValueType, value);
    }
internal bool TrySetTypedValue(string key, object? value) => RunOperation(() => TrySetTypedValueCore(key, value), "Set", key);

    private bool TrySetTypedValueCore(string key, object? value)
    {
        if (key == null) throw new ArgumentNullException(nameof(key));
        if (!values.TryGetValue(key, out ValueDescriptor? descriptor) || !descriptor!.CanWrite) return false;
        if (!Accepts(descriptor.ValueType, value)) return false;
        descriptor.OptionHelpPublisher = null;
        descriptor.OptionHelpStamp++;
        descriptor.SetBoxed(value);
        return true;
    }

    /// <summary>Copies only the requested actual options prefix, without erasing or walking the entire list.</summary>
    internal bool TryReadObservationOptions(string key, int maximum, out IReadOnlyList<object?> prefix, out int count)
    {
        if (options.TryGetValue(key, out OptionsDescriptor? descriptor))
        {
            // Bounded observation must not copy/erase an entire current list merely to read its prefix.
            // Inside a presentation use the already frozen list; outside it evaluate the same pure getter
            // and read only Count plus the requested indices. Getter-side projection work belongs to its author.
            using IDisposable? pure = descriptor.Tracked && !UsesPresentation ? Reactive.Pure() : null;
            object list = descriptor.Tracked && UsesPresentation ? ReadOptions(key, descriptor) : descriptor.GetListBoxed();
            prefix = descriptor.ReadPrefix(list, maximum, out count);
            return true;
        }
        prefix = Array.Empty<object?>();
        count = 0;
        return false;
    }

    /// <summary>
    /// The whole acceptance rule, in one place: null is a value of the declared type only where the declared
    /// type is a reference type or a nullable value type, and any other value must be an instance of that type
    /// (unwrapped for nullables, whose boxed form is the underlying value).
    /// </summary>
    private static bool Accepts(Type declared, object? value)
    {
        Type? underlying = Nullable.GetUnderlyingType(declared);
        if (value == null) return !declared.IsValueType || underlying != null;
        return (underlying ?? declared).IsInstanceOfType(value);
    }

    public void Invoke<T>(string actionBind, T payload) => RunOperation(() => { InvokeCore(actionBind, payload); return true; }, "Invoke", actionBind);

    private void InvokeCore<T>(string actionBind, T payload)
    {
        if (!actions.TryGetValue(actionBind, out ActionDescriptor? descriptor))
        {
            throw new KeyNotFoundException($"No action binding registered for '{actionBind}'.");
        }

        if (descriptor!.PayloadType != typeof(T))
        {
            // FL-23, the same silence one member over: an action payload read as the wrong type is refused
            // and now also reported, so a caught exception is still visible to whoever reads the audit.
            ReportStyleFallback(
                actionBind, "binding", "ActionBind", descriptor.PayloadType.Name, typeof(T).Name);
            throw new InvalidOperationException(
                $"Action binding '{actionBind}' expects '{descriptor.PayloadType.Name}', not '{typeof(T).Name}'.");
        }

        descriptor.InvokeBoxed(payload);
    }

    /// <summary>
    /// Runs the command only when it may run. The disabled answer is the owner's declaration, so it is a
    /// no-op here and not an exception - but it is enforced on the execution path, which is what keeps a
    /// control that forgot to ask from firing a command its owner has taken away.
    /// </summary>
    public void Invoke(string actionBind) => RunOperation(() => { InvokeCore(actionBind); return true; }, "Invoke", actionBind);

    private void InvokeCore(string actionBind)
    {
        if (!commands.TryGetValue(actionBind, out CommandDescriptor? descriptor))
        {
            throw new KeyNotFoundException($"No command binding registered for '{actionBind}'.");
        }

        if (!CanRun(descriptor!)) return;
        descriptor!.Action();
    }

    /// <summary>
    /// The veto the disabled decision consults. A registered command with no predicate is executable; one
    /// with a predicate follows it; a key with no command binding answers true so an action-bound or
    /// value-bound element is never mistaken for a disabled command.
    /// </summary>
    public bool CanExecute(string actionBind)
    {
        if (actionBind == null) throw new ArgumentNullException(nameof(actionBind));
        return !commands.TryGetValue(actionBind, out CommandDescriptor? descriptor) || CanRun(descriptor!);
    }

    /// <summary>
    /// Existence AND executability in one answer, for the caller that must not throw: the Cancel ladder asks a
    /// declared key whether it names a command it can run now, and a key nobody bound is one more rung to
    /// climb past rather than an exception to recover from. <see cref="CanExecute"/> cannot serve this read
    /// because it answers true for an unbound key on purpose, and <see cref="Invoke(string)"/> cannot because
    /// it throws for one.
    /// </summary>
    public bool TryInvokeCommand(string actionBind) => RunOperation(() => TryInvokeCommandCore(actionBind), "TryInvokeCommand", actionBind);

    private bool TryInvokeCommandCore(string actionBind)
    {
        if (actionBind == null) throw new ArgumentNullException(nameof(actionBind));
        if (!commands.TryGetValue(actionBind, out CommandDescriptor? descriptor)) return false;
        if (!CanRun(descriptor!)) return false;

        descriptor!.Action();
        return true;
    }

    private bool CanRun(CommandDescriptor descriptor)
    {
        // Qualification is an immediate read, not a business operation or a presentation refresh.
        UiBindingPresentation? previous = presentation;
        presentation = null;
        try { return descriptor.CanExecute == null || descriptor.CanExecute(); }
        finally { presentation = previous; }
    }

    public int GetRevision(string key)
    {
        if (key == null) throw new ArgumentNullException(nameof(key));
        return revisions.TryGetValue(key, out int revision) ? revision : 0;
    }

    public UiInvalidation GetInvalidation(string key)
    {
        if (key == null) throw new ArgumentNullException(nameof(key));
        return declaredInvalidation.TryGetValue(key, out UiInvalidation invalidates)
            ? invalidates
            : UiInvalidation.Everything;
    }

    /// <summary>
    /// Moves each named key's revision. Repeating a key before the engine's next commit only moves the
    /// counter further - the commit compares a revision once and marks the declaring node at most once -
    /// so a consumer that announces generously cannot multiply work.
    /// </summary>
    public void NotifyChanged(params string[] keys)
    {
        if (keys == null) throw new ArgumentNullException(nameof(keys));
        for (int i = 0; i < keys.Length; i++)
        {
            string key = keys[i];
            if (string.IsNullOrEmpty(key))
            {
                throw new ArgumentException(
                    "NotifyChanged needs a binding key per entry; entry " + i + " is null or empty.", nameof(keys));
            }

            revisions[key] = (revisions.TryGetValue(key, out int revision) ? revision : 0) + 1;
            if (values.TryGetValue(key, out ValueDescriptor? descriptor))
            {
                descriptor.OptionHelpPublisher = null;
            }
        }
    }

    public void ValidateValue<T>(string binding, string elementPath)
    {
        if (!TryGetValueDescriptor(binding, out ValueDescriptor? descriptor))
        {
            throw new InvalidOperationException($"Required value binding '{binding}' is missing at '{elementPath}'.");
        }

        EnsureType<T>(descriptor!.ValueType, binding, "value");
    }

    public void ValidateOptions<T>(string binding, string elementPath)
    {
        if (!options.TryGetValue(binding, out OptionsDescriptor? descriptor))
        {
            // A5 (0.7): when the SAME key is registered as a value the "missing" message names the
            // wrong cause - BindReadOnly<IReadOnlyList<T>> compiles, passes value validation, and
            // then the dropdown creation blames an options table nobody ever claimed to write
            // (found by the demo mod 2026-09-16). Explain the category error and name the fix.
            // Diagnose only: no value registration is ever coerced into an options one.
            if (values.TryGetValue(binding, out ValueDescriptor? valueDescriptor))
            {
                throw new InvalidOperationException(
                    $"Required options binding '{binding}' is missing at '{elementPath}': the same key is registered as a {(valueDescriptor!.CanWrite ? "writable" : "read-only")} value of type '{valueDescriptor.ValueType.Name}', not as options. Register the option list with BindOptions<{valueDescriptor.ValueType.Name}>('{binding}', ...).");
            }

            throw new InvalidOperationException($"Required options binding '{binding}' is missing at '{elementPath}'.");
        }

        if (descriptor!.ItemType != typeof(T))
        {
            throw new InvalidOperationException(
                $"Options binding '{binding}' at '{elementPath}' is '{descriptor.ItemType.Name}', not '{typeof(T).Name}'.");
        }
    }

    public void ValidateAction<T>(string actionBind, string elementPath)
    {
        if (!actions.TryGetValue(actionBind, out ActionDescriptor? descriptor))
        {
            throw new InvalidOperationException($"Required action binding '{actionBind}' is missing at '{elementPath}'.");
        }

        if (descriptor!.PayloadType != typeof(T))
        {
            throw new InvalidOperationException(
                $"Action binding '{actionBind}' at '{elementPath}' expects '{descriptor.PayloadType.Name}', not '{typeof(T).Name}'.");
        }
    }

    public void ValidateCommand(string actionBind, string elementPath)
    {
        if (!commands.TryGetValue(actionBind, out _))
        {
            throw new InvalidOperationException($"Required command binding '{actionBind}' is missing at '{elementPath}'.");
        }
    }

    private void AddValue(string binding, ValueDescriptor descriptor, UiInvalidation invalidates)
    {
        if (values.ContainsKey(binding))
        {
            throw new InvalidOperationException($"Duplicate value binding '{binding}'.");
        }

        values.Add(binding, descriptor);
        DeclareInvalidation(binding, invalidates);
    }

    private void DeclareInvalidation(string key, UiInvalidation invalidates)
    {
        RegistrationRevision++;
        trackedReads = null; ordinaryReads = null;
        declaredInvalidation[key] = invalidates;
    }

    private bool TryGetValueDescriptor(string binding, out ValueDescriptor? descriptor)
    {
        return values.TryGetValue(binding, out descriptor);
    }

    private static void EnsureType<T>(Type actual, string binding, string kind)
    {
        if (actual != typeof(T))
        {
            throw new InvalidOperationException(
                $"Binding '{binding}' ({kind}) is '{actual.Name}', not '{typeof(T).Name}'.");
        }
    }
}

// An explicit request has ended; a subsequent click is a new request, not automatic callback recovery.
internal sealed class UiRequestFailure : InvalidOperationException
{
    internal UiInteractionTarget? Target { get; }
    internal string? Operation { get; }
    internal string? Binding { get; }
    internal UiRequestFailure(Exception cause, string? operation = null, string? binding = null)
        : base("Explicit UI request failed. Applied business writes remain applied; a new request uses current qualification.", cause)
    { Operation = operation; Binding = binding; }
    internal UiRequestFailure(UiInteractionTarget target, Exception cause)
        : base("Interaction request failed for node '" + target.Node + "', target '" + target.TargetScope + "'. Side effects may already have occurred; the request is not retried.", cause)
    { Target = target; }
}
