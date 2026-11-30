using System;

namespace FerriteLib.UiKit.Kernel;
public sealed partial class UiControls
{
    /// <summary>Runs a custom field's semantic draft/completion on its original editor and Session owner.</summary>
    /// <remarks>
    /// Public-unstable. Use the same binding, formatter, parser, native Live policy and typed callbacks as Edit.
    /// SetDraft is always local, including when live is true; only explicit CommitEdit submits it.
    /// This synchronous owner-thread entry needs no Tools connection. Host dispatch still owns visibility,
    /// target lifetime and current command qualification. False means the intent was not handled, not saved.
    /// </remarks>
    public bool EditSemantic<T>(UiWidgetContext ctx, string binding, UiToolOperation operation, string? text,
        Func<T, string> format, UiEditParser<T> parse, bool live, Action<T> request, Func<T> readModel)
    {
        RequireOwner(ctx);
        if (operation != UiToolOperation.SetDraft && operation != UiToolOperation.CommitEdit && operation != UiToolOperation.CancelEdit) return false;
        if (operation == UiToolOperation.SetDraft && text == null) return false;
        if (Input.Composing || IsInputDisabled(ctx.Node) || !ctx.Session.PointerInputAllowed || !ctx.Session.IsInputGeometryReliable
            || ctx.Session.OpenPopupId != null || ctx.Session.Interactions.CaptureOwner.HasValue) return false;
        for (UiNode? owner = ctx.Node; owner != null; owner = owner.Parent)
            if (owner.Kind.Length > 0 && !owner.IsArranged) return false;
        if (ctx.Session.ActiveEditNode != null && !ReferenceEquals(ctx.Session.ActiveEditNode, ctx.Node)) return false;
        UiControlState state = ctx.Session.GetControlState(ctx.Node.Id, binding);
        if (operation != UiToolOperation.SetDraft && state.Editor is not UiEditSession<T>) return false;
        if (operation != UiToolOperation.CancelEdit && !ctx.Bindings.IsWritable(binding)) return false;
        UiEditSession<T> editor = Editor(ctx, binding, format, parse);
        state.CommitRequested = state.DiscardRequested = false;
        try
        {
            editor.Observe(readModel());
            if (operation == UiToolOperation.SetDraft)
            {
                editor.Focus();
                // Setting a draft is deliberately local; only the explicit completion submits it.
                editor.Input(text!, true, false, false, request, readModel);
                editor.HoldSemanticDraft();
                return true;
            }
            if (operation == UiToolOperation.CancelEdit) editor.Cancel(readModel());
            else
            {
                if (!editor.Valid) return false;
                var target = InteractionTarget(ctx, binding, "editor");
                editor.Confirm(true, candidate => UiInteractionRequests.Activation(target,
                    ctx.Session.Interactions.Activate(target, new UiInputEligibility(true, ctx.Bindings.IsWritable(binding))), () => request(candidate)), readModel);
            }
            return true;
        }
        finally
        {
            // Match the native editor exit even when a parser/request/readback throws or closes the Host.
            try { if (!editor.Focused) ReleaseEditFocus(state, ctx.Session); }
            finally
            {
                if (ctx.Session.IsActive)
                {
                    if (editor.Focused) ctx.Session.NoteEditOpened(state, ctx.Node);
                    else ctx.Session.NoteEditClosed(state);
                    ctx.Node.MarkDirty();
                }
            }
        }
    }
    private bool ContentCoversEditor(UiLayoutRect rect, UiSession session, UiNode node, UiLayoutPoint windowPoint) => (session.PassBeganWithPrimaryPress || PointerPhase() != UiPointerPhase.None) && IsMouseOver(rect) && session.IsPointerOverHigherLayer(node, windowPoint);
    public UiEditSession<T> Editor<T>(UiWidgetContext ctx, string binding, Func<T, string> format, UiEditParser<T> parse)
    {
        RequireOwner(ctx);
        UiNode node = ctx.Node;
        return Editor(ctx.Session, node, binding, InteractionTarget(ctx, binding, "editor"), format, parse);
    }

    /// <summary>End native focus without submitting or discarding a participating composite's draft.</summary>
    public void SuspendEditor(UiWidgetContext ctx, string binding)
    {
        RequireOwner(ctx);
        UiNode node = ctx.Node;
        UiControlState state = ctx.Session.GetControlState(node.Id, binding);
        if (state.Editor is IUiEditState editor)
        {
            bool focused = editor.Focused;
            editor.Suspend();
            if (focused && node.HasRegion) node.MarkDirty();
        }
        state.CommitRequested = false;
        ReleaseEditFocus(state, ctx.Session);
        ctx.Session.NoteEditClosed(state);
    }

    private UiEditSession<T> Editor<T>(UiSession session, UiNode node, string binding, UiInteractionTarget target, Func<T, string> format, UiEditParser<T> parse)
    {
        UiControlState state = session.GetControlState(node.Id, binding);
        if (node.EditingState != null && !ReferenceEquals(node.EditingState, state))
        {
            UiControlState previous = node.EditingState;
            previous.CommitRequested = previous.DiscardRequested = false;
            if (previous.Editor is IUiEditState previousEditor)
                previousEditor.Suspend();
            previous.Editor = null;
            ReleaseEditFocus(previous, session);
            session.NoteEditClosed(previous);
        }

        node.EditingState = state;
        if (state.Editor is not UiEditSession<T> editor || state.EditorTarget?.Equals(target) != true)
        {
            session.NoteEditClosed(state);
            ReleaseEditFocus(state, session);
            if (state.Editor is IUiEditState priorEditor)
                priorEditor.Suspend();
            editor = new UiEditSession<T>(format, parse);
            state.Editor = editor;
            state.EditorTarget = target;
            state.CommitRequested = state.DiscardRequested = false;
            if (node.HasRegion) node.MarkDirty();
        }

        if (node.HasRegion && !editor.RegionFunctionsMatch(format, parse)) node.MarkDirty();
        editor.Configure(format, parse);
        return editor;
    }

    public void Edit<T>(UiLayoutRect rect, UiWidgetContext ctx, string binding, T model, Func<T, string> format, UiEditParser<T> parse, bool live, bool multiline, Action<T> request, Func<T> readModel)
    {
        RequireOwner(ctx);
        UiSession session = ctx.Session;
        UiNode node = ctx.Node;
        UiControlState state = session.GetControlState(node.Id, binding);
        UiEditSession<T> editor = Editor(ctx, binding, format, parse);
        bool writable = ctx.Bindings.IsWritable(binding);
        bool available = !IsInputDisabled(node) && session.PointerInputAllowed && session.IsInputGeometryReliable;
        bool covered = IsCoveredByPopup(session) || ContentCoversEditor(rect, session, node, WindowPointer(ctx));
        bool press = CanReceivePointerPress(rect, ctx) && IsPointerDown();
        // PATCH3 item 3: the eligibility-gated request delegate is defined BEFORE the modern early-exit so
        // the displaced-field settlement runs the SAME session.Interactions.Activate chain as DriveEditor
        // (closure only costs anything when Confirm actually dispatches it).
        void Request(T candidate)
        {
            UiInteractionResult operation = session.Interactions.Activate(InteractionTarget(ctx, binding, "editor"), new UiInputEligibility(available, writable));
            UiInteractionRequests.Activation(InteractionTarget(ctx, binding, "editor"), operation, () => request(candidate));
        }
        if (session.ModernTrack && !ReferenceEquals(session.ActiveEditState, state))
        {
            // FL09-SINGLE-TEXT-PROXY (PATCH1 item 1.2: gated on the MODERN TRACK, not the closed domain,
            // so ordinary-bound pages - the US sparse fields - get the 0-idle / 1-active single proxy
            // with ZERO author boilerplate). A field that neither owns the proxy, nor carries a deferred
            // settle request, nor was validly pressed this pass is never handed to the native editor at
            // all; the funnel itself paints the pure FL shell with the effective Editor run and the real
            // editor-style insets, inside the isolated paint outlet (rulings 1/2/7, PATCH1 items 6/7/8).
            bool settling = state.CommitRequested || state.DiscardRequested;
            // Ruling 1: an OS composition continues only for its existing owner; a global composition
            // never activates an arbitrary box.
            bool compositionBlocks = Input.Composing && session.ActiveEditState != null;
            if (!settling && !(press && !compositionBlocks))
            {
                editor.Observe(model);
                if (editor.Focused)
                {
                    bool hadFocus = editor.Focused, hadDraft = editor.HasDraft, hadModified = editor.Modified, hadValid = editor.Valid;
                    // PATCH3 item 3 (audit landmine 2, "upward A<-B"): the proxy was taken this pass by an
                    // earlier-drawn field after a primary press OUTSIDE this rect - that is exactly the
                    // legacy IsFocusLost blur. Settle with the same ordinary-blur semantics through the
                    // Request eligibility chain (Confirm(false) publishes a valid draft, keeps an invalid
                    // one); mid-composition, defer to the native owner instead (no auto commit).
                    if (!Input.Composing && IsFocusLost(rect, session))
                    {
                        if (writable) editor.Confirm(false, Request, readModel);
                        else editor.Suspend();
                    }
                    else editor.Suspend();
                    ReleaseEditFocus(state, session);
                    if (ReferenceEquals(session.ActiveEditState, state)) session.NoteEditClosed(state);
                    if (node.HasRegion && (hadFocus != editor.Focused || hadDraft != editor.HasDraft
                        || hadModified != editor.Modified || hadValid != editor.Valid)) node.MarkDirty();
                }
                PaintPassiveShell(ctx, rect, editor.HasDraft ? editor.Draft : format(model), multiline);
                return;
            }
        }

        {
            UiTextRun text = UiTextFonts.For(ctx, purpose: UiTextPurpose.Editor);
            UiColour? colour = null;
            foreach (string slot in UiTextColourProperties.Names)
                if (ctx.Theme.ReadTextColour(slot).HasValue)
                {
                    colour = ctx.Properties.TextStyleSpec is UiElementSpec written
                        ? Widgets.AtomVocabulary.ResolveRole(written, ctx, node.IsDisabled ? false : writable).Text
                        : ctx.Theme.Styles.Resolve(node.IsDisabled ? UiStatusTone.Disabled : UiStatusTone.Neutral, writable: writable).Text;
                    break;
                }
            if (colour.HasValue && Execution is not IUiTextFontEditing)
                UiFitAudit.ReportStyleFallback(ctx.ElementPath, "Editor", "TextColor", "explicit colour", "host does not support Editor colour");
            UiLayoutRect editorWindow = new UiLayoutRect(rect.X + ctx.WindowOrigin.X, rect.Y + ctx.WindowOrigin.Y, rect.Width, rect.Height);
            DriveEditor(rect, editorWindow, session, node, state, editor, model, available, covered, writable, press, live, multiline, text, colour, Request, readModel, ctx, format);
        }
    }

    private void DriveEditor<T>(UiLayoutRect rect, UiLayoutRect editorWindow, UiSession session, UiNode node, UiControlState state, UiEditSession<T> editor, T model, bool available, bool covered, bool writable, bool focus, bool live, bool multiline, UiTextRun textRun, UiColour? colour, Action<T> request, Func<T> readModel, UiWidgetContext ctx, Func<T, string> format)
    {
        UiTextFont font = textRun.Font;
        state.EditorMultiline = multiline;
        string previousDraft = editor.Draft;
        bool previousFocus = editor.Focused, previousModified = editor.Modified, previousConflict = editor.Conflict;
        bool previousComposition = state.RegionComposition;
        editor.Observe(model);
        UiControlKey controlName = EditControlName(session, state);
        if (Execution.HasFocus(controlName))
            editor.Focus();
        try
        {
            if (state.DiscardRequested)
            {
                state.DiscardRequested = state.CommitRequested = false;
                editor.Cancel(readModel());
                ReleaseEditFocus(state, session);
                return;
            }

            if (!available)
            {
                editor.Suspend();
                ReleaseEditFocus(state, session);
                state.CommitRequested = false;
                return;
            }

            if (covered)
            {
                // PATCH3 item 6 (audit landmine 5 / r3 "all shells vanished"): legacy keeps its verbatim
                // early return. On the modern track an UNFOCUSED covered field paints its shell (a covered
                // box must stay visible under an open popup - it never disappears with the hover yield),
                // and a pointer-phase covered press must not leak through the popup into the field. A
                // FOCUSED proxy on a non-pointer pass (Layout/Repaint/KeyDown) FALLS THROUGH to the native
                // call so RW 1.7 DropFocusOfUndrawnField never silently drops the active focus or IME.
                if (!session.ModernTrack) return;
                bool pointerPhase = IsPointerDown() || IsPointerDragging() || IsPointerUp();
                if (!editor.Focused || pointerPhase)
                {
                    PaintPassiveShell(ctx, rect, editor.HasDraft ? editor.Draft : format(model), multiline);
                    return;
                }
            }
            if (session.ModernTrack)
            {
                bool composingNow = Input.Composing;
                if (!editor.Focused && !focus)
                {
                    // Deferred settle on the passive shell: reconcile an explicit commit without ever
                    // touching the native control (the draft stays visible through the shell paint).
                    if (state.CommitRequested && writable) editor.Confirm(true, request, readModel);
                    state.CommitRequested = false;
                    ReleaseEditFocus(state, session);
                    return;
                }
                if (editor.Focused && !composingNow && !session.IntersectsEffectiveClip(editorWindow))
                {
                    // Ruling 3: scroll occlusion suspends the proxy and preserves the draft, the invalid
                    // state and the conflict state - never an auto-blur commit. The shell repaints the
                    // retained draft when the field scrolls back in.
                    editor.Suspend();
                    ReleaseEditFocus(state, session);
                    state.CommitRequested = false;
                    session.ActiveEditorWindowRect = null;
                    return;
                }
            }
            if (focus)
                editor.Focus();
            if (session.ModernTrack && (editor.Focused || focus))
                session.ActiveEditorWindowRect = editorWindow;
            bool composing = Input.Composing;
            bool confirm = editor.Focused && !composing && (state.CommitRequested || (IsEnterPressed() && (!multiline || Input.Control)));
            bool blur = editor.Focused && IsFocusLost(rect, session);
            // Confirm before the native text control uses Return. Composition owns its own Return/Escape.
            if (confirm)
            {
                state.CommitRequested = false;
                if (writable)
                    editor.Confirm(true, request, readModel);
                ReleaseEditFocus(state, session);
                ConsumeKeyEvent();
            }
            else if (blur)
            {
                if (writable)
                    editor.Confirm(false, request, readModel);
                else
                    editor.Suspend();
                ReleaseEditFocus(state, session);
            }

            if (!session.IsActive)
                return;
            // PATCH3 item 4 (audit landmine 3): once confirm/blur has ENDED this edit on a modern pass and
            // no fresh press is activating it, this frame must not consume another native TextField -
            // painting the shell instead keeps the strict 2/2/2/2 native footprint (one handoff frame then
            // never costs A + B + guard).
            if (session.ModernTrack && !focus && !editor.Focused && !composing)
            {
                PaintPassiveShell(ctx, rect, editor.HasDraft ? editor.Draft : format(model), multiline);
                return;
            }
            UiNativeEdit nativeRequest = new UiNativeEdit(controlName, rect, editor.Draft, font.Alias, multiline, writable, editor.Focused, composing);
        // PATCH1 item 3: a modern first-press handoff activates through the raw MouseDown only; the
        // adapter then skips its pre-emptive GUI.FocusControl so the native selection anchor survives.
        if (session.ModernTrack && focus && !previousFocus)
            nativeRequest = nativeRequest.WithPointerActivation();
            UiNativeEditResult native = Execution is IUiTextFontEditing sized
                ? sized.Edit(new UiTextEdit(nativeRequest, font, colour)) : Execution.Edit(nativeRequest);
            UiColour? actualColour = Execution is IUiTextFontEditing ? colour : null;
            if (textRun.Requested.Size.HasValue || colour.HasValue) UiFitAudit.CheckText(rect, native.Text, textRun, actualColour, !multiline);
            node.Properties.TextPaints[UiTextPurpose.Editor] = new UiTextPaintFact(font, actualColour, "native-editor");
#if FER_DEV || FER_TOOLS
            UiDiagnosticHub.ActiveSubscription?.Geometry?.NoteText(node.Id.Key, UiTextPurpose.Editor, font, actualColour, "native-editor");
#endif
            string typed = native.Text;
            if (native.Consumed)
                Input.Consume();
            if (!confirm && !blur && native.Focused)
                editor.Focus();
            // Preserve the original primitive condition: a native change without a held edit is immediate.
            bool nativeChanged = !string.Equals(typed, editor.Draft, StringComparison.Ordinal);
            editor.Input(typed, writable, composing, live || (!editor.Focused && nativeChanged), request, readModel);
            if (!session.IsActive)
                return;
            if (composing && IsCompositionKey())
                ConsumeKeyEvent();
        }
        finally
        {
            if (!editor.Focused)
                ReleaseEditFocus(state, session);
            if (session.IsActive)
            {
                state.RegionComposition = Input.Composing;
                if (!string.Equals(previousDraft, editor.Draft, StringComparison.Ordinal) || previousFocus != editor.Focused
                    || previousModified != editor.Modified || previousConflict != editor.Conflict || previousComposition != state.RegionComposition)
                    if (node.HasRegion) node.MarkDirty();
                if (multiline && !string.Equals(previousDraft, editor.Draft, StringComparison.Ordinal))
                    node.MarkDirty();
                if (editor.Focused)
                    session.NoteEditOpened(state, node);
                else
                    session.NoteEditClosed(state);
            }
        }
    }

    internal bool NativeCompositionActive => Input.Composing;

    internal bool NativeMultilineReturn(UiControlState edit) => edit.EditorMultiline && IsEnterPressed() && !Input.Control;
    private bool IsCompositionKey() => Input.Phase == UiFramePhase.KeyDown && (IsEnterPressed() || Input.Key == UiKey.Escape);
    private UiControlKey EditControlName(UiSession session, UiControlState state) => new UiControlKey("fl-edit/" + session.Identity + "/" + state.EditorTarget?.Node + "/" + state.EditorTarget?.TargetScope);
    internal void ReleaseEditFocus(UiControlState state, UiSession session)
    {
        IUiExecution? execution=session.CurrentExecution;
        if (execution?.HasFocus(EditControlName(session, state))==true)
            execution.ReleaseFocus(EditControlName(session, state));
    }

    /// <summary>
    /// PATCH1 items 6/7/8: the inactive field shell - background/border plus the current value or the
    /// retained draft, drawn with the SAME effective Editor run and the REAL editor-style text insets
    /// (padding + content offset, both axes; theme-spacing fallback records one style note), committed
    /// through the isolated paint outlet so RW 1.7 answers with backend.DrawText and never with a
    /// pending-name-consuming label path. Pure display: no bindings read, no input, no focus claim.
    /// </summary>
    internal void PaintPassiveShell(UiWidgetContext ctx, UiLayoutRect rect, string shown, bool multiline) // PATCH2: surfaced through UiEditShell for region Paint adopters
    {
        // PATCH3 item 5 (L4-1): pure display follows T3 - on Layout/MouseDown/ScrollWheel/KeyDown passes
        // the shell contributes nothing, and drawing there would waste box/measure calls and pollute
        // RecordPaint plus the fit audit outside the display phase.
        if (Input.Phase != UiFramePhase.Repaint) return;
        UiThemeDraw.Surface(Drawing, rect, ctx.Theme, ctx.Theme[UiPaletteRole.ControlSurface], ctx.Theme[UiPaletteRole.Border]);
        UiTextRun text = UiTextFonts.For(ctx, purpose: UiTextPurpose.Editor);
        // PATCH3 item 5: a disabled inactive box shows the SAME Disabled ink as the compatible track.
        UiColour colour = ctx.Theme.Styles.Resolve(IsInputDisabled(ctx.Node) ? UiStatusTone.Disabled : UiStatusTone.Neutral).Text;
        UiLayoutRect inner;
        IUiExecution? native = Execution is IUiExecutionOwner owner ? owner.NativeOwner : Execution;
        if (native is IUiEditorTextInsets insets && insets.HasEditorInsets(multiline))
            inner = insets.EditorTextInner(rect, multiline);
        else
        {
            float pad = ctx.Theme.Geometry.Spacing;
            inner = new UiLayoutRect(rect.X + pad, rect.Y, Math.Max(1f, rect.Width - pad * 2f), rect.Height);
            UiFitAudit.ReportStyleFallback(ctx.ElementPath, "Editor", "ShellInsets", "editor-style padding", "backend reports no editor insets; theme spacing used");
        }
        IsolatePaint(() => text.Draw(inner, shown, colour));
        UiTextFonts.RecordPaint(ctx, UiTextPurpose.Editor, text.Font, colour, "proxy-shell");
    }

    /// <summary>Runs one pure display block inside the backend's label-style isolation when the modern
    /// track is active and the backend can isolate; legacy and non-isolating backends run it verbatim.
    /// Never wraps a branch containing a native editor call (rulings 7/8).</summary>
    internal void IsolatePaint(Action paint)
    {
        IUiExecution? native = Execution is IUiExecutionOwner owner ? owner.NativeOwner : Execution;
        if (session.ModernTrack && native is IUiIsolatedPaint isolated && isolated.CanIsolatePaint) isolated.IsolatePaint(paint);
        else paint();
    }
}