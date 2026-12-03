using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;
using Verse;
#if FER_RW17
using UnityStubs.Gui;
#endif

namespace FerriteLib.UiKit.Kernel;
/// <summary>Explicit 1.6 execution owner. Native identities and supplier resources never enter the retained core.</summary>
public sealed class VerseUiExecution : IUiExecution, IDisposable
#if FER_RW17
    , IUiRegionOnlyIsolatedPaint
#else
    , IUiIsolatedPaint
#endif
    , IUiFixedNativeSlots
    , IUiEditorTextInsets
{
    // FL09-WAVE2A ruling 5 + PATCH1 item 2: STRICTLY constant per-pass native ID footprint = 2.
    // Frame start reserves the capture-guard slot; the editor slot is consumed by the real
    // TextField/TextArea call when a proxy draws, otherwise completed as a passive placeholder at
    // frame end (never both, never neither). Reserve happens in UiHost.DrawFrame before dispatch;
    // Complete happens after the draw walk, before EndFrame.
    private static readonly UiControlKey FixedCaptureGuard = new UiControlKey("fl-fixed/capture-guard");
    private static readonly UiControlKey FixedEditorIdle = new UiControlKey("fl-fixed/editor-idle");
    private bool editorCalledThisPass;
    UiControlKey IUiFixedNativeSlots.ReserveCaptureGuardSlot()
    {
        editorCalledThisPass = false;
        PrepareControl(FixedCaptureGuard);
        return FixedCaptureGuard;
    }
    void IUiFixedNativeSlots.NoteNativeEditorDrawn() => editorCalledThisPass = true;
    void IUiFixedNativeSlots.CompleteFixedPassSlots()
    {
        if (!editorCalledThisPass) PrepareControl(FixedEditorIdle);
        editorCalledThisPass = false;
    }

    // PATCH1 item 7 + PATCH2 item 3: the real editor-style text inner box, answered PER REQUESTED STYLE
    // (a missing multiline style must report "not capable" so the caller falls back AND records the note).
    bool IUiEditorTextInsets.HasEditorInsets(bool multiline)
        => multiline ? Verse.Text.CurTextAreaStyle != null : Verse.Text.CurTextFieldStyle != null;
    UiLayoutRect IUiEditorTextInsets.EditorTextInner(UiLayoutRect outer, bool multiline)
    {
        GUIStyle style = multiline ? Verse.Text.CurTextAreaStyle : Verse.Text.CurTextFieldStyle;
        if (style == null) return outer; // defensive: callers gate on HasEditorInsets(multiline) first
        RectOffset pad = style.padding;
        Vector2 offset = style.contentOffset; // Real Unity surface on both game targets: contentOffset is a Vector2.
        float left = (pad?.left ?? 0) + offset.x, right = (pad?.right ?? 0) + offset.x;
        float top = (pad?.top ?? 0) + offset.y, bottom = (pad?.bottom ?? 0) + offset.y;
        return new UiLayoutRect(outer.X + left, outer.Y + top, Math.Max(1f, outer.Width - left - right), Math.Max(1f, outer.Height - top - bottom));
    }

#if FER_RW17
    // Only the original region Paint promises it has no native operations or control names.
    // Unknown backends and all legacy Draw continue their synchronous native path.
    private int regionPaintDepth;
    bool IUiRegionOnlyIsolatedPaint.CanValidateMetricReceipts(ITextMetrics ruler)
        => ruler is VerseTextMetrics || ruler is VerseFerriteTextMetrics;
#endif
    // Isolate the mutable label styles; no native focus, hot control, or editor styles are owned.
    bool IUiIsolatedPaint.CanIsolatePaint =>
#if FER_RW17
        GuiBackend.Current is RimWorldWaylith.Imgui.ImGuiGuiBackend &&
#endif
        Verse.Text.fontStyles.Length == 3
        && Verse.Text.fontStyles[0] != null && Verse.Text.fontStyles[1] != null && Verse.Text.fontStyles[2] != null;

    void IUiIsolatedPaint.IsolatePaint(Action paint)
    {
        var a = new LabelStyleState(Verse.Text.fontStyles[0]);
        var b = new LabelStyleState(Verse.Text.fontStyles[1]);
        var c = new LabelStyleState(Verse.Text.fontStyles[2]);
#if FER_RW17
        regionPaintDepth++;
#endif
        try { paint(); }
        finally
        {
#if FER_RW17
            regionPaintDepth--;
#endif
            c.Restore(); b.Restore(); a.Restore();
        }
    }

    private readonly struct LabelStyleState
    {
        private readonly GUIStyle style;
        private readonly TextAnchor alignment;
        private readonly bool wrap;
        private readonly int size;
        internal LabelStyleState(GUIStyle style)
        { this.style = style; alignment = style.alignment; wrap = style.wordWrap; size = style.fontSize; }
        internal void Restore() { style.alignment = alignment; style.wordWrap = wrap; style.fontSize = size; }
    }
    private readonly Dictionary<UiControlKey, int> controls = new();
    private UiFrame? frame;
    private UiControlKey? captureOwner;
    private UiControlKey? focusedEdit;
    public VerseUiImages Images { get; } = new VerseUiImages();

    /// <summary>
    /// Reads the current processed native event phase (not the raw phase or last captured frame).
    /// Read in the native GUI callback, including before frame capture; no event yields None.
    /// Does not capture or consume input, change native control identity, or imply input eligibility.
    /// </summary>
    public static UiFramePhase CurrentPhase
    {
        get
        {
            Event? e = Event.current;
            return e == null ? UiFramePhase.None : Phase(e.type);
        }
    }

    public UiFrame CaptureFrame(bool inputAllowed = true)
    {
        int held = captureOwner.HasValue && HasCapture(captureOwner.Value) ? Control(captureOwner.Value) : 0;
        controls.Clear();
        if (held != 0)
            controls.Add(captureOwner!.Value, held);
        else
            captureOwner = null;
        Event? e = Event.current;
        frame = new UiFrame(e == null ? UiFramePhase.None : Phase(e.type), e == null ? default : Point(e.mousePosition), e == null ? UiFramePhase.None : Phase(e.rawType), e?.button ?? 0, e?.delta.y ?? 0, e == null ? UiKey.None : Key(e.keyCode), e?.control ?? false, e?.command ?? false, e?.shift ?? false, Input.compositionString.Length != 0, inputAllowed);
        return frame;
    }

    // Native values have obsolete same-value aliases; Enum.ToString() need not choose the canonical name.
    private static UiFramePhase Phase(EventType type) => type switch
    {
        EventType.Layout => UiFramePhase.Layout,
        EventType.Repaint => UiFramePhase.Repaint,
        EventType.MouseDown => UiFramePhase.MouseDown,
        EventType.MouseUp => UiFramePhase.MouseUp,
        EventType.MouseDrag => UiFramePhase.MouseDrag,
        EventType.MouseMove => UiFramePhase.MouseMove,
        EventType.ScrollWheel => UiFramePhase.ScrollWheel,
        EventType.KeyDown => UiFramePhase.KeyDown,
        EventType.KeyUp => UiFramePhase.KeyUp,
        EventType.ValidateCommand => UiFramePhase.ValidateCommand,
        EventType.ExecuteCommand => UiFramePhase.ExecuteCommand,
        EventType.Used => UiFramePhase.Used,
        EventType.Ignore => UiFramePhase.Ignore,
        _ => UiFramePhase.None
    };
    private static UiKey Key(KeyCode key) => key switch
    {
        KeyCode.UpArrow => UiKey.Up,
        KeyCode.DownArrow => UiKey.Down,
        KeyCode.LeftArrow => UiKey.Left,
        KeyCode.RightArrow => UiKey.Right,
        _ => Enum.TryParse(key.ToString(), out UiKey k) ? k : UiKey.None
    };
    public static UiLayoutRect Rect(Rect r) => new(r.x, r.y, r.width, r.height);
    public static Rect Rect(UiLayoutRect r) => new(r.X, r.Y, r.Width, r.Height);
    public static UiLayoutPoint Point(Vector2 p) => new(p.x, p.y);
    public static Vector2 Point(UiLayoutPoint p) => new(p.X, p.Y);
    public static UiColour Colour(Color c) => new(c.r, c.g, c.b, c.a);
    public static Color Colour(UiColour c) => new(c.Red, c.Green, c.Blue, c.Alpha);
    public void PrepareControl(UiControlKey key)
    {
        // Logical names may repeat in another execution owner. Keep the native hint owner-scoped;
        // only the native allocator decides the resulting ID and sequence remains part of that mapping.
        int allocated = GUIUtility.GetControlID(unchecked(key.GetHashCode()*397 ^ Images.Scope.GetHashCode()), FocusType.Passive);
        if (captureOwner != key || !HasCapture(key))
            controls[key] = allocated;
    }

    private int Control(UiControlKey key) => controls.TryGetValue(key, out int id) ? id : throw new InvalidOperationException("Unprepared native control: " + key);
    public bool HasCapture(UiControlKey key) => controls.TryGetValue(key, out int id) && GUIUtility.hotControl == id;
    public bool CaptureAvailable => GUIUtility.hotControl == 0;

    public void Capture(UiControlKey key)
    {
        GUIUtility.hotControl = Control(key);
        captureOwner = key;
    }

    public void Release(UiControlKey key)
    {
        if (HasCapture(key))
            GUIUtility.hotControl = 0;
        if (captureOwner == key)
            captureOwner = null;
    }

    private string FocusName(UiControlKey key) => "fl-native/" + Images.Scope.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/" + key.Key;
    public bool HasFocus(UiControlKey key) => GUI.GetNameOfFocusedControl() == FocusName(key);
    public void ReleaseFocus(UiControlKey key)
    {
        if (focusedEdit == key) focusedEdit = null; // FL09-WAVE2A: the idle editor placeholder returns as soon as the proxy ends.
        if (HasFocus(key))
            GUI.FocusControl(null);
    }

    public UiNativeEditResult Edit(UiNativeEdit request)
        => EditCore(request, null, null);

    internal UiNativeEditResult EditText(UiTextEdit request)
        => EditCore(request.Edit, request.Font.Size, request.Colour);

    private UiNativeEditResult EditCore(UiNativeEdit request, int? size, UiColour? ink)
    {
        string result = request.Text;
        WithState(() =>
        {
            Verse.Text.Font = UiKitFonts.ToGameFont(request.Font);
            GUI.SetNextControlName(FocusName(request.Control));
            // PATCH1 item 3: pointer activation must NOT pre-call GUI.FocusControl - it would reset the
            // native MouseDown selection anchor (Shift+drag). Only the programmatic focus path
            // (semantic ops / held edit continuation) claims focus by name here. For pointer activation
            // the raw, unconsumed MouseDown is passed straight to the native editor below.
            if (request.Focus && !HasFocus(request.Control) && !request.PointerActivation)
                GUI.FocusControl(FocusName(request.Control));
            if (HasFocus(request.Control))
                focusedEdit = request.Control;
            Event? current = Event.current;
            if (HasFocus(request.Control) && !request.Writable)
            {
                if (current?.type == EventType.KeyDown)
                {
                    KeyCode key = current.keyCode;
                    bool shortcut = current.control || current.command;
                    bool copy = shortcut && (key == KeyCode.A || key == KeyCode.C);
                    bool navigation = key == KeyCode.UpArrow || key == KeyCode.DownArrow || key == KeyCode.LeftArrow || key == KeyCode.RightArrow || key == KeyCode.Home || key == KeyCode.End || key == KeyCode.PageUp || key == KeyCode.PageDown;
                    if (!copy && !navigation)
                        current.Use();
                }

                if ((current?.type == EventType.ExecuteCommand || current?.type == EventType.ValidateCommand) && current.commandName != "Copy" && current.commandName != "SelectAll")
                    current.Use();
            }

            if (ink.HasValue)
            {
                GUI.color = Colour(UiColour.White);
                GUI.contentColor = Colour(ink.Value);
            }
            string DrawEditor() => request.Multiline ? Verse.Widgets.TextArea(Rect(request.Rect), request.Text, !request.Writable) : Verse.Widgets.TextField(Rect(request.Rect), request.Text);
            // PATCH1 item 2 + PATCH2 item 3: the real native editor call is the pass's editor-slot
            // consumption (single contract entry, no dead interface member); frame-end completion must not
            // add the idle placeholder after it.
            ((IUiFixedNativeSlots)this).NoteNativeEditorDrawn();
            result = size.HasValue ? SizedEditor(request.Multiline, size.Value, DrawEditor) : DrawEditor();
            // PATCH1 item 3: a pointer-activated editor claims keyboard control from the raw MouseDown
            // inside the native call; record it as this execution's focused edit afterwards.
            if (HasFocus(request.Control))
                focusedEdit = request.Control;
        });
        bool consumed = Event.current?.type == EventType.Used;
        if (consumed)
            frame?.Consume();
        return new UiNativeEditResult(result, HasFocus(request.Control), consumed);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static string SizedEditor(bool multiline, int size, Func<string> draw)
    {
        GUIStyle style = multiline ? Verse.Text.CurTextAreaStyle : Verse.Text.CurTextFieldStyle;
        int previous = style.fontSize;
        try { style.fontSize = size; return draw(); }
        finally { style.fontSize = previous; }
    }

    public void ConsumeEvent()
    {
        Event.current?.Use();
        frame?.Consume();
    }

    public void WithState(Action action)
    {
        GameFont font = Verse.Text.Font;
        TextAnchor anchor = Verse.Text.Anchor;
        bool wrap = Verse.Text.WordWrap;
        Color colour = GUI.color, background = GUI.backgroundColor, content = GUI.contentColor;
        bool enabled = GUI.enabled;
        try
        {
            action();
        }
        finally
        {
            Verse.Text.Font = font;
            Verse.Text.Anchor = anchor;
            Verse.Text.WordWrap = wrap;
            GUI.color = colour;
            GUI.backgroundColor = background;
            GUI.contentColor = content;
            GUI.enabled = enabled;
        }
    }

    public void Scroll(UiLayoutRect viewport, UiLayoutRect content, UiLayoutPoint position, bool showScrollbar, Action<UiLayoutPoint> body)
    {
        Vector2 offset = Point(position);
        Verse.Widgets.BeginScrollView(Rect(viewport), ref offset, Rect(content), showScrollbar);
        try
        {
            if (Event.current?.type == EventType.Used)
                frame?.Consume();
            body(Point(offset));
        }
        finally
        {
            Verse.Widgets.EndScrollView();
        }
    }

    public void Clip(UiLayoutRect bounds, Action body)
    {
        GUI.BeginGroup(Rect(bounds));
        try
        {
            body();
        }
        finally
        {
            GUI.EndGroup();
        }
    }

    public void Fill(UiLayoutRect rect, UiColour colour) => WithState(() => Verse.Widgets.DrawBoxSolid(Rect(rect), Colour(colour)));
    public void Text(UiLayoutRect rect, string text, UiFont font, UiColour colour, UiTextAnchor anchor, bool wrap)
    {
        WithState(() =>
        {
            Verse.Text.Font = UiKitFonts.ToGameFont(font);
            Verse.Text.Anchor = (TextAnchor)(int)anchor;
            Verse.Text.WordWrap = wrap;
            GUI.color = Colour(colour);
#if FER_RW17
            // GUI.Label consumes a pending native control name on 1.7, even for a label.
            // A new pure Paint must not do so. Use the stock label's public drawing backend
            // with its actual style/padding/clipping and tint. The ordinary native Label below
            // is untouched, so legal old authors retain control-name and focus ordering.
            if (regionPaintDepth != 0)
            {
                IGuiBackend backend = GuiBackend.Current;
                GUIStyle style = VerseFerriteTextMetrics.CurrentLabelStyle();
                Rect position = Rect(rect);
                bool clipped = style.clipping == TextClipping.Clip;
                if (!clipped || position.width > 0f && position.height > 0f)
                {
                    Rect content = new(position.x + style.padding.left + style.contentOffset.x,
                        position.y + style.padding.top + style.contentOffset.y,
                        Math.Max(0f, position.width - style.padding.horizontal),
                        Math.Max(0f, position.height - style.padding.vertical));
                    Color tint = GUI.color * GUI.contentColor;
                    if (!GUI.enabled) tint.a *= 0.5f;
                    backend.DrawText(content, text, style.FontIndex, style.fontSize, style.fontStyle,
                        style.alignment, style.wordWrap, tint, clipped ? position : default);
                }
                return;
            }
#endif
            Verse.Widgets.Label(Rect(rect), text);
        });
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    internal void TextSized(UiLayoutRect rect, string text, UiTextFont font, UiColour colour, UiTextAnchor anchor, bool wrap)
    {
        if (!font.Size.HasValue) { Text(rect, text, font.Alias, colour, anchor, wrap); return; }
        VerseFerriteTextMetrics.WithFontSize(font, wrap, () => { Text(rect, text, font.Alias, colour, anchor, wrap); return 0; });
    }

    public void Line(UiLayoutPoint from, UiLayoutPoint to, UiColour colour, float width) => WithState(() => Verse.Widgets.DrawLine(Point(from), Point(to), Colour(colour), width));
    public void Image(UiLayoutRect rect, UiImage image, UiColour tint)
    {
        Texture? texture = Images.Resolve(image);
        if (texture != null)
            WithState(() =>
            {
                GUI.color = Colour(tint);
                GUI.DrawTexture(Rect(rect), texture, ScaleMode.StretchToFill, true);
            });
    }

    public void Tooltip(UiLayoutRect rect, string text) => TooltipHandler.TipRegion(Rect(rect), text);
    public void Warning(string message) => Log.Warning(message);
    public void Dispose()
    {
        try
        {
            if (focusedEdit.HasValue) ReleaseFocus(focusedEdit.Value);
        }
        finally
        {
            try { foreach (var key in controls.Keys) Release(key); }
            finally
            {
                controls.Clear();
                captureOwner = focusedEdit = null;
                Images.Dispose();
                frame = null;
            }
        }
    }
}

/// <summary>Owns references, not textures. Release and Dispose never destroy supplier resources.</summary>
public sealed class VerseUiImages : IDisposable
{
    private static long nextScope;
    private readonly long scope = Interlocked.Increment(ref nextScope);
    internal long Scope => scope;
    private readonly Dictionary<int, Texture> textures = new();
    private int nextKey;
    public UiImage Add(Texture texture)
    {
        if (texture == null)
            throw new ArgumentNullException(nameof(texture));
        int key = ++nextKey;
        textures.Add(key, texture);
        return new UiImage(scope, key, texture.width, texture.height);
    }

    public void Release(UiImage image)
    {
        if (image.Scope == scope)
            textures.Remove(image.Key);
    }

    internal Texture? Resolve(UiImage image) => image.Scope == scope && textures.TryGetValue(image.Key, out Texture? texture) ? texture : null;
    public void Dispose() => textures.Clear();
}
