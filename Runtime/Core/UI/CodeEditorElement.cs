using System;
using System.Collections.Generic;
using UnityEngine;
using FontAsset = UnityEngine.TextCore.Text.FontAsset;
using UnityEngine.UIElements;

namespace Hitbox.Code
{
    /// <summary>
    /// A code editor: coloured, editable text with line numbers, auto-indent and its own undo,
    /// for Editor windows, Inspectors and runtime UI documents alike.
    /// </summary>
    /// <remarks>
    /// Typing, the caret, selection and input methods are left to Unity's multiline
    /// <see cref="TextField"/>, which already does them properly on every platform. Everything
    /// else is built around it:
    /// <list type="bullet">
    /// <item>The text lives in a <see cref="CodeDocument"/>. The field is a view of part of it
    /// and is told what to show; what the user types in the field is turned back into an edit
    /// on the document.</item>
    /// <item>The field holds only the lines near the screen (see <see cref="TextWindow"/>),
    /// because it re-lays-out all of its text on every keystroke.</item>
    /// <item>Colour comes from a <see cref="CodeColorizerMode">colourizer</see> that paints the
    /// field's glyphs; the text in the field is never anything but the plain source.</item>
    /// <item>Keys the field would mishandle (Tab, Enter, Escape, undo) are taken before it
    /// sees them.</item>
    /// </list>
    /// </remarks>
    [UxmlElement]
    public sealed partial class CodeEditorElement : VisualElement
    {
        #region Fields

        public const string UssClassName = "hb-code";
        public const string LightClassName = "hb-code--light";
        public const string FocusedClassName = "hb-code--focused";
        public const string GutterClassName = "hb-code__gutter";
        public const string GutterHiddenClassName = "hb-code__gutter--hidden";
        public const string LineNumberClassName = "hb-code__line-number";
        public const string LineNumberCurrentClassName = "hb-code__line-number--current";
        public const string ScrollClassName = "hb-code__scroll";
        public const string CanvasClassName = "hb-code__canvas";
        public const string CurrentLineClassName = "hb-code__current-line";
        public const string CurrentLineShownClassName = "hb-code__current-line--shown";
        public const string FieldClassName = "hb-code__field";
        public const string TextClassName = "hb-code__text";

        private const string StyleSheetPath = "Hitbox.Code/CodeEditor";
        private const int DefaultWindowMargin = 60;
        private const long TickIntervalMs = 15;

        private readonly VisualElement _gutter;
        private readonly ScrollView _scroll;
        private readonly VisualElement _canvas;
        private readonly VisualElement _currentLine;
        private readonly DiagnosticLayer _marks;
        private readonly TextField _field;
        private readonly TextElement _text;
        private readonly ITextSelection _fieldSelection;

        private readonly TextWindow _window = new TextWindow();
        private readonly CodeTheme _theme = new CodeTheme();

        private CodeDocument _document;
        private ICodeDocumentSource _source;
        private ICodeLanguageSession _session;
        private LineTokenStore _tokens;
        private IIndentationService _indentation;
        private CodeColorizer _colorizer;
        private CodeColorizerMode _colorizerMode = CodeColorizerMode.Auto;
        private IndentOptions _indentOptions = IndentOptions.Default;
        private bool _indentOptionsSet;
        private int _windowMargin = DefaultWindowMargin;
        private bool _showLineNumbers = true;
        private bool _bound;
        private bool _sessionIsEditor;
        private FontAsset _fontAsset;
        private float _fontSize;
        private bool _hasFocus;

        #endregion

        #region Events

        /// <summary>Raised when the user asks to save, with Ctrl+S or Cmd+S.</summary>
        public event Action<CodeEditorElement> SaveRequested;

        /// <summary>Raised after the caret or the selection has moved.</summary>
        public event Action<CodeEditorElement> SelectionChanged;

        #endregion

        #region Properties

        /// <summary>
        /// The text being edited. Never null: assigning null gives the editor a new empty
        /// document. Several editors may show one document.
        /// </summary>
        public CodeDocument Document
        {
            get => _document;
            set
            {
                if (ReferenceEquals(_document, value) && value != null) return;

                Unbind();

                _document = value ?? new CodeDocument();
                _selection = CodeSelection.At(0);
                _windowValid = false;
                _contentWidth = 0f;

                ResetFolding();

                if (panel != null) Bind();
            }
        }

        /// <summary>
        /// The whole text. Setting it replaces the document's content and forgets its undo
        /// history, as loading a file would.
        /// </summary>
        [UxmlAttribute("text")]
        public string Text
        {
            get => _document.GetText();
            set
            {
                if (string.Equals(_document.GetText(), value ?? string.Empty, StringComparison.Ordinal)) return;

                _document.SetText(value);

                // New content is read from the top, like a file just opened.
                if (_bound) ApplySelection(CodeSelection.At(0), true, false);
                else _selection = CodeSelection.At(0);
            }
        }

        /// <summary>The id of the language the text is written in, or null for plain text.</summary>
        [UxmlAttribute("language")]
        public string LanguageId
        {
            get => _document.LanguageId;
            set => _document.LanguageId = string.IsNullOrEmpty(value) ? null : value;
        }

        /// <summary>When true the text can be selected and copied but not changed.</summary>
        [UxmlAttribute("read-only")]
        public bool IsReadOnly
        {
            get => _field.isReadOnly;
            set => _field.isReadOnly = value;
        }

        /// <summary>Whether the column of line numbers is shown.</summary>
        [UxmlAttribute("show-line-numbers")]
        public bool ShowLineNumbers
        {
            get => _showLineNumbers;
            set
            {
                _showLineNumbers = value;
                _gutter.EnableInClassList(GutterHiddenClassName, !value);
                _decorDirty = true;
            }
        }

        /// <summary>Uses the light colour set instead of the dark one.</summary>
        [UxmlAttribute("light-theme")]
        public bool LightTheme
        {
            get => ClassListContains(LightClassName);
            set => EnableInClassList(LightClassName, value);
        }

        /// <summary>How token colours are put on screen.</summary>
        [UxmlAttribute("colorizer")]
        public CodeColorizerMode ColorizerMode
        {
            get => _colorizerMode;
            set
            {
                if (_colorizerMode == value && _colorizer != null) return;

                _colorizerMode = value;
                CreateColorizer();
            }
        }

        /// <summary>
        /// How Tab and auto-indent behave. Taken from the language until it is set here.
        /// </summary>
        public IndentOptions IndentOptions
        {
            get => _indentOptions;
            set
            {
                _indentOptions = value;
                _indentOptionsSet = true;

                InvalidateIndentGuides();

                // The width of a tab is part of the font.
                ApplyFont();
            }
        }

        /// <summary>
        /// The size of the text in pixels, or zero to use the stylesheet's
        /// <c>--hb-code-font-size</c>. For a size the user picks while the program runs; a
        /// fixed size belongs in a stylesheet.
        /// </summary>
        [UxmlAttribute("font-size")]
        public float FontSize
        {
            get => _fontSize;
            set
            {
                value = Math.Max(0f, value);

                if (Mathf.Approximately(_fontSize, value)) return;

                _fontSize = value;

                StyleLength size = FontSizeStyle;

                _text.style.fontSize = size;

                foreach (Label label in _lineLabels) label.style.fontSize = size;
                foreach (Label label in _foldPlaceholders) label.style.fontSize = size;

                _colorizer.Refresh();
                _metricsDirty = true;

                InvalidateGeometry();
            }
        }

        /// <summary>
        /// How many lines beyond the screen, above and below, are kept in the text field.
        /// More makes long scrolls smoother and every keystroke a little slower.
        /// </summary>
        public int WindowMargin
        {
            get => _windowMargin;
            set
            {
                _windowMargin = Math.Max(10, value);

                if (_bound) PlanWindow(false);
            }
        }

        /// <summary>
        /// Where the document came from. Passed to the language's services, some of which
        /// (a compiler, say) need to know the file.
        /// </summary>
        public ICodeDocumentSource Source
        {
            get => _source;
            set
            {
                if (ReferenceEquals(_source, value)) return;

                _source = value;

                if (_bound) RebuildSession();
            }
        }

        /// <summary>The language services for this editor's document. Null while the editor
        /// is not in a panel.</summary>
        public ICodeLanguageSession Session => _session;

        /// <summary>The colours in use, as read from the stylesheet.</summary>
        public CodeTheme Theme => _theme;

        /// <summary>The current selection, in document offsets.</summary>
        public CodeSelection Selection
        {
            get
            {
                // The field may have moved its caret since the last update.
                PullSelection();

                return _selection;
            }
        }

        /// <summary>
        /// How far the text is scrolled, in pixels. Setting it before the editor has been
        /// laid out is allowed; the position is taken up as soon as it can be.
        /// </summary>
        public Vector2 ScrollOffset
        {
            get => _scrollRestore ?? _scroll.scrollOffset;
            set
            {
                _scrollRestore = new Vector2(Math.Max(0f, value.x), Math.Max(0f, value.y));

                // Where the caller says, not wherever the caret happens to be.
                _revealPending = false;
            }
        }

        internal StyleLength FontSizeStyle => _fontSize > 0f ? new StyleLength(_fontSize) : new StyleLength(StyleKeyword.Null);

        internal TextField Field => _field;

        internal TextElement TextElement => _text;

        internal VisualElement Canvas => _canvas;

        internal TextWindow Window => _window;

        internal LineTokenStore Tokens => _tokens;

        #endregion

        #region Methods

        /// <summary>
        /// Selects from <paramref name="anchor"/> to <paramref name="caret"/> and scrolls the
        /// caret into view. Offsets outside the text are pulled back into it.
        /// </summary>
        public void Select(int anchor, int caret)
        {
            ApplySelection(new CodeSelection(anchor, caret), true, false);
        }

        /// <summary>
        /// Makes the editor as tall as its text instead of as tall as its container allows:
        /// never shorter than <paramref name="minLines"/> lines, and scrolling once the text
        /// passes <paramref name="maxLines"/>. For a short script in a form, where a fixed
        /// height would be either cramped or mostly empty.
        /// </summary>
        /// <param name="minLines">The fewest lines the editor is tall enough for.</param>
        /// <param name="maxLines">The most lines shown before it scrolls. Zero or less turns
        /// fitting off and leaves the height to the stylesheet again.</param>
        public void FitHeightToLines(int minLines, int maxLines)
        {
            if (maxLines <= 0)
            {
                if (_fitMaxLines <= 0) return;

                _fitMinLines = 0;
                _fitMaxLines = 0;
                _fittedHeight = 0f;

                style.height = StyleKeyword.Null;
                style.flexGrow = StyleKeyword.Null;
            }
            else
            {
                _fitMinLines = Math.Max(1, Math.Min(minLines, maxLines));
                _fitMaxLines = maxLines;

                // The stylesheet lets the editor grow to fill its container; a fitted one
                // must not.
                style.flexGrow = 0f;
            }

            UpdateCanvasSize();
        }

        /// <summary>
        /// Selects from <paramref name="anchor"/> to <paramref name="caret"/>, scrolling the
        /// caret into view only when <paramref name="scrollIntoView"/> is set. Pass false when
        /// putting back a remembered selection along with a remembered
        /// <see cref="ScrollOffset"/>.
        /// </summary>
        public void Select(int anchor, int caret, bool scrollIntoView)
        {
            ApplySelection(new CodeSelection(anchor, caret), scrollIntoView, false);
        }

        /// <summary>Takes back the newest edit.</summary>
        /// <returns>False when there was nothing to undo or the editor is read-only.</returns>
        public bool Undo()
        {
            return UndoOrRedo(true);
        }

        /// <summary>Reapplies the edit most recently undone.</summary>
        /// <returns>False when there was nothing to redo or the editor is read-only.</returns>
        public bool Redo()
        {
            return UndoOrRedo(false);
        }

        /// <summary>Scrolls so that the caret is on screen.</summary>
        public void ScrollToCaret()
        {
            RequestReveal();
        }

        private void OnAttachToPanel(AttachToPanelEvent evt)
        {
            CodeLanguageRegistry.Changed += OnLanguagesChanged;
            Bind();
        }

        private void OnDetachFromPanel(DetachFromPanelEvent evt)
        {
            CodeLanguageRegistry.Changed -= OnLanguagesChanged;
            Unbind();
        }

        // The editor only follows its document while it is in a panel. Out of one it holds no
        // subscriptions and no language services, so dropping an editor never leaks either.
        private void Bind()
        {
            if (_bound) return;

            _bound = true;
            _document.LanguageChanged += OnLanguageChanged;

            RebuildSession();
        }

        private void Unbind()
        {
            if (!_bound) return;

            _bound = false;
            _document.LanguageChanged -= OnLanguageChanged;
            _document.Changed -= OnDocumentChanged;

            DisposeSession();
        }

        private void RebuildSession()
        {
            DisposeSession();

            _sessionIsEditor = panel != null && panel.contextType == ContextType.Editor;
            _session = CodeLanguageRegistry.CreateSession(_document.LanguageId, new CodeSessionContext(_document, _source, _sessionIsEditor));

            ILineTokenizer tokenizer = _session.GetService<ILineTokenizer>();

            _tokens = tokenizer != null ? new LineTokenStore(_document, tokenizer) : null;
            _indentation = _session.GetService<IIndentationService>();
            _foldingProvider = _session.GetService<IFoldingProvider>();
            _foldRangesDirty = true;
            _indentGuidesDirty = true;

            CreateAnalysis();

            if (!_indentOptionsSet)
            {
                _indentOptions = _session.Language?.Configuration?.Indent ?? IndentOptions.Default;
                ApplyFont();
            }

            // Subscribed after the token store on purpose: handlers run in the order they were
            // added, and the tokens have to be up to date before the editor redraws from them.
            _document.Changed -= OnDocumentChanged;
            _document.Changed += OnDocumentChanged;

            SyncFromDocument();

            // Folds handed over before the editor knew its language can be checked now.
            ApplyPendingFolds();
        }

        private void DisposeSession()
        {
            HideCompletions();
            DisposeAnalysis();

            _tokens?.Dispose();
            _tokens = null;
            _indentation = null;
            _foldingProvider = null;
            _session?.Dispose();
            _session = null;
        }

        private void OnLanguageChanged(CodeDocument document)
        {
            if (_bound) RebuildSession();
        }

        private void OnLanguagesChanged()
        {
            if (_bound) RebuildSession();
        }

        private void CreateColorizer()
        {
            _colorizer?.Detach();

            CodeColorizerMode mode = _colorizerMode;

#if UNITY_6000_5_OR_NEWER
            if (mode == CodeColorizerMode.Auto) mode = CodeColorizerMode.VertexTint;
#else
            if (mode == CodeColorizerMode.Auto || mode == CodeColorizerMode.VertexTint) mode = CodeColorizerMode.Overlay;
#endif

            switch (mode)
            {
#if UNITY_6000_5_OR_NEWER
                case CodeColorizerMode.VertexTint:
                    _colorizer = new VertexTintColorizer();
                    break;
#endif
                case CodeColorizerMode.Overlay:
                    _colorizer = new OverlayColorizer();
                    break;
                default:
                    _colorizer = new PlainColorizer();
                    break;
            }

            _colorizer.Attach(this);
        }

        private void OnCustomStyleResolved(CustomStyleResolvedEvent evt)
        {
            _theme.Read(evt.customStyle);
            _metricsDirty = true;

            ApplyFont();
            _colorizer.Refresh();
            _marks.Refresh();
        }

        // The font is set on the editor element and inherited by everything inside it. It
        // cannot be left to the stylesheet: the font asset is made here, per tab width.
        private void ApplyFont()
        {
            FontAsset asset = _theme.FontAsset;

            if (asset == null && _theme.Font != null) asset = CodeFonts.Get(_theme.Font, _indentOptions.TabSize);
            if (ReferenceEquals(asset, _fontAsset)) return;

            _fontAsset = asset;

            style.unityFontDefinition = asset != null
                ? new StyleFontDefinition(FontDefinition.FromSDFFont(asset))
                : new StyleFontDefinition(StyleKeyword.Null);

            _metricsDirty = true;
            InvalidateGeometry();
        }

        private void OnFocusIn(FocusInEvent evt)
        {
            // From here on the field's caret may be the user's doing.
            _hasFocus = true;
            _selectionUnconfirmed = false;

            AddToClassList(FocusedClassName);
        }

        private void OnFocusOut(FocusOutEvent evt)
        {
            _hasFocus = false;

            HideCompletions();
            RemoveFromClassList(FocusedClassName);
        }

        #endregion

        #region Constructors

        public CodeEditorElement()
        {
            AddToClassList(UssClassName);

            // Focus() on the editor lands on the text field inside it.
            focusable = true;
            delegatesFocus = true;

            StyleSheet sheet = Resources.Load<StyleSheet>(StyleSheetPath);

            if (sheet != null) styleSheets.Add(sheet);

            _gutter = new VisualElement { pickingMode = PickingMode.Ignore };
            _gutter.AddToClassList(GutterClassName);

            _scroll = new ScrollView(ScrollViewMode.VerticalAndHorizontal);
            _scroll.AddToClassList(ScrollClassName);

            // The scroll bars are for the mouse. Left focusable, one of them can end up with
            // the keyboard focus when a panel is rebuilt, and the text then ignores typing.
            _scroll.horizontalScroller.slider.focusable = false;
            _scroll.verticalScroller.slider.focusable = false;

            _canvas = new VisualElement();
            _canvas.AddToClassList(CanvasClassName);

            _currentLine = new VisualElement { pickingMode = PickingMode.Ignore };
            _currentLine.AddToClassList(CurrentLineClassName);

            _field = new TextField
            {
                multiline = true,
                isDelayed = false,
                selectAllOnFocus = false,
                selectAllOnMouseUp = false
            };
            _field.AddToClassList(FieldClassName);

            _fieldSelection = _field.textSelection;
            _text = _field.Q(TextField.textInputUssName).Q<TextElement>();

            // The field shows source code exactly as it is: no markup, no escape sequences.
            _text.enableRichText = false;
            _text.parseEscapeSequences = false;
            _text.AddToClassList(TextClassName);
            _text.generateVisualContent += OnTextMeshed;

            // Over the text, so an underline is not hidden by the selection it sits in.
            _marks = new DiagnosticLayer(_theme);

            // Behind the text, like the current-line highlight.
            _guideLayer = new IndentGuideLayer();

            _canvas.Add(_currentLine);
            _canvas.Add(_guideLayer);
            _canvas.Add(_field);
            _canvas.Add(_marks);
            _scroll.Add(_canvas);
            hierarchy.Add(_gutter);
            hierarchy.Add(_scroll);

            CreateDebugDecorations();

            AddToClassList(FoldingClassName);
            UpdateGutterPicking();

            _field.RegisterValueChangedCallback(OnFieldChanged);
            _scroll.verticalScroller.valueChanged += OnScrolled;
            _scroll.contentViewport.RegisterCallback<GeometryChangedEvent>(OnViewportResized);
            _scroll.RegisterCallback<PointerDownEvent>(OnBackgroundPointerDown);

            RegisterCallback<KeyDownEvent>(OnKeyDown, TrickleDown.TrickleDown);
            RegisterCallback<ExecuteCommandEvent>(OnExecuteCommand, TrickleDown.TrickleDown);
            RegisterCallback<CustomStyleResolvedEvent>(OnCustomStyleResolved);
            RegisterCallback<AttachToPanelEvent>(OnAttachToPanel);
            RegisterCallback<DetachFromPanelEvent>(OnDetachFromPanel);
            RegisterCallback<FocusInEvent>(OnFocusIn);
            RegisterCallback<FocusOutEvent>(OnFocusOut);
            RegisterCallback<PointerMoveEvent>(OnPointerMove, TrickleDown.TrickleDown);
            RegisterCallback<PointerLeaveEvent>(OnPointerLeave);

            _document = new CodeDocument();

            CreateColorizer();

            schedule.Execute(Tick).Every(TickIntervalMs);
        }

        #endregion
    }
}
