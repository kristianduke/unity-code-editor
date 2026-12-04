using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;

namespace Hitbox.Code
{
    // The completion list: when it opens, what it holds, and what the keys do while it is up.
    // The providers come from the language; the editor asks them once when the list opens and
    // narrows what they said as more of the name is typed.
    public sealed partial class CodeEditorElement
    {
        #region Fields

        // A typed character is acted on once the document has it, which is a tick or two
        // after the key. One that has not arrived by then never will.
        private const int MaxTypedTicks = 6;

        private readonly List<CompletionItem> _completionAll = new List<CompletionItem>();
        private readonly List<CompletionItem> _completionShown = new List<CompletionItem>();
        private readonly List<ICompletionProvider> _completionBackground = new List<ICompletionProvider>();

        private CompletionPopup _completion;
        private Task<List<CompletionItem>> _completionTask;
        private CancellationTokenSource _completionCancel;

        // Where the name being completed starts. Below zero while the list is closed.
        private int _completionStart = -1;
        private Rect _completionAnchor;
        private string _completionTyped;
        private bool _completionKeepWhenEmpty;
        private bool _completionFaulted;

        private bool _autoComplete = true;
        private bool _acceptCompletionWithEnter = true;
        private char _typedCharacter;
        private int _typedTicks;

        #endregion

        #region Properties

        /// <summary>
        /// Whether the completion list opens by itself while a name is typed. Ctrl+Space
        /// opens it either way.
        /// </summary>
        [UxmlAttribute("auto-complete")]
        public bool AutoComplete
        {
            get => _autoComplete;
            set => _autoComplete = value;
        }

        /// <summary>
        /// Whether Enter puts the highlighted completion in, as Tab always does. Turn it off
        /// where Enter has to keep its own meaning, as at a console prompt.
        /// </summary>
        [UxmlAttribute("accept-completion-with-enter")]
        public bool AcceptCompletionWithEnter
        {
            get => _acceptCompletionWithEnter;
            set => _acceptCompletionWithEnter = value;
        }

        /// <summary>True while the completion list is on screen.</summary>
        public bool IsCompletionOpen => _completionStart >= 0 && _completion != null && _completion.IsShown;

        /// <summary>What the completion list holds, best match first. Empty while it is closed.</summary>
        public IReadOnlyList<CompletionItem> Completions => IsCompletionOpen ? _completionShown : (IReadOnlyList<CompletionItem>)Array.Empty<CompletionItem>();

        /// <summary>The index of the highlighted completion, or -1 while the list is closed.</summary>
        public int SelectedCompletion => IsCompletionOpen ? _completion.Selected : -1;

        private static bool ThreadsAvailable
        {
            get
            {
#if UNITY_WEBGL && !UNITY_EDITOR
                return false;
#else
                return true;
#endif
            }
        }

        #endregion

        #region Methods

        /// <summary>Opens the completion list at the caret, as Ctrl+Space does.</summary>
        public void ShowCompletions()
        {
            OpenCompletion(true);
        }

        /// <summary>Closes the completion list.</summary>
        public void HideCompletions()
        {
            CancelCompletionRequest();

            _completionStart = -1;
            _completionTyped = null;
            _completionAll.Clear();
            _completionShown.Clear();

            if (_completion != null && _completion.IsShown) _completion.Hide();
        }

        /// <summary>Highlights another entry of the completion list.</summary>
        public void SelectCompletion(int index)
        {
            if (IsCompletionOpen) _completion.Select(index);
        }

        /// <summary>
        /// Puts the highlighted completion in place of the name being typed and closes the list.
        /// </summary>
        /// <returns>False when the list was not open.</returns>
        public bool AcceptCompletion()
        {
            return IsCompletionOpen && AcceptCompletion(_completion.Selected);
        }

        private bool AcceptCompletion(int index)
        {
            if (!IsCompletionOpen || index < 0 || index >= _completionShown.Count || IsReadOnly) return false;

            PullSelection();

            CompletionItem item = _completionShown[index];
            int start = _completionStart;
            int caret = _selection.Caret;

            HideCompletions();

            if (caret < start) return false;

            _selection = new CodeSelection(start, caret);

            RunReplace(item.InsertText);

            return true;
        }

        private void OpenCompletion(bool keepWhenEmpty)
        {
            if (!_bound || _session == null || IsReadOnly) return;

            PullSelection();

            if (!_selection.IsEmpty) return;

            IReadOnlyList<ICompletionProvider> providers = _session.GetServices<ICompletionProvider>();

            if (providers.Count == 0) return;

            HideCompletions();

            int caret = _selection.Caret;
            DocumentSnapshot snapshot = _document.Snapshot();

            _completionStart = CompletionMatching.FindWordStart(_document, caret);
            _completionKeepWhenEmpty = keepWhenEmpty;
            _completionBackground.Clear();

            for (var i = 0; i < providers.Count; i++)
            {
                ICompletionProvider provider = providers[i];

                if (provider.Thread == AnalysisThread.Background && ThreadsAvailable)
                {
                    _completionBackground.Add(provider);
                    continue;
                }

                try
                {
                    provider.GetCompletions(snapshot, caret, _completionAll, CancellationToken.None);
                }
                catch (Exception exception)
                {
                    ReportCompletionFault(exception);
                }
            }

            if (_completionBackground.Count > 0)
            {
                ICompletionProvider[] background = _completionBackground.ToArray();
                var cancel = new CancellationTokenSource();
                CancellationToken token = cancel.Token;

                _completionCancel = cancel;
                _completionTask = Task.Run(() =>
                {
                    var found = new List<CompletionItem>();

                    foreach (ICompletionProvider provider in background)
                    {
                        if (token.IsCancellationRequested) break;

                        provider.GetCompletions(snapshot, caret, found, token);
                    }

                    return found;
                });

                _completionBackground.Clear();
            }

            RefreshCompletion(true);
        }

        // Called on every tick: acts on a character just typed, takes in what the background
        // providers found, and keeps the list in step with the caret.
        private void UpdateCompletion()
        {
            if (_typedCharacter != '\0') HandleTyped();

            if (_completionStart < 0) return;

            var arrived = false;

            if (_completionTask != null && _completionTask.IsCompleted)
            {
                if (_completionTask.Status == TaskStatus.RanToCompletion) _completionAll.AddRange(_completionTask.Result);
                else if (_completionTask.Exception != null) ReportCompletionFault(_completionTask.Exception.GetBaseException());

                _completionTask = null;
                _completionCancel?.Dispose();
                _completionCancel = null;

                arrived = true;
            }

            RefreshCompletion(arrived);

            if (IsCompletionOpen) PlaceCompletion(false);
        }

        private void RefreshCompletion(bool force)
        {
            if (_completionStart < 0) return;

            int caret = _selection.Caret;

            // The list is about one name. Once the caret is anywhere but in or just after
            // that name there is nothing for it to be about.
            if (!_selection.IsEmpty || caret < _completionStart || CompletionMatching.FindWordStart(_document, caret) != _completionStart)
            {
                HideCompletions();
                return;
            }

            string typed = _document.GetText(new TextSpan(_completionStart, caret - _completionStart));

            if (typed.Length == 0 && !_completionKeepWhenEmpty)
            {
                HideCompletions();
                return;
            }

            if (!force && string.Equals(typed, _completionTyped, StringComparison.Ordinal)) return;

            _completionTyped = typed;

            CompletionMatching.Filter(_completionAll, typed, _completionShown);

            bool waiting = _completionTask != null;

            // The only thing left is what has already been typed in full: nothing to offer.
            bool nothingToAdd = _completionShown.Count == 1 && string.Equals(_completionShown[0].InsertText, typed, StringComparison.Ordinal);

            if (_completionShown.Count == 0 || nothingToAdd)
            {
                if (waiting)
                {
                    if (_completion != null && _completion.IsShown) _completion.Hide();
                }
                else
                {
                    HideCompletions();
                }

                return;
            }

            _completion ??= CreateCompletionPopup();
            _completion.SetItems(_completionShown);
            _completion.SetFont(_fontAsset != null ? new StyleFontDefinition(FontDefinition.FromSDFFont(_fontAsset)) : new StyleFontDefinition(StyleKeyword.Null), FontSizeStyle);

            PlaceCompletion(true);
        }

        // Puts the list under the start of the name. Checked on every tick while the list
        // is up: the text can move under it, when the panel is resized or something above
        // the editor grows, and the list has to go with it.
        private void PlaceCompletion(bool force)
        {
            int line = _document.GetPosition(_completionStart).Line;
            Rect anchor = _canvas.LocalToWorld(new Rect(GetOffsetX(_completionStart), GetLineTop(line), 1f, _lineHeight));

            bool moved = Math.Abs(anchor.x - _completionAnchor.x) > 0.5f || Math.Abs(anchor.y - _completionAnchor.y) > 0.5f || Math.Abs(anchor.height - _completionAnchor.height) > 0.5f;

            if (!force && !moved) return;

            _completionAnchor = anchor;
            _completion.Show(this, anchor);
        }

        private CompletionPopup CreateCompletionPopup()
        {
            var popup = new CompletionPopup();

            popup.Chosen += index =>
            {
                AcceptCompletion(index);

                // The click was kept from moving the focus, but make sure of it.
                _field.Focus();
            };

            return popup;
        }

        private void CancelCompletionRequest()
        {
            if (_completionTask == null) return;

            _completionCancel?.Cancel();

            // The task may still be running; it owns nothing but its own list, and the
            // source is released by whoever finishes last.
            CancellationTokenSource cancel = _completionCancel;

            _completionTask.ContinueWith(_ => cancel?.Dispose(), TaskScheduler.Default);
            _completionTask = null;
            _completionCancel = null;
        }

        private void ReportCompletionFault(Exception exception)
        {
            // Said once for each editor: a provider that throws would otherwise say so on
            // every key.
            if (_completionFaulted) return;

            _completionFaulted = true;

            Debug.LogException(exception);
        }

        internal void NoteTyped(char character)
        {
            _typedCharacter = character;
            _typedTicks = 0;
        }

        private void HandleTyped()
        {
            char character = _typedCharacter;
            int caret = _selection.Caret;

            bool arrived = _selection.IsEmpty && caret > 0 && caret <= _document.Length && _document[caret - 1] == character;

            if (!arrived)
            {
                if (++_typedTicks > MaxTypedTicks) _typedCharacter = '\0';

                return;
            }

            _typedCharacter = '\0';

            bool word = CompletionMatching.IsWordCharacter(character);

            if (_completionStart >= 0)
            {
                // Still typing the name the list is about: narrowing it is all there is to do.
                if (word) return;

                HideCompletions();
            }

            if (!_autoComplete || IsReadOnly || _session == null) return;

            if (word)
            {
                int start = CompletionMatching.FindWordStart(_document, caret);

                // A number is not a name, and nobody wants suggestions inside a comment.
                if (char.IsDigit(_document[start]) || IsInCommentOrString(caret - 1)) return;

                OpenCompletion(false);
                return;
            }

            if (IsInCommentOrString(caret - 1)) return;

            IReadOnlyList<ICompletionProvider> providers = _session.GetServices<ICompletionProvider>();

            for (var i = 0; i < providers.Count; i++)
            {
                if (!providers[i].IsTrigger(character)) continue;

                OpenCompletion(true);
                return;
            }
        }

        private bool IsInCommentOrString(int offset)
        {
            if (_tokens == null || offset < 0 || offset >= _document.Length) return false;

            LinePosition position = _document.GetPosition(offset);

            if (position.Line >= _tokens.LineCount) return false;

            IReadOnlyList<Token> tokens = _tokens.GetTokens(position.Line);

            for (var i = 0; i < tokens.Count; i++)
            {
                Token token = tokens[i];

                if (position.Column < token.Start) return false;
                if (position.Column >= token.End) continue;

                TokenKind kind = token.Kind;

                // A language's own kind of string is still a string: follow what it falls back to.
                for (var guard = 0; guard < 8; guard++)
                {
                    if (kind.Id == TokenKind.Comment.Id || kind.Id == TokenKind.String.Id) return true;

                    TokenKind fallback = kind.Fallback;

                    if (fallback.Id == kind.Id) break;

                    kind = fallback;
                }

                return false;
            }

            return false;
        }

        /// <summary>What a key does while the list is up. False leaves the key to the editor.</summary>
        private bool HandleCompletionKey(KeyCode key, bool command, bool shift, bool alt)
        {
            if (!IsCompletionOpen || command || alt) return false;

            switch (key)
            {
                case KeyCode.UpArrow when !shift:
                    _completion.Select(_completion.Selected - 1);
                    return true;

                case KeyCode.DownArrow when !shift:
                    _completion.Select(_completion.Selected + 1);
                    return true;

                case KeyCode.PageUp when !shift:
                    _completion.Select(_completion.Selected - (CompletionPopup.MaxRows - 1));
                    return true;

                case KeyCode.PageDown when !shift:
                    _completion.Select(_completion.Selected + (CompletionPopup.MaxRows - 1));
                    return true;

                case KeyCode.Tab when !shift:
                    _pendingCharacter = '\t';
                    AcceptCompletion();
                    return true;

                case KeyCode.Return:
                case KeyCode.KeypadEnter:
                    if (!_acceptCompletionWithEnter || shift)
                    {
                        HideCompletions();
                        return false;
                    }

                    _pendingCharacter = '\n';
                    AcceptCompletion();
                    return true;

                case KeyCode.Escape:
                    HideCompletions();
                    return true;

                default:
                    return false;
            }
        }

        #endregion
    }
}
