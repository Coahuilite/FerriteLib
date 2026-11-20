using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Xml;

namespace FerriteLib.UiKit.Kernel;

/// <summary>
/// The bounded, disposable owner of the library's document half: which file each consumer page came from,
/// which hosts depend on which file, the last valid version of every file, and the candidate/commit
/// discipline that turns "somebody saved an XML file" into "the open windows that read it are showing the
/// new tree".
/// <para>
/// <b>Ownership.</b> The service owns the state, not any window session: a host attaches, and a host that
/// closes detaches, but the last valid version of a document outlives every window that read it. Nothing
/// here is static or process-wide, and everything that grows is capped
/// (<see cref="MaxDocuments"/>, <see cref="MaxDependencies"/>, <see cref="MaxReports"/>).
/// </para>
/// <para>
/// <b>The watcher thread never touches the game.</b> <see cref="Watch"/> arms a <see cref="FileSystemWatcher"/>
/// whose only action is <see cref="Signal"/> - a set insertion under a lock - and the engine, the theme,
/// the business model and every Verse/Unity type are reached only from <see cref="Pump"/>, which the host
/// calls at its own frame boundary. Repeated notifications coalesce into one pending entry per document,
/// and a dropped notification (a watcher buffer overflow, a stopped watcher, a file replaced while the
/// process was not looking) is recovered by <see cref="Reload"/> or <see cref="ReloadAll"/>.
/// </para>
/// <para>
/// <b>Atomicity is per document, across every host that depends on it.</b> One change batch is the set of
/// changes to one document since the last pump: every affected host validates the candidate first, and if
/// any of them refuses it, none of them commits - there is no half-updated batch. A failure in a different
/// document is a different batch and does not block this one.
/// </para>
/// <para>
/// <b>Last-known-good.</b> The external file is preferred; when it does not exist the embedded fallback
/// text travels with the source and is what the host gets. From then on a failed candidate keeps the last
/// accepted version, and the failure is reported once per refusing version.
/// </para>
/// </summary>
public sealed class UiDocumentService : IDisposable
{
    /// <summary>Registered sources one service accepts. A bounded table, not a cache that grows.</summary>
    public const int MaxDocuments = 64;

    /// <summary>Host-to-document dependencies one service accepts.</summary>
    public const int MaxDependencies = 256;

    /// <summary>Reports kept for diagnostics; the list is a ring, not a log.</summary>
    public const int MaxReports = 32;

    /// <summary>Largest document read; a bigger file is refused instead of loaded.</summary>
    public const int MaxDocumentBytes = 1048576;

#if FER_DEV
    private const bool DevBuildAutoWatchDefault = true;
#else
    private const bool DevBuildAutoWatchDefault = false;
#endif

    private readonly object gate = new object();
    private readonly Dictionary<string, DocumentState> documents = new(StringComparer.Ordinal);
    private readonly List<Dependency> dependencies = new();
    private readonly HashSet<DocumentState> activeReloads = new();
    private readonly HashSet<string> pending = new(StringComparer.Ordinal);
    private readonly List<UiReloadReport> reports = new();
    private bool autoWatch;
    private readonly UiReloadPolicy policy;
    private readonly IUiTimeSource timeSource;
    private bool overflowed;
    private bool disposed;
    private long statusRevision;
    /// <summary>Owner-thread source/status change stamp. Includes a repaired unchanged last-good candidate,
    /// so observers can refresh without scanning documents every frame. Watcher callbacks only signal.</summary>
    public long StatusRevision => statusRevision;

    // The scheduler's per-document state: which signals the main thread has observed, when, how many retries
    // a transient read failure has used, and whether a ready commit is deferred for the user's own input.
    // The watcher thread only ever touches the pending set; this table is the main thread's.
    private readonly Dictionary<string, Schedule> schedules = new(StringComparer.Ordinal);

    // Re-arm attempts are made on the frame path, so they are throttled: a document whose directory did
    // not exist yet must get another chance, without stat-ing every registered path once per frame.
    private int reArmCountdown;

    /// <summary>
    /// Test seam, instance-level (never process-wide): the harness forces one host's document <b>commit</b>
    /// to fail, which is the only way to reach the batch rollback - a production commit cannot fail once
    /// every host pre-checked the candidate. Null in production.
    /// <para>
    /// There is deliberately no seam on the pre-check path. A planted prepare fault sat in front of the
    /// host's real pre-check, so hollowing that pre-check out left every lane green; the pre-check branches
    /// now contain only the real host calls, and each one has a lane that reddens when it is removed.
    /// </para>
    /// </summary>
#if FER_TEST
    internal Func<UiHost, string>? DocumentCommitFaultOverride = null;
#endif

    /// <summary>Pumps between re-arm attempts on the frame path.</summary>
    private const int ReArmPumpInterval = 30;

    /// <summary>
    /// Creates the service. <paramref name="autoWatch"/> overrides the build's default: automatic watching
    /// is on by default in <c>FER_DEV</c> builds and off in release builds, and a consumer may switch it
    /// either way at any time through <see cref="AutoWatch"/>. Construction itself starts no thread and
    /// reads no file; <see cref="Add"/> does the first read.
    /// </summary>
    public UiDocumentService(
        bool? autoWatch = null,
        UiReloadPolicy? policy = null,
        IUiTimeSource? timeSource = null)
    {
        this.autoWatch = autoWatch ?? DefaultAutoWatch;
        this.policy = policy ?? UiReloadPolicy.Default;
        this.timeSource = timeSource ?? UiMonotonicTime.Instance;
    }

    /// <summary>
    /// When a signalled file is read and committed: the quiet period that merges a save burst, the bounded
    /// retry after a transient read failure, and the upper bound on deferring to the user's own input.
    /// </summary>
    public UiReloadPolicy Policy => policy;

    /// <summary>
    /// The clock those timings are measured against. Injectable so a lane can drive an hour of editing in a
    /// microsecond; the production source is real time, never the simulation clock.
    /// </summary>
    public IUiTimeSource TimeSource => timeSource;

    /// <summary>
    /// What the scheduler is holding right now. A value, so reading it cannot change what it reports.
    /// <para>
    /// The four numbers are the whole diagnostic: <see cref="UiReloadSchedulerState.Pending"/> work that has
    /// not been read yet, <see cref="UiReloadSchedulerState.Deferred"/> work held back because an attached
    /// host is interacting, <see cref="UiReloadSchedulerState.Retrying"/> work waiting out a transient read
    /// failure, and the age of the oldest held signal. Reading it is the observation the timing contract is
    /// asserted with, instead of source-text assertions.
    /// </para>
    /// </summary>
    public UiReloadSchedulerState SchedulerState
    {
        get
        {
            if (disposed) return new UiReloadSchedulerState(0, 0, 0, 0);

            double now = NowSeconds();
            lock (gate)
            {
                int pendingCount = 0;
                int deferredCount = 0;
                int retryingCount = 0;
                double oldest = 0;
                foreach (Schedule schedule in schedules.Values)
                {
                    if (schedule.Attempted) retryingCount++;
                    else if (schedule.Deferred) deferredCount++;
                    else pendingCount++;

                    double waited = now - schedule.FirstObservedSeconds;
                    if (waited > oldest) oldest = waited;
                }

                return new UiReloadSchedulerState(pendingCount, deferredCount, retryingCount, oldest < 0 ? 0 : oldest);
            }
        }
    }

    /// <summary>
    /// Whether automatic watching is on unless a caller says otherwise: true for an <c>FER_DEV</c> build,
    /// false for a release build. The manual path (<see cref="Reload"/>, <see cref="ReloadAll"/>) is
    /// available in both.
    /// </summary>
    public static bool DefaultAutoWatch => DevBuildAutoWatchDefault;

    /// <summary>
    /// Automatic file watching. Turning it on arms a watcher for every registered document whose directory
    /// exists; turning it off disarms them. The worker thread only posts change signals either way.
    /// </summary>
    public bool AutoWatch
    {
        get => autoWatch;
        set
        {
            EnsureAlive();
            // Deliberately not an early return on an unchanged value: re-setting AutoWatch to true is the
            // documented re-arm after a directory that did not exist yet, so the same value must still do
            // the work. RefreshWatchers arms only the documents that hold no watcher.
            if (autoWatch != value) statusRevision++;
            autoWatch = value;
            RefreshWatchers();
        }
    }

    /// <summary>True once <see cref="Dispose"/> ran.</summary>
    public bool IsDisposed => disposed;

    /// <summary>Registered document sources.</summary>
    public int DocumentCount => documents.Count;

    /// <summary>Attached hosts holding a dependency register.</summary>
    public int DependencyCount => dependencies.Count;

    /// <summary>
    /// Registers one consumer-owned file, reading its first valid version (external file first, embedded
    /// fallback text when the file is absent or unreadable at this point) and arming its watcher when
    /// <see cref="AutoWatch"/> is on.
    /// <para>
    /// Returns false when the service already holds <see cref="MaxDocuments"/> sources - a bound refused
    /// rather than silently ignored. A duplicate <paramref name="source"/> id or an invalid source is a
    /// caller error and throws.
    /// </para>
    /// </summary>
    public bool Add(UiDocumentSource source, string embeddedFallbackXml = "")
        => AddCore(source, embeddedFallbackXml, null);

    /// <summary>Project one full author document into its layout, templates and styles inside the existing
    /// candidate transaction. The pure callback receives exactly the bytes' decoded snapshot. A refusal
    /// keeps the previous definition and source revision; never change business/Host state in this callback.</summary>
    public bool AddProjectedLayout(UiDocumentSource source, string embeddedFallbackXml, Func<string, UiLayoutManifest> project)
    {
        if (source.Kind != UiDocumentKind.Layout) throw new ArgumentException("A layout projection requires a Layout source.", nameof(source));
        return AddCore(source, embeddedFallbackXml, project ?? throw new ArgumentNullException(nameof(project)));
    }

    private bool AddCore(UiDocumentSource source, string embeddedFallbackXml, Func<string, UiLayoutManifest>? project)
    {
        EnsureAlive();
        if (documents.ContainsKey(source.Id))
        {
            throw new ArgumentException("A document source with id '" + source.Id + "' is already registered.", nameof(source));
        }

        if (documents.Count >= MaxDocuments) return false;

        var state = new DocumentState(source, embeddedFallbackXml ?? "", project);
        ReadFirstVersion(state);

        documents.Add(source.Id, state);
        statusRevision++;
        if (autoWatch) Watch(state);
        return true;
    }

    /// <summary>Owner-thread read of the accepted source. Preparation must use this or Host layout inputs,
    /// not reload an embedded copy. Null means an unregistered document, not fallback success.</summary>
    public UiDocumentSnapshot? GetSnapshot(string documentId)
        => documents.TryGetValue(documentId, out DocumentState? state) ? Snapshot(state) : null;

    public IReadOnlyList<UiDocumentSnapshot> Snapshots
    {
        get
        {
            var result = new List<UiDocumentSnapshot>();
            foreach (DocumentState state in documents.Values) result.Add(Snapshot(state));
            return result.AsReadOnly();
        }
    }

    private static UiDocumentSnapshot Snapshot(DocumentState state)
        => new(state.Source, state.GoodVersion, state.GoodText, state.GoodLayout, state.GoodStyle,
            state.Watcher != null, state.LastFailedVersion);

    /// <summary>
    /// Unregisters one source, disarming its watcher. Dependencies that named it are released (their hosts
    /// keep whatever tree they already have). Returns false when the id was never registered.
    /// </summary>
    public bool Remove(string documentId)
    {
        EnsureAlive();
        if (documentId == null || !documents.TryGetValue(documentId, out DocumentState? state)) return false;

        Unwatch(state);
        documents.Remove(documentId);
        statusRevision++;
        lock (gate)
        {
            pending.Remove(documentId);
            schedules.Remove(documentId);
        }

        for (int i = dependencies.Count - 1; i >= 0; i--)
        {
            Dependency dependency = dependencies[i];
            if (!dependency.Names(documentId)) continue;
            dependency.Host.WithdrawStagedReload(dependency, documentId);
            if (string.Equals(dependency.LayoutId, documentId, StringComparison.Ordinal)) dependency.LayoutId = null;
            if (string.Equals(dependency.StyleId, documentId, StringComparison.Ordinal)) dependency.StyleId = null;
            if (dependency.LayoutId == null && dependency.StyleId == null)
            {
                dependencies.RemoveAt(i);
                ClearServiceIfUnbound(dependency.Host);
            }
        }

        return true;
    }

    /// <summary>True when this document currently has an armed watcher.</summary>
    public bool IsWatching(string documentId)
    {
        return !disposed
            && documentId != null
            && documents.TryGetValue(documentId, out DocumentState? state)
            && state.Watcher != null;
    }

    /// <summary>
    /// Posts one change signal for a document. This is the whole watcher thread's job and it is safe from
    /// any thread: it touches one locked set, never Verse, never Unity, never a business object. It returns
    /// false for an unknown id or after <see cref="Dispose"/>, so a late watcher callback cannot resurrect
    /// a disposed service. Repeated signals for one document coalesce into a single pending entry.
    /// <para>
    /// <b>This is the watcher channel and it is debounced.</b> A signal means "the bytes may be in motion",
    /// not "reload now": the quiet period waits for the writes to stop before anything is read, and a later
    /// signal restarts that window (trailing edge). A consumer that wants the file read on this call uses
    /// <see cref="Reload"/>/<see cref="ReloadAll"/> instead - the manual channel, which is immediate.
    /// </para>
    /// </summary>
    public bool Signal(string documentId)
    {
        if (disposed || documentId == null) return false;
        lock (gate)
        {
            if (disposed || !documents.ContainsKey(documentId)) return false;
            pending.Add(documentId);
            return true;
        }
    }

    /// <summary>
    /// True when a signal is waiting to be read - either it has not been observed by a pump yet, or a pump
    /// observed it and its quiet period (or retry interval, or interaction deferral) is still open.
    /// </summary>
    public bool HasPending
    {
        get
        {
            lock (gate)
            {
                return pending.Count > 0 || overflowed || schedules.Count > 0;
            }
        }
    }

    /// <summary>
    /// The main-thread scheduling boundary: takes the watcher's signals, waits out each document's quiet
    /// period, and reads, validates and commits the batches that are due. Called by an attached host at its
    /// own frame start, so the GUI pass that is about to run already sees the new tree and the pass that just
    /// finished was never mutated under itself. The guarantee is per host, not global: this service is one
    /// object shared by every attached host, so a commit driven by the host that pumps first is visible to a
    /// sibling window that has not drawn yet in the same event pass.
    /// <para>
    /// Every timing decision is made against <see cref="TimeSource"/>, never against a frame counter: this
    /// method has no notion of "how many frames have passed". A signal that arrived since the last call
    /// starts (or restarts) that document's quiet window; a document whose window has elapsed is read once
    /// per <see cref="Pump"/>, and a transient read failure is retried no more than
    /// <see cref="UiReloadPolicy.MaxRetryAttempts"/> times before it is reported.
    /// </para>
    /// <para>
    /// <b>Nothing open, nothing read.</b> With no attached host this method observes signals and returns
    /// without reading or parsing anything: there is no timer in this service, so a registered document whose
    /// window is closed is not rebuilt behind the user's back. The next <see cref="Attach"/> resolves the
    /// newest valid content on the explicit path.
    /// </para>
    /// <para>
    /// Safe to call from a consumer as well; it is idempotent when nothing is due. Returns true when at least
    /// one batch committed. Never throws once disposed - a frame path must not introduce an exception into a
    /// GUI pass.
    /// </para>
    /// </summary>
    public bool Pump()
    {
        if (disposed) return false;
        if (autoWatch) AttemptReArm();

        if (dependencies.Count == 0)
        {
            ObserveSignals(NowSeconds());
            return false;
        }

        double now = NowSeconds();
        ObserveSignals(now);

        List<string> due = CollectDue(now);
        bool committed = false;
        for (int i = 0; i < due.Count; i++)
        {
            string documentId = due[i];
            if (!documents.ContainsKey(documentId))
            {
                ForgetSchedule(documentId);
                continue;
            }

            // The user's own interaction defers a ready commit, but the ceiling is absolute: a held drag can
            // never keep an edited file out of its window forever.
            if (IsInteractionDeferring(documentId, now))
            {
                MarkDeferred(documentId);
                continue;
            }

            ClearDeferred(documentId);

            // A transient read failure is not reported on its own while attempts remain: the previous valid
            // version stays in force and the same bytes are retried at RetrySeconds. Only the exhausted
            // attempt - or a failure that cannot become valid by waiting, like malformed XML - is reported.
            bool holdTransient = RetriesFor(documentId) < policy.MaxRetryAttempts;
            UiReloadReport? report = ReloadCore(documentId, deferTransientFailure: holdTransient);
            if (report == null)
            {
                if (!disposed && documents.ContainsKey(documentId))
                    ScheduleRetry(documentId, now + policy.RetrySeconds);
                continue;
            }

            ForgetSchedule(documentId);
            if (report.Accepted) committed = true;
        }

        return committed;
    }

    /// <summary>
    /// Manual reload of one document: the entry point that works with watching off and that recovers a
    /// dropped notification. It is the manual channel, so it is <b>immediate</b>: it bypasses the quiet
    /// period and the interaction deferral, consumes any signal pending for this document, and runs the
    /// identical candidate/validate/commit path a scheduled <see cref="Pump"/> runs (same parser, same
    /// per-host pre-check, same atomic batch and rollback). Returns null for an unknown id.
    /// <para>
    /// <b>It commits synchronously, so calling it from a draw pass is a mid-pass commit.</b> The report
    /// describes a commit that has already happened by the time the call returns, which is exactly what the
    /// manual-reload button reads. When the caller is inside its own <c>DoWindowContents</c>, the pass that is
    /// running finishes on the snapshot it already measured and the new tree is what the next measure/draw
    /// uses; by the time the remaining elements of that running pass draw, the destructive half has already
    /// run - removed or kind-changed element state is reset and a held interaction capture is released - and
    /// the new style has been applied to the theme. That is a one-pass transient, not a torn session: a
    /// surviving identity keeps its node and its draft. The observation is pinned by
    /// <c>KernelReloadSchedulingTests.VerifyReloadInsideDrawPass</c>, and the boundary it does not cover is
    /// written down in <c>docs/development/0.6/verification/t2-reload-scheduling.md</c> §7.
    /// </para>
    /// </summary>
    public UiReloadReport? Reload(string documentId)
    {
        EnsureAlive();
        if (documentId == null) return null;
        RefreshWatchers();
        lock (gate)
        {
            pending.Remove(documentId);
            schedules.Remove(documentId);
        }

        return ReloadCore(documentId);
    }

    /// <summary>
    /// Manual reload of every registered document, in registration order. Like <see cref="Reload"/> this is
    /// the immediate manual channel: no quiet period, no deferral, the same validation and commit path, and
    /// the same synchronous mid-pass boundary - every document's commit lands inside the calling pass, and the
    /// running pass still finishes on the snapshot it already measured
    /// (<c>KernelReloadSchedulingTests.VerifyReloadAllInsideDrawPass</c>).
    /// </summary>
    public IReadOnlyList<UiReloadReport> ReloadAll()
    {
        EnsureAlive();
        RefreshWatchers();
        var results = new List<UiReloadReport>();
        var ids = new List<string>(documents.Keys);
        for (int i = 0; i < ids.Count; i++)
        {
            lock (gate)
            {
                pending.Remove(ids[i]);
                schedules.Remove(ids[i]);
            }

            UiReloadReport? report = ReloadCore(ids[i]);
            if (report != null) results.Add(report);
        }

        return results;
    }

    /// <summary>
    /// Binds one host to the documents it reads and hands it the current valid version of each - the
    /// dependency tracking clause, and what makes "a shared style updates every window that actually
    /// depends on it" checkable rather than aspirational. <paramref name="layoutId"/> and
    /// <paramref name="styleId"/> may both be given; at least one must be, otherwise there is nothing to
    /// track.
    /// <para>
    /// Re-attaching a host replaces its previous dependency. Returns false when the dependency bound is
    /// reached or a named document is not registered.
    /// </para>
    /// <para>
    /// <b>The reopen-refresh contract.</b> Before the host is bound, each named document is brought up to
    /// "the newest valid content as of this instant" (<see cref="RefreshBeforeAttach"/>): a signal that
    /// arrived while nothing was attached is consumed and read on the spot, a file that changed without any
    /// signal is detected by its content version, a missing file leaves the last valid version in force, and a
    /// broken newer file is refused and reported once while the last valid version is what the host is bound
    /// to. A reopen therefore never shows content older than the last valid version the service holds, and it
    /// never needs a pump to have run in between. The cost is one candidate read (and parse) per named
    /// document per attach; <see cref="Attach"/> is a bind operation, not a per-frame call.
    /// </para>
    /// </summary>
    public bool Attach(UiHost host, string? layoutId, string? styleId = null)
    {
        EnsureAlive();
        if (host == null) throw new ArgumentNullException(nameof(host));
        if (layoutId == null && styleId == null)
        {
            throw new ArgumentException("A host dependency needs at least one document id.", nameof(layoutId));
        }

        DocumentState? layout = layoutId == null ? null : RequireDocument(layoutId);
        DocumentState? style = styleId == null ? null : RequireDocument(styleId);
        if ((layoutId != null && layout == null) || (styleId != null && style == null)) return false;

        // The newest valid content as of this instant, before the new host is added to the dependency table:
        // a pending signal is consumed, and content that moved without a signal is detected by version. See
        // RefreshBeforeAttach for the four shapes this defines.
        if (host.SessionDisposed) return true;
        RefreshBeforeAttach(layoutId);
        if (host.SessionDisposed) return true;
        RefreshBeforeAttach(styleId);
        if (host.SessionDisposed) return true;
        if (disposed || (layout != null && !IsCurrentSource(layoutId!, layout))
            || (style != null && !IsCurrentSource(styleId!, style))) return false;

        bool replacing = dependencies.Exists(dependency => ReferenceEquals(dependency.Host, host));
        if (!replacing && dependencies.Count >= MaxDependencies) return false;

        UiLayoutManifest? preparedLayout = null;
        UiStyleDocument? preparedStyle = null;
        if (layout != null && layout.GoodVersion.Length > 0 && layout.GoodLayout != null)
        {
            UiLayoutManifest initialLayout = layout.GoodLayout;
            bool prepared = host.TryPrepareLayoutCandidate(initialLayout, out string element, out string reason);
            if (host.SessionDisposed) return true;
            if (!IsCurrentSource(layoutId!, layout)) return false;
            if (prepared && (layout.Project == null || host.TryPrepareStyleCandidate(initialLayout.Styles, out element, out reason)))
                preparedLayout = initialLayout;
            if (preparedLayout == null)
            {
                var attachFailure = new UiReloadReport(
                    layout.Source.Id, layout.Source.Kind, layout.Source.Path, layout.GoodVersion,
                    accepted: false, skipped: false, duplicate: false,
                    element, "the initial version could not be applied to host '" + host.Source + "': " + reason,
                    1, 0);
                AddReport(attachFailure);
                PublishToHost(host, attachFailure);
            }
        }

        if (host.SessionDisposed) return true;
        if (disposed || (style != null && !IsCurrentSource(styleId!, style))) return false;
        // First style application runs the same pre-check as a reload (P4 R5). One file must not mean two
        // different things depending on whether it arrived through Attach or through a later reload, so an
        // unresolvable page level is refused here too: the host keeps its own document and the refusal is
        // reported instead of being silently applied.
        if (style != null && style.GoodVersion.Length > 0 && style.GoodStyle is UiStyleDocument initialStyle)
        {
            if (host.TryPrepareStyleCandidate(initialStyle, out string element, out string reason))
            {
                preparedStyle = initialStyle;
            }
            else
            {
                var attachFailure = new UiReloadReport(
                    style.Source.Id, style.Source.Kind, style.Source.Path, style.GoodVersion,
                    accepted: false, skipped: false, duplicate: false,
                    element, "the initial version could not be applied to host '" + host.Source + "': " + reason,
                    1, 0);
                AddReport(attachFailure);
                PublishToHost(host, attachFailure);
            }
        }

        if (host.SessionDisposed) return true;
        if (disposed || (layout != null && !IsCurrentSource(layoutId!, layout))
            || (style != null && !IsCurrentSource(styleId!, style))) return false;
        host.WithdrawStagedReload();
        if (preparedLayout != null || preparedStyle != null)
        {
            UiHost.DocumentRollback rollback = host.CaptureDocumentRollback();
            try
            {
                if (preparedLayout != null) host.CommitLayoutCandidate(preparedLayout);
                if (host.SessionDisposed) return true;
                if (preparedStyle != null) host.CommitStyleCandidate(preparedStyle);
            }
            catch
            {
                if (!host.SessionDisposed) host.RestoreDocumentRollback(rollback);
                // No dependency or service ownership changed: a failed initial stage does not enroll
                // this host, and a failed reattach leaves its previous connection intact.
                throw;
            }
        }

        // Stage callbacks may close the host. Never resurrect a dependency its Close already released.
        if (host.SessionDisposed) return true;
        Detach(host);
        dependencies.Add(new Dependency(host, layoutId, styleId));
        host.AttachDocumentService(this);
        // Only staging is reversible. Register the committed lifetime before fallible retirement;
        // cleanup/reporting must not restore a tree whose old resources have already been released.
        if (preparedLayout != null || preparedStyle != null) host.SealDocumentCommit();
        return true;
    }

    /// <summary>
    /// Releases every dependency this host held. A closed host must not keep the service referencing it,
    /// and the documents themselves stay exactly where they are - the service owns them, not the session.
    /// </summary>
    public void Detach(UiHost host)
    {
        if (host == null) return;
        for (int i = dependencies.Count - 1; i >= 0; i--)
        {
            Dependency dependency = dependencies[i];
            if (!ReferenceEquals(dependency.Host, host)) continue;
            host.WithdrawStagedReload(dependency);
            dependencies.RemoveAt(i);
        }
        ClearServiceIfUnbound(host);
    }

    private void ClearServiceIfUnbound(UiHost host)
    {
        if (!dependencies.Exists(dependency => ReferenceEquals(dependency.Host, host)))
            host.DetachDocumentService(this);
    }

    private bool IsCurrentSource(string id, DocumentState state)
        => !disposed && documents.TryGetValue(id, out DocumentState? current) && ReferenceEquals(current, state);

    private bool IsCurrentDependency(Dependency dependency, string documentId)
        => !disposed && !dependency.Host.SessionDisposed && dependency.Host.UsesDocumentService(this)
            && dependency.Names(documentId) && dependencies.Contains(dependency);

    /// <summary>
    /// Reports produced so far, oldest first, capped at <see cref="MaxReports"/>. A snapshot: the caller
    /// cannot mutate the service's own list.
    /// </summary>
    public IReadOnlyList<UiReloadReport> Reports
    {
        get
        {
            lock (gate)
            {
                return new List<UiReloadReport>(reports);
            }
        }
    }

    /// <summary>The most recent report, or null when nothing has been attempted yet.</summary>
    public UiReloadReport? LastReport
    {
        get
        {
            lock (gate)
            {
                return reports.Count > 0 ? reports[reports.Count - 1] : null;
            }
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        lock (gate)
        {
            disposed = true;
            statusRevision++;
            pending.Clear();
            schedules.Clear();
        }

        foreach (Dependency dependency in dependencies)
        {
            dependency.Host.WithdrawStagedReload(dependency);
            dependency.Host.DetachDocumentService(this);
        }
        dependencies.Clear();

        foreach (DocumentState state in documents.Values)
        {
            Unwatch(state);
        }

        documents.Clear();
        lock (gate)
        {
            reports.Clear();
        }
    }

    // --- scheduling (T2) ------------------------------------------------------------------------

    /// <summary>
    /// Moves whatever the watcher posted into the scheduler's per-document table. The timestamp is taken
    /// here, on the main thread, and never in <see cref="Signal"/>: the watcher callback runs on a
    /// <see cref="FileSystemWatcher"/> thread that must touch no Verse/Unity type, and
    /// <see cref="IUiTimeSource"/> is a Verse/Unity-backed clock in production.
    /// <para>
    /// Consequence, stated as a contract rather than left implicit: the quiet window opens when the pump
    /// first observes a signal, so the effective delay is
    /// <c>[QuietSeconds, QuietSeconds + one pump interval]</c>. A signal observed while its document is
    /// already scheduled restarts the window (trailing-edge debounce) and restarts its retry cycle, because
    /// the bytes on disk changed again.
    /// </para>
    /// </summary>
    private void ObserveSignals(double now)
    {
        List<string> observed;
        lock (gate)
        {
            if (overflowed)
            {
                // A watcher buffer overflow means notifications were lost. Re-check every watched document
                // rather than pretending nothing moved; the harmless cost is a re-read of unchanged files.
                overflowed = false;
                foreach (DocumentState watched in documents.Values)
                {
                    if (watched.Watcher != null) pending.Add(watched.Source.Id);
                }
            }

            if (pending.Count == 0) return;

            observed = new List<string>(pending);
            pending.Clear();
        }

        for (int i = 0; i < observed.Count; i++)
        {
            string documentId = observed[i];
            if (!documents.ContainsKey(documentId)) continue;

            lock (gate)
            {
                if (schedules.TryGetValue(documentId, out Schedule? schedule))
                {
                    schedule.LastObservedSeconds = now;
                    schedule.Attempted = false;
                    schedule.Retries = 0;
                    schedule.NextAttemptSeconds = 0;
                    schedule.Deferred = false;
                }
                else
                {
                    schedules.Add(documentId, new Schedule(now));
                }
            }
        }
    }

    /// <summary>Documents whose quiet window has elapsed, or whose retry interval has elapsed, as of <paramref name="now"/>.</summary>
    private List<string> CollectDue(double now)
    {
        var due = new List<string>();
        lock (gate)
        {
            foreach (KeyValuePair<string, Schedule> entry in schedules)
            {
                Schedule schedule = entry.Value;
                if (schedule.Attempted)
                {
                    if (now >= schedule.NextAttemptSeconds) due.Add(entry.Key);
                }
                else if (now - schedule.LastObservedSeconds >= policy.QuietSeconds)
                {
                    due.Add(entry.Key);
                }
            }
        }

        return due;
    }

    /// <summary>
    /// Whether a ready document must wait because an attached host that depends on it is interacting. Only
    /// hosts the batch can affect count, and the deferral expires at
    /// <see cref="UiReloadPolicy.MaxDeferSeconds"/> past the moment the document became ready - a held
    /// capture delays a commit, it never cancels one.
    /// </summary>
    private bool IsInteractionDeferring(string documentId, double now)
    {
        double readyAt;
        lock (gate)
        {
            if (!schedules.TryGetValue(documentId, out Schedule? schedule)) return false;

            // A retry is already time-bounded by RetrySeconds and is not made shorter or longer by the
            // user's input; only a ready commit is deferred.
            if (schedule.Attempted) return false;
            readyAt = schedule.LastObservedSeconds + policy.QuietSeconds;
        }

        if (now - readyAt >= policy.MaxDeferSeconds) return false;

        for (int i = 0; i < dependencies.Count; i++)
        {
            Dependency dependency = dependencies[i];
            if (dependency.Host.SessionDisposed) continue;
            if (!string.Equals(dependency.LayoutId, documentId, StringComparison.Ordinal)
                && !string.Equals(dependency.StyleId, documentId, StringComparison.Ordinal))
            {
                continue;
            }

            if (dependency.Host.IsInteracting) return true;
        }

        return false;
    }

    private int RetriesFor(string documentId)
    {
        lock (gate)
        {
            return schedules.TryGetValue(documentId, out Schedule? schedule)
                ? schedule.Retries
                : policy.MaxRetryAttempts;
        }
    }

    private void ScheduleRetry(string documentId, double nextAttemptSeconds)
    {
        lock (gate)
        {
            if (!schedules.TryGetValue(documentId, out Schedule? schedule)) return;
            schedule.Attempted = true;
            schedule.Retries++;
            schedule.NextAttemptSeconds = nextAttemptSeconds;
            schedule.Deferred = false;
        }
    }

    private void MarkDeferred(string documentId)
    {
        lock (gate)
        {
            if (schedules.TryGetValue(documentId, out Schedule? schedule)) schedule.Deferred = true;
        }
    }

    private void ClearDeferred(string documentId)
    {
        lock (gate)
        {
            if (schedules.TryGetValue(documentId, out Schedule? schedule)) schedule.Deferred = false;
        }
    }

    private void ForgetSchedule(string documentId)
    {
        lock (gate)
        {
            schedules.Remove(documentId);
        }
    }

    /// <summary>
    /// Brings one document up to "the newest valid content as of this instant" before a host is bound to it.
    /// This is the reopen-refresh contract, and these are the four shapes it defines:
    /// <para>
    /// The watcher state is consumed first, whatever shape it is in: a signal that arrived while nothing was
    /// attached is still in the pending set (nothing pumped), and a signal a pump observed before the last
    /// host left is in the schedule table. Both are cleared here, so neither survives to make the first frame
    /// after the reopen re-read a document this attach already resolved.
    /// </para>
    /// <para>
    /// Then <b>one read decides every shape</b>, and there is no branch that depends on which watcher state
    /// happened to be present:
    /// </para>
    /// <para>
    /// <b>(a) A signal arrived while nothing was attached.</b> The read finds the signalled bytes and, because
    /// the content identity moved, applies the newest valid content on the explicit path - no quiet period, no
    /// deferral - through the same candidate/validate/commit path a reload uses. The reopen shows it even
    /// though no <see cref="Pump"/> ever observed the signal.
    /// </para>
    /// <para>
    /// <b>(b) The watcher never fired</b> - no watcher was armed, the directory did not exist when the source
    /// was registered, or a notification was dropped. There is no signal, but the read still compares the
    /// file's own content identity with the version in force: if it moved, the document refreshes through the
    /// same path; if it did not, nothing is applied and no report is written. This content-version freshness
    /// check is what makes "newest valid content at the next attach" true without a watcher, and it is the
    /// same check that answers (a) - the two shapes are one code path, not two.
    /// </para>
    /// <para>
    /// <b>(c) The file is missing</b> (deleted, or moved aside mid-save). Absence is not newer content: the
    /// last valid version stays in force and no failure is reported here - a consumer that wants the
    /// disappearance as an event gets it from the watcher/pump or from <see cref="Reload"/>.
    /// </para>
    /// <para>
    /// <b>(d) The file is broken.</b> The content really did move, so the candidate goes through the normal
    /// validation: it is refused, reported once per refusing version, and the last valid version is what the
    /// host is bound to. "Newest valid content" is a clause about validity, not about modification time.
    /// </para>
    /// <para>
    /// Called before the new host is added to the dependency table, so a refresh commits to the hosts that are
    /// already attached (none, in the reopen case) and the new host is then bound to the refreshed version.
    /// </para>
    /// </summary>
    private void RefreshBeforeAttach(string? documentId)
    {
        if (documentId == null) return;
        if (!documents.TryGetValue(documentId, out DocumentState? state) || activeReloads.Contains(state)) return;

        lock (gate)
        {
            pending.Remove(documentId);
            schedules.Remove(documentId);
        }

        // One read decides every shape. It reuses the service's single read entry point, so an attach that
        // resolves a changed document still pays exactly one snapshot (R7), and the candidate is handed to the
        // commit path rather than being read a second time.
        Candidate probe = ReadCandidate(state);
        if (probe.Failure.Length > 0)
        {
            // (c) Missing or unreadable: the current valid version is the newest valid content there is.
            if (probe.Retryable) return;

            // (d) The content moved and is invalid: refuse it, report it once, keep the last valid version.
            ReloadCore(documentId, preRead: probe);
            return;
        }

        if (state.GoodVersion.Length > 0
            && string.Equals(probe.Version, state.GoodVersion, StringComparison.Ordinal))
        {
            if (state.LastFailedVersion.Length > 0) { state.ClearFailedVersion(); statusRevision++; }
            return;
        }

        ReloadCore(documentId, preRead: probe);
    }

    /// <summary>The one place the clock is read; a frame path asks time here and nowhere else.</summary>
    private double NowSeconds()
    {
        return timeSource.NowSeconds;
    }

    // --- candidate / commit ---------------------------------------------------------------------

    private UiReloadReport? ReloadCore(string documentId, bool deferTransientFailure = false, Candidate? preRead = null)
    {
        if (disposed || !documents.TryGetValue(documentId, out DocumentState? state) || !activeReloads.Add(state)) return null;
        try { return ReloadCandidate(documentId, state, deferTransientFailure, preRead); }
        finally { activeReloads.Remove(state); }
    }

    private UiReloadReport? ReloadCandidate(string documentId, DocumentState state, bool deferTransientFailure, Candidate? preRead)
    {
        var affected = new List<Dependency>();
        for (int i = 0; i < dependencies.Count; i++)
        {
            Dependency dependency = dependencies[i];
            if (!dependency.Host.SessionDisposed && dependency.Host.UsesDocumentService(this) && dependency.Names(documentId))
                affected.Add(dependency);
        }

        // The attach freshness probe already read this candidate; reusing it keeps the service's one-read
        // discipline (no second snapshot between the probe and the commit) and avoids re-parsing an unchanged
        // document twice.
        Candidate candidate = preRead ?? ReadCandidate(state);
        if (!IsCurrentSource(documentId, state)) return null;
        if (candidate.Failure.Length > 0)
        {
            // The scheduler holds a transient read failure for a bounded retry: returning null publishes
            // nothing, accepts nothing and leaves the previous valid version in force. A failure that cannot
            // become valid by waiting (malformed XML, an oversized file) is reported on the first attempt.
            if (deferTransientFailure && candidate.Retryable) return null;

            bool duplicate = string.Equals(candidate.Version, state.LastFailedVersion, StringComparison.Ordinal);
            if (!string.Equals(state.LastFailedVersion, candidate.Version, StringComparison.Ordinal)) statusRevision++;
            state.LastFailedVersion = candidate.Version;
            var failure = new UiReloadReport(
                state.Source.Id, state.Source.Kind, state.Source.Path, candidate.Version,
                accepted: false, skipped: false, duplicate, "", candidate.Failure,
                affected.Count, 0);
            if (!duplicate) AddReport(failure);
            PublishToHosts(affected, failure);
            return failure;
        }

        if (state.GoodVersion.Length > 0 && string.Equals(candidate.Version, state.GoodVersion, StringComparison.Ordinal))
        {
            // The bytes are back in force, which resolves any failure that was standing: the next refusal of
            // this content is a new event again, not the tail of the previous one.
            if (state.LastFailedVersion.Length > 0) statusRevision++;
            state.ClearFailedVersion();
            var skipped = new UiReloadReport(
                state.Source.Id, state.Source.Kind, state.Source.Path, candidate.Version,
                accepted: false, skipped: true, duplicate: false, "",
                "the bytes are unchanged since the last accepted version",
                affected.Count, 0);
            PublishToHosts(affected, skipped);
            return skipped;
        }

        // Validate only the live dependencies in this snapshot. Author Validate can close a Host,
        // detach it, or replace its dependency (including with another binding to this service).
        for (int i = 0; i < affected.Count; i++)
        {
            Dependency dependency = affected[i];
            if (!IsCurrentDependency(dependency, documentId)) continue;
            UiHost host = dependency.Host;
            string element = "", reason = "";
            bool prepared;
            if (string.Equals(dependency.LayoutId, documentId, StringComparison.Ordinal))
            {
                UiLayoutManifest? layout = candidate.Layout;
                prepared = layout != null && host.TryPrepareLayoutCandidate(layout, out element, out reason);
                if (layout == null) reason = "the candidate carried no layout document";
                if (!IsCurrentSource(documentId, state)) return null;
                if (!IsCurrentDependency(dependency, documentId)) continue;
                if (prepared && state.Project != null)
                    prepared = host.TryPrepareStyleCandidate(layout!.Styles, out element, out reason);
            }
            else
            {
                UiStyleDocument? style = candidate.Style;
                prepared = style != null && host.TryPrepareStyleCandidate(style, out element, out reason);
                if (style == null) reason = "the candidate carried no style document";
            }

            if (!IsCurrentSource(documentId, state)) return null;
            if (!IsCurrentDependency(dependency, documentId)) continue;
            if (!prepared)
            {
                UiReloadReport refused = RefuseBatch(state, candidate, element, "host '" + host.Source + "': " + reason, affected.Count);
                PublishToHosts(affected, refused);
                return refused;
            }
        }

        // A new binding to this source used last-good while validation was in progress. Defer the
        // candidate rather than accepting bytes the new binding has never checked or applied.
        UiReloadReport DeferChangedBindings()
        {
            Signal(documentId);
            return new UiReloadReport(state.Source.Id, state.Source.Kind, state.Source.Path, candidate.Version,
                accepted: false, skipped: true, duplicate: false, "",
                "bindings changed during reload; the current bindings will validate the next attempt", affected.Count, 0);
        }
        bool HasUnpreparedBinding() => dependencies.Exists(dependency =>
            !dependency.Host.SessionDisposed && dependency.Names(documentId) && !affected.Contains(dependency));
        if (HasUnpreparedBinding()) return DeferChangedBindings();

        var applied = new List<Dependency>();
        int committed = 0;
        void Withdraw()
        {
            for (int i = applied.Count - 1; i >= 0; i--)
            {
                Dependency dependency = applied[i];
                if (IsCurrentDependency(dependency, documentId))
                    dependency.Host.WithdrawStagedReload(dependency, documentId);
            }
        }

        for (int i = 0; i < affected.Count; i++)
        {
            Dependency dependency = affected[i];
            if (!IsCurrentDependency(dependency, documentId)) continue;
            UiHost host = dependency.Host;
            string commitFailure = "";
            try
            {
#if FER_TEST
                string planted = DocumentCommitFaultOverride?.Invoke(host) ?? "";
                if (!IsCurrentSource(documentId, state)) { Withdraw(); return null; }
                if (!IsCurrentDependency(dependency, documentId)) continue;
                if (planted.Length > 0) commitFailure = "host '" + host.Source + "': " + planted;
                else
#endif
                {
                    applied.Add(dependency);
                    bool layout = string.Equals(dependency.LayoutId, documentId, StringComparison.Ordinal);
                    host.StageReload(dependency, documentId, layout ? candidate.Layout : null, layout ? null : candidate.Style);
                    committed++;
                }
            }
            catch (Exception ex) when (UiObservationBoundary.IsOrdinary(ex))
            {
                commitFailure = "host '" + host.Source + "': the commit threw " + ex.GetType().Name + ": " + ex.Message;
            }

            if (commitFailure.Length == 0) continue;
            Withdraw();
            if (!IsCurrentSource(documentId, state)) return null;
            UiReloadReport rolledBack = RefuseBatch(state, candidate, "",
                commitFailure + "; the whole batch was rolled back", affected.Count);
            PublishToHosts(affected, rolledBack);
            return rolledBack;
        }

        if (!IsCurrentSource(documentId, state)) { Withdraw(); return null; }
        if (HasUnpreparedBinding()) { Withdraw(); return DeferChangedBindings(); }

        // The batch staged. Publish last-good before retirement callbacks can reattach to this source.
        // Detach/remove withdraw any still-pending stage; a sealed stage can never be restored.
        state.Accept(candidate);
        statusRevision++;
        state.ClearFailedVersion();
        List<Exception>? sealFailures = null;
        foreach (Dependency dependency in applied)
        {
            if (!IsCurrentSource(documentId, state) || !IsCurrentDependency(dependency, documentId)) continue;
            try { dependency.Host.SealReload(dependency, documentId); }
            catch (Exception error) when (UiObservationBoundary.IsOrdinary(error))
            { (sealFailures ??= new()).Add(error); }
        }

        // Preserve the report's historical count of successful stages, even when a Host subsequently
        // closes before its seal. DependencyCount describes the live bindings after callbacks return.
        var accepted = new UiReloadReport(
            state.Source.Id, state.Source.Kind, state.Source.Path, candidate.Version,
            accepted: true, skipped: false, duplicate: false, "",
            committed == 0 ? "accepted; no live host depends on this document yet" : "committed to every affected host",
            affected.Count, committed);
        if (IsCurrentSource(documentId, state))
        {
            AddReport(accepted);
            PublishToHosts(affected, accepted);
        }
        if (sealFailures != null)
            throw new AggregateException("Document accepted; one or more Host seals reported a failure.", sealFailures);
        return accepted;
    }

    /// <summary>
    /// Attributes one reload report to every host the batch affected, on each host's own diagnostic
    /// subscription. This is where a document-scoped report becomes a per-window record: the service knows
    /// the affected dependency list before it reads the candidate, so even a parse failure - which never
    /// reaches a host's validation - still names the windows it touched.
    /// <para>
    /// A host without a subscription has nothing to record. Publishing to an active subscription writes
    /// the library's own buffer, not an external callback; unexpected failures must remain visible.
    /// </para>
    /// </summary>
    private void PublishToHosts(List<Dependency> hosts, UiReloadReport report)
    {
        for (int i = 0; i < hosts.Count; i++)
        {
            if (IsCurrentDependency(hosts[i], report.DocumentId)) PublishToHost(hosts[i].Host, report);
        }
    }

    /// <summary>Publishes one host's result, adding reload context to any unexpected internal failure.</summary>
    private static void PublishToHost(UiHost host, UiReloadReport report)
    {
        try
        {
            host.PublishReloadReport(report);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new InvalidOperationException(
                "Reload diagnostic publication failed for host '" + host.Source
                + "', document '" + report.DocumentId + "', path '" + report.Path
                + "', version '" + report.Version + "' (accepted=" + report.Accepted
                + "). The document result was already determined; publication does not roll it back.", ex);
        }
    }

    /// <summary>
    /// Records one refused batch and returns its report - the shared tail of the validation refusal and the
    /// commit-and-rollback refusal. Failures stay deduplicated per refusing version on both paths.
    /// </summary>
    private UiReloadReport RefuseBatch(
        DocumentState state, Candidate candidate, string element, string reason, int affectedCount)
    {
        bool duplicate = string.Equals(candidate.Version, state.LastFailedVersion, StringComparison.Ordinal);
        if (!string.Equals(state.LastFailedVersion, candidate.Version, StringComparison.Ordinal)) statusRevision++;
        state.LastFailedVersion = candidate.Version;
        var refused = new UiReloadReport(
            state.Source.Id, state.Source.Kind, state.Source.Path, candidate.Version,
            accepted: false, skipped: false, duplicate, element, reason,
            affectedCount, 0);
        if (!duplicate) AddReport(refused);
        return refused;
    }

    private void ReadFirstVersion(DocumentState state)
    {
        Candidate candidate = ReadCandidate(state);
        if (candidate.Failure.Length == 0)
        {
            state.Accept(candidate);
            return;
        }

        state.LastFailedVersion = candidate.Version;
        AddReport(new UiReloadReport(
            state.Source.Id, state.Source.Kind, state.Source.Path, candidate.Version,
            accepted: false, skipped: false, duplicate: false, "", candidate.Failure, 0, 0));
    }

    private static Candidate ReadCandidate(DocumentState state)
    {
        Candidate external = ReadExternal(state);
        // A parsed candidate carries an empty (non-null) Failure, a refused one carries a message, and only
        // the "no external file" case is the default struct.
        if (external.Failure != null) return external;

        // The embedded text is the FIRST-load source, not a later fallback: once a version is in force, a
        // transiently absent file - deleted, or moved aside mid-save - is a failure that keeps the last known
        // good, and the read is retried when the file returns. Falling back to the embedded copy here would
        // move the open window backwards, and a different element set would clear state the user is holding.
        if (state.GoodVersion.Length > 0)
        {
            return Candidate.Refused(
                "missing:" + HashText(state.Source.Path),
                "the file '" + state.Source.Path + "' does not exist; the last valid version is kept",
                retryable: true);
        }

        return ReadEmbedded(state, "");
    }

    private static Candidate ReadExternal(DocumentState state)
    {
        UiDocumentSource source = state.Source;
        string path = source.Path;

        // One read per attempt (P4 R7). The size bound, the content identity and the parsed document all
        // describe the same bytes, so a file replaced mid-attempt can no longer be recorded under a version
        // that was never parsed. Absent and unreadable stay different failures: the caller needs that to
        // choose the embedded first-load source or to keep the last known good.
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return default;
        }
        catch (Exception ex) when (IsIoFailure(ex))
        {
            return Candidate.Refused(
                HashText("read:" + ex.Message),
                "the file could not be read: " + ex.Message,
                retryable: true);
        }

        if (bytes.Length > MaxDocumentBytes)
        {
            return Candidate.Refused(
                HashText("oversized:" + bytes.Length.ToString(CultureInfo.InvariantCulture)),
                "the file is " + bytes.Length.ToString(CultureInfo.InvariantCulture) + " bytes, above the "
                + MaxDocumentBytes.ToString(CultureInfo.InvariantCulture) + "-byte bound");
        }

        string version = Hash(bytes);
        if (source.Kind == UiDocumentKind.Layout)
        {
            try
            {
                string text = Decode(bytes);
                return Candidate.LayoutVersion(version, ParseLayout(state, text), text);
            }
            catch (Exception ex) when (state.Project != null ? UiObservationBoundary.IsOrdinary(ex) : IsParseFailure(ex))
            {
                return Candidate.Refused(version, "file '" + path + "' did not parse: " + ex.Message);
            }
        }

        UiStyleDocument style = UiStyleDocument.Parse(Decode(bytes));
        if (style.StructurallyInvalid)
        {
            return Candidate.Refused(version, "file '" + path + "' did not parse: " + style.Issues[0]);
        }

        return Candidate.StyleVersion(version, style, Decode(bytes));
    }

    private static UiLayoutManifest ParseLayout(DocumentState state, string text)
    {
        if (state.Project == null) return UiLayoutManifest.Parse(text);
        // Validate the complete saved XML, including unselected regions, before calling the author.
        using (var input = new StringReader(text))
        using (var reader = XmlReader.Create(input, new XmlReaderSettings
        { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxDocumentBytes }))
            while (reader.Read()) { }
        UiLayoutManifest projected = state.Project(text) ?? throw new FormatException("The author projection returned no layout.");
        if (projected.Styles.StructurallyInvalid) throw new FormatException("The projected styles are structurally invalid: " + projected.Styles.Issues[0]);
        return projected;
    }

    /// <summary>
    /// Decodes one snapshot the way the parsers' own file entry point does - UTF-8 with byte-order-mark
    /// detection - so moving the read out of the parser changed no file's meaning. The version identity is
    /// taken from the raw bytes, not from this string, so a BOM or an encoding change still reads as a
    /// different version.
    /// </summary>
    private static string Decode(byte[] bytes)
    {
        using (var stream = new MemoryStream(bytes))
        using (var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
        {
            return reader.ReadToEnd();
        }
    }

    private static Candidate ReadEmbedded(DocumentState state, string externalFailure)
    {
        string xml = state.EmbeddedFallbackXml;
        string version = "embedded:" + HashText(xml);
        string prefix = externalFailure.Length > 0 ? externalFailure + "; " : "";
        if (xml.Trim().Length == 0)
        {
            return Candidate.Refused(version, prefix + "no external file exists and no embedded fallback was declared");
        }

        if (state.Source.Kind == UiDocumentKind.Layout)
        {
            try
            {
                return Candidate.LayoutVersion(version, ParseLayout(state, xml), xml);
            }
            catch (Exception ex) when (state.Project != null ? UiObservationBoundary.IsOrdinary(ex) : IsParseFailure(ex))
            {
                return Candidate.Refused(version, prefix + "the embedded fallback did not parse: " + ex.Message);
            }
        }

        UiStyleDocument style = UiStyleDocument.Parse(xml);
        if (style.StructurallyInvalid)
        {
            return Candidate.Refused(version, prefix + "the embedded fallback did not parse: " + style.Issues[0]);
        }

        return Candidate.StyleVersion(version, style, xml);
    }

    private DocumentState? RequireDocument(string id)
    {
        return documents.TryGetValue(id, out DocumentState? state) ? state : null;
    }

    private void AddReport(UiReloadReport report)
    {
        lock (gate)
        {
            if (reports.Count >= MaxReports) reports.RemoveAt(0);
            reports.Add(report);
        }
    }

    // --- watching -------------------------------------------------------------------------------

    private void Watch(DocumentState state)
    {
        Unwatch(state);

        string directory;
        try
        {
            directory = Path.GetDirectoryName(Path.GetFullPath(state.Source.Path)) ?? "";
        }
        catch (Exception ex) when (IsIoFailure(ex))
        {
            return;
        }

        if (directory.Length == 0 || !Directory.Exists(directory)) return;

        string fileName = "";
        try
        {
            fileName = Path.GetFileName(state.Source.Path);
        }
        catch (Exception ex) when (IsIoFailure(ex))
        {
            return;
        }

        if (fileName.Length == 0) return;

        FileSystemWatcher watcher;
        try
        {
            watcher = new FileSystemWatcher(directory, fileName)
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName | NotifyFilters.CreationTime
            };
        }
        catch (Exception ex) when (IsIoFailure(ex))
        {
            return;
        }

        // The whole worker-thread surface: one closure over the id, one locked set insertion. A watcher
        // whose file keeps being rewritten (editors do that) can fire many times for one save; the set is
        // what makes that one pending entry.
        string documentId = state.Source.Id;
        watcher.Changed += (sender, args) => Signal(documentId);
        watcher.Created += (sender, args) => Signal(documentId);
        watcher.Deleted += (sender, args) => Signal(documentId);
        watcher.Renamed += (sender, args) => Signal(documentId);
        watcher.Error += (sender, args) =>
        {
            lock (gate)
            {
                if (!disposed) overflowed = true;
            }
        };

        try
        {
            watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) when (IsIoFailure(ex))
        {
            watcher.Dispose();
            return;
        }

        state.Watcher = watcher;
        statusRevision++;
    }

    /// <summary>
    /// Arms a watcher for every registered document that holds none, or disarms every one when watching is
    /// off. Already-armed documents cost one null check, which is what makes this safe on the explicit
    /// re-arm path, the manual reload path and the throttled pump path.
    /// </summary>
    private void RefreshWatchers()
    {
        foreach (DocumentState state in documents.Values)
        {
            if (autoWatch)
            {
                if (state.Watcher == null) Watch(state);
            }
            else
            {
                Unwatch(state);
            }
        }
    }

    /// <summary>
    /// The throttled pump-path re-arm. A document whose directory did not exist when it was registered gets
    /// another chance automatically - the dev hot-reload path must not silently do nothing on a first run -
    /// while the frame path does not stat every registered path once per frame. Bounded by the document
    /// table; the manual reload and the AutoWatch setter re-arm without waiting for the throttle.
    /// </summary>
    private void AttemptReArm()
    {
        bool missing = false;
        foreach (DocumentState state in documents.Values)
        {
            if (state.Watcher == null)
            {
                missing = true;
                break;
            }
        }

        if (!missing) return;

        if (reArmCountdown > 0)
        {
            reArmCountdown--;
            return;
        }

        reArmCountdown = ReArmPumpInterval;
        RefreshWatchers();
    }

    private static void Unwatch(DocumentState state)
    {
        FileSystemWatcher? watcher = state.Watcher;
        state.Watcher = null;
        if (watcher == null) return;
        watcher.EnableRaisingEvents = false;
        watcher.Dispose();
    }

    private void EnsureAlive()
    {
        if (disposed)
        {
            throw new InvalidOperationException("UiDocumentService is disposed; create a new service.");
        }
    }

    // --- small helpers --------------------------------------------------------------------------

    private static bool IsIoFailure(Exception ex)
    {
        return ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException
            or System.Security.SecurityException;
    }

    private static bool IsParseFailure(Exception ex)
    {
        return ex is FormatException or IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or System.Security.SecurityException;
    }

    /// <summary>
    /// Content identity of one candidate. It is a hash of the bytes rather than a timestamp, because a
    /// timestamp is not a version: two saves inside one filesystem tick would look identical, and an editor
    /// that rewrites the same bytes would look different.
    /// </summary>
    private static string Hash(byte[] bytes)
    {
        using SHA256 sha = SHA256.Create();
        byte[] digest = sha.ComputeHash(bytes);
        var builder = new StringBuilder(digest.Length * 2);
        for (int i = 0; i < digest.Length; i++)
        {
            builder.Append(digest[i].ToString("x2", CultureInfo.InvariantCulture));
        }

        return builder.ToString();
    }

    private static string HashText(string text)
    {
        return Hash(Encoding.UTF8.GetBytes(text ?? ""));
    }

    private sealed class DocumentState
    {
        internal DocumentState(UiDocumentSource source, string embeddedFallbackXml, Func<string, UiLayoutManifest>? project)
        {
            Source = source;
            EmbeddedFallbackXml = embeddedFallbackXml;
            Project = project;
        }

        internal Func<string, UiLayoutManifest>? Project { get; }
        internal string GoodText { get; private set; } = "";

        internal UiDocumentSource Source { get; }

        internal string EmbeddedFallbackXml { get; }

        /// <summary>Version of the last accepted candidate; "" until something valid was read.</summary>
        internal string GoodVersion { get; private set; } = "";

        internal UiLayoutManifest? GoodLayout { get; private set; }

        internal UiStyleDocument? GoodStyle { get; private set; }

        /// <summary>
        /// Version already reported as a failure, so a continuing breakage is reported once. Cleared when a
        /// version is accepted or found already current: deduplication is about one uninterrupted failure,
        /// not about suppressing every later recurrence of the same bytes.
        /// </summary>
        internal string LastFailedVersion { get; set; } = "";

        /// <summary>The failure state resolved; the next refusal is a new event again.</summary>
        internal void ClearFailedVersion()
        {
            LastFailedVersion = "";
        }

        internal FileSystemWatcher? Watcher { get; set; }

        internal void Accept(Candidate candidate)
        {
            GoodVersion = candidate.Version;
            GoodLayout = candidate.Layout;
            GoodStyle = candidate.Style;
            GoodText = candidate.Text;
        }
    }

    /// <summary>
    /// One document's scheduling state, created when the main thread first observes a signal for it and
    /// removed when its attempt completes (accepted, skipped or reported). It holds no tree and no candidate
    /// - only the clock reading, the retry budget and the deferral flag the diagnostics report.
    /// </summary>
    private sealed class Schedule
    {
        internal Schedule(double observedAt)
        {
            FirstObservedSeconds = observedAt;
            LastObservedSeconds = observedAt;
        }

        /// <summary>When the signal was first observed, so the diagnostics can report how long work has waited.</summary>
        internal double FirstObservedSeconds { get; }

        /// <summary>When the most recent signal was observed; the quiet deadline is this plus QuietSeconds.</summary>
        internal double LastObservedSeconds { get; set; }

        /// <summary>Retries used by the current signal cycle; bounded by MaxRetryAttempts.</summary>
        internal int Retries { get; set; }

        /// <summary>True while waiting out RetrySeconds after a transient read failure.</summary>
        internal bool Attempted { get; set; }

        /// <summary>Earliest second at which the next retry may run; only meaningful while Attempted.</summary>
        internal double NextAttemptSeconds { get; set; }

        /// <summary>True while a ready commit is held for the user's own interaction.</summary>
        internal bool Deferred { get; set; }
    }

    private sealed class Dependency
    {
        internal Dependency(UiHost host, string? layoutId, string? styleId)
        {
            Host = host;
            LayoutId = layoutId;
            StyleId = styleId;
        }

        internal UiHost Host { get; }

        internal string? LayoutId { get; set; }

        internal string? StyleId { get; set; }

        internal bool Names(string id) => string.Equals(LayoutId, id, StringComparison.Ordinal)
            || string.Equals(StyleId, id, StringComparison.Ordinal);
    }

    private readonly struct Candidate
    {
        private Candidate(
            string version, UiLayoutManifest? layout, UiStyleDocument? style, string failure, bool retryable, string text = "")
        {
            Version = version;
            Layout = layout;
            Style = style;
            Failure = failure;
            Retryable = retryable;
            Text = text;
        }

        internal string Text { get; }

        internal string Version { get; }

        internal UiLayoutManifest? Layout { get; }

        internal UiStyleDocument? Style { get; }

        internal string Failure { get; }

        /// <summary>
        /// True for the failure shapes that waiting can fix - a sharing violation while an editor replaces
        /// the file, or a file that is momentarily absent mid-save. A parse failure, an oversized file or a
        /// bad embedded fallback is false: retrying it would only delay the report.
        /// <para>The default <c>Candidate</c> (no external file at all) is not a refusal, so its false value
        /// is never consulted.</para>
        /// </summary>
        internal bool Retryable { get; }

        internal static Candidate LayoutVersion(string version, UiLayoutManifest layout, string text)
        {
            return new Candidate(version, layout, null, "", retryable: false, text);
        }

        internal static Candidate StyleVersion(string version, UiStyleDocument style, string text)
        {
            return new Candidate(version, null, style, "", retryable: false, text);
        }

        internal static Candidate Refused(string version, string failure)
        {
            return new Candidate(version, null, null, failure, retryable: false);
        }

        internal static Candidate Refused(string version, string failure, bool retryable)
        {
            return new Candidate(version, null, null, failure, retryable);
        }
    }
}
