using System;
using System.Collections.Generic;

namespace Hitbox.Code
{
    /// <summary>
    /// The text being edited: its characters, its lines, its edit history and its language.
    /// </summary>
    /// <remarks>
    /// The document is the one place text changes. The editor element, the token cache and every
    /// language service follow it through <see cref="Changed"/> rather than through the text field,
    /// which lets the same model sit behind an Inspector, a runtime panel or no UI at all.
    /// <para>
    /// Line endings are normalised to <c>'\n'</c> on the way in. Whoever loads a file remembers the
    /// style it had and puts it back when saving; nothing in between has to care.
    /// </para>
    /// <para>Not thread-safe. Hand background work a <see cref="Snapshot"/> instead.</para>
    /// </remarks>
    public sealed class CodeDocument
    {
        #region Fields

        private readonly LineIndex _lines = new LineIndex();
        private readonly UndoStack _undo = new UndoStack();

        private string _text;
        private string _languageId;
        private int _version;
        private DocumentSnapshot _snapshot;

        #endregion

        #region Events

        /// <summary>
        /// Raised after every edit, undo and redo, with the edit in terms of the text before it.
        /// </summary>
        public event Action<CodeDocument, TextChange> Changed;

        /// <summary>Raised after <see cref="LanguageId"/> is given a different value.</summary>
        public event Action<CodeDocument> LanguageChanged;

        #endregion

        #region Properties

        /// <summary>Goes up by one with every change to the text. Results of slow work carry the
        /// version they were computed for, so stale ones can be told apart and dropped.</summary>
        public int Version => _version;

        /// <summary>Number of characters.</summary>
        public int Length => _text.Length;

        /// <summary>Number of lines. Never less than one.</summary>
        public int LineCount => _lines.Count;

        public bool CanUndo => _undo.CanUndo;

        public bool CanRedo => _undo.CanRedo;

        /// <summary>The character at <paramref name="offset"/>.</summary>
        public char this[int offset] => _text[offset];

        /// <summary>
        /// Which registered language the text is written in, or null for plain text.
        /// </summary>
        public string LanguageId
        {
            get => _languageId;
            set
            {
                if (string.Equals(_languageId, value, StringComparison.Ordinal)) return;

                _languageId = value;
                _snapshot = null;
                LanguageChanged?.Invoke(this);
            }
        }

        #endregion

        #region Methods

        /// <summary>The whole text. Cheap: strings are immutable, so no copy is made.</summary>
        public string GetText()
        {
            return _text;
        }

        /// <summary>The characters in <paramref name="span"/>.</summary>
        public string GetText(TextSpan span)
        {
            return _text.Substring(span.Start, span.Length);
        }

        /// <summary>The characters of one line, without its line ending.</summary>
        public TextSpan GetLineSpan(int line)
        {
            int start = _lines.GetStart(line);
            int end = line + 1 < _lines.Count ? _lines.GetStart(line + 1) - 1 : _text.Length;

            return new TextSpan(start, end - start);
        }

        /// <summary>Turns an offset into a line and column.</summary>
        public LinePosition GetPosition(int offset)
        {
            offset = Math.Max(0, Math.Min(offset, _text.Length));

            int line = _lines.GetLine(offset);
            return new LinePosition(line, offset - _lines.GetStart(line));
        }

        /// <summary>
        /// Turns a line and column into an offset, pulling a position outside the text back to the
        /// nearest one inside it.
        /// </summary>
        public int GetOffset(LinePosition position)
        {
            int line = Math.Max(0, Math.Min(position.Line, _lines.Count - 1));
            TextSpan span = GetLineSpan(line);

            return span.Start + Math.Max(0, Math.Min(position.Column, span.Length));
        }

        /// <summary>
        /// Applies one edit and records it for undo.
        /// </summary>
        /// <param name="change">The replacement, in terms of the current text.</param>
        /// <param name="mergeUndo">
        /// True to let a single typed or deleted character join the undo step before it. Pass false
        /// for commands, which should each undo on their own.
        /// </param>
        public void Apply(TextChange change, bool mergeUndo = true)
        {
            if (change.Start < 0 || change.OldLength < 0 || change.Start + change.OldLength > _text.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(change), "The edit lies outside the document.");
            }

            string inserted = NormalizeLineEndings(change.NewText);

            if (change.OldLength == 0 && inserted.Length == 0) return;

            string removed = change.OldLength == 0 ? string.Empty : _text.Substring(change.Start, change.OldLength);

            Commit(new TextChange(change.Start, change.OldLength, inserted));
            _undo.Record(new UndoStack.Edit(change.Start, removed, inserted), mergeUndo);
        }

        /// <summary>
        /// Replaces the whole text and forgets the edit history, as when a different file is loaded.
        /// </summary>
        public void SetText(string text)
        {
            text = NormalizeLineEndings(text);

            var change = new TextChange(0, _text.Length, text);

            _text = text;
            _lines.Rebuild(text);
            _undo.Clear();
            _version++;
            _snapshot = null;

            Changed?.Invoke(this, change);
        }

        /// <summary>
        /// Takes back the newest step.
        /// </summary>
        /// <param name="selection">Where the caret belongs afterwards.</param>
        /// <returns>False when there was nothing to undo.</returns>
        public bool Undo(out TextSpan selection)
        {
            selection = default;

            if (!_undo.TryUndo(out IReadOnlyList<UndoStack.Edit> edits)) return false;

            for (int i = edits.Count - 1; i >= 0; i--)
            {
                UndoStack.Edit edit = edits[i];

                Commit(new TextChange(edit.Start, edit.Inserted.Length, edit.Removed));
                selection = new TextSpan(edit.Start + edit.Removed.Length, 0);
            }

            return true;
        }

        /// <summary>
        /// Reapplies the step most recently undone.
        /// </summary>
        /// <param name="selection">Where the caret belongs afterwards.</param>
        /// <returns>False when there was nothing to redo.</returns>
        public bool Redo(out TextSpan selection)
        {
            selection = default;

            if (!_undo.TryRedo(out IReadOnlyList<UndoStack.Edit> edits)) return false;

            for (var i = 0; i < edits.Count; i++)
            {
                UndoStack.Edit edit = edits[i];

                Commit(new TextChange(edit.Start, edit.Removed.Length, edit.Inserted));
                selection = new TextSpan(edit.Start + edit.Inserted.Length, 0);
            }

            return true;
        }

        /// <summary>
        /// Makes every edit until the matching <see cref="EndUndoGroup"/> undo as one step. Calls nest.
        /// </summary>
        public void BeginUndoGroup()
        {
            _undo.BeginGroup();
        }

        /// <summary>Closes the group opened by <see cref="BeginUndoGroup"/>.</summary>
        public void EndUndoGroup()
        {
            _undo.EndGroup();
        }

        /// <summary>
        /// Stops the next typed character from joining the undo step before it. Called when the
        /// caret moves, so two bursts of typing in different places undo separately.
        /// </summary>
        public void BreakUndoMerge()
        {
            _undo.BreakMerge();
        }

        /// <summary>
        /// An immutable copy of the current state that is safe to read from any thread.
        /// </summary>
        /// <remarks>The same instance is returned until the document next changes.</remarks>
        public DocumentSnapshot Snapshot()
        {
            return _snapshot ??= new DocumentSnapshot(_version, _text, _languageId, _lines.ToArray());
        }

        /// <summary>
        /// Rewrites <c>"\r\n"</c> and lone <c>'\r'</c> as <c>'\n'</c>. Returns the same instance
        /// when there is nothing to rewrite.
        /// </summary>
        public static string NormalizeLineEndings(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            if (text.IndexOf('\r') < 0) return text;

            return text.Replace("\r\n", "\n").Replace('\r', '\n');
        }

        private void Commit(TextChange change)
        {
            // Remove and Insert rather than the span overloads of string.Concat: those exist only
            // under the .NET Standard 2.1 profile, and a project may be set to .NET Framework.
            string text = change.OldLength == 0 ? _text : _text.Remove(change.Start, change.OldLength);

            _text = change.NewText.Length == 0 ? text : text.Insert(change.Start, change.NewText);

            _lines.Apply(change.Start, change.OldLength, change.NewText);
            _version++;
            _snapshot = null;

            Changed?.Invoke(this, change);
        }

        #endregion

        #region Constructors

        public CodeDocument(string text = "", string languageId = null)
        {
            _text = NormalizeLineEndings(text);
            _languageId = languageId;
            _lines.Rebuild(_text);
        }

        #endregion
    }
}
