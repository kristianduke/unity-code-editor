using System;
using UnityEngine.UIElements;

namespace Hitbox.Code
{
    // Keeping the document, the window of lines in the text field, and the two selections
    // (the document's and the field's) in step with each other.
    public sealed partial class CodeEditorElement
    {
        #region Fields

        private CodeSelection _selection;
        private bool _windowValid;

        // What the field's selection was last set to, and whether each end stands in for a
        // document position that the field does not currently hold.
        private int _pushedCursor;
        private int _pushedSelect;
        private bool _cursorClamped;
        private bool _selectClamped;
        private bool _selectionPushPending;
        private bool _selectionUnconfirmed;

        private bool _applyingFieldEdit;
        private int _syncSuspended;
        private bool _syncPending;
        private bool _editedSinceTick;
        private int _preferredColumn = -1;

        #endregion

        #region Methods

        internal void Tick()
        {
            if (!_bound) return;

            DriveDebug();
            EnsureMetrics();
            PullSelection();

            _analysis?.Update();

            if ((_selectionPushPending || _selectionUnconfirmed) && _layoutCurrent) PushSelection();

            if (_layoutCurrent && _geometryDirty) RefreshGeometry();

            PlanWindow(false);

            if (_scrollRestore.HasValue) ApplyScrollRestore();
            if (_revealPending) ApplyReveal();

            if (_foldRangesDirty && _showFolding) _decorDirty = true;

            if (_decorDirty)
            {
                _decorDirty = false;
                UpdateDiagnosticMarks();
                UpdateGutter();
                UpdateFoldMarks();
                UpdateIndentGuides();
                UpdateCurrentLine();
                UpdateDebugDecorations();
            }

            UpdateCompletion();

            _editedSinceTick = false;
        }

        // The user typed, deleted or pasted in the field. Work out what changed and make the
        // same change to the document.
        private void OnFieldChanged(ChangeEvent<string> evt)
        {
            if (!_bound || !_windowValid) return;
            if (!_window.TryGetEdit(evt.newValue ?? string.Empty, out TextChange change)) return;

            ClearHover();

            int rowsBefore = RowCount;

            _applyingFieldEdit = true;
            _foldsChangedByEdit = false;

            try
            {
                _document.Apply(change);
            }
            finally
            {
                _applyingFieldEdit = false;
            }

            // The edit happened inside the window, so the window still starts on the same row
            // and has simply gained or lost the rows the edit added or removed (or uncovered,
            // when it opened a fold).
            _window.Set(_document, _folds, _window.FirstRow, _window.LastRow + (RowCount - rowsBefore));
            _editedSinceTick = true;

            InvalidateGeometry();

            // The document normalises line endings, so pasted text can differ from what the
            // field now shows. Putting the document's version back keeps the two identical.
            PushText();

            // An edit that opened a fold has put lines into the field that were not there as
            // the user typed, so the field's caret no longer means what it did.
            if (_foldsChangedByEdit)
            {
                _foldsChangedByEdit = false;
                _selection = CodeSelection.At(Math.Min(change.Start + (change.NewText ?? string.Empty).Length, _document.Length));
                PushSelection();
            }

            UpdateCanvasSize();

            _decorDirty = true;
        }

        private void OnDocumentChanged(CodeDocument document, TextChange change)
        {
            TrackFolds(change);
            TrackBreakpoints(change);
            InvalidateIndentGuides();

            if (_applyingFieldEdit) return;

            ClearHover();

            // Wholly new text: the width found for the old text's longest line means nothing now.
            if (change.Start == 0 && change.NewText.Length == document.Length) _contentWidth = 0f;

            _selection = new CodeSelection(
                EditorCommands.MapOffset(_selection.Anchor, change),
                EditorCommands.MapOffset(_selection.Caret, change));

            if (_syncSuspended > 0)
            {
                _syncPending = true;
                return;
            }

            SyncFromDocument();
        }

        // The document changed without the field's involvement (a command, undo, or code
        // outside the editor), so the field is refilled from it.
        private void SyncFromDocument()
        {
            _syncPending = false;
            _selection = ClampSelection(_selection);
            _trackedLineCount = _document.LineCount;
            _folds.Clamp(_document.LineCount);

            UpdateCanvasSize();
            PlanWindow(true);

            _decorDirty = true;
        }

        /// <summary>
        /// Moves the window if the screen has come too close to its edge, or refills it
        /// regardless when <paramref name="force"/> is set.
        /// </summary>
        /// <returns>True when the field was given different lines.</returns>
        private bool PlanWindow(bool force)
        {
            if (!_bound) return false;

            GetVisibleRows(out int viewFirst, out int viewLast);

            bool move = TextWindow.Plan(RowCount, viewFirst, viewLast, _windowMargin, _windowValid ? _window : null, out int first, out int last);

            if (!move && !force) return false;

            _window.Set(_document, _folds, first, last);
            _windowValid = true;

            // Placed first: the colourizer lines itself up with the field when the text is pushed.
            PlaceField();
            PushText();
            PushSelection();

            _decorDirty = true;
            return true;
        }

        private void PushText()
        {
            if (!string.Equals(_field.value, _window.Text, StringComparison.Ordinal))
            {
                _field.SetValueWithoutNotify(_window.Text);
                InvalidateGeometry();
            }

            _colorizer.Refresh();
        }

        // Shows the document's selection in the field. An end that lies outside the window is
        // drawn at the window's nearest edge and remembered as such, so that reading the field's
        // selection back does not mistake the edge for the real position.
        private void PushSelection()
        {
            if (!_windowValid) return;

            int cursor = _window.ToFieldIndex(_selection.Caret);
            int select = _window.ToFieldIndex(_selection.Anchor);

            _fieldSelection.SelectRange(cursor, select);

            _pushedCursor = _fieldSelection.cursorIndex;
            _pushedSelect = _fieldSelection.selectIndex;

            // The field limits an index to the length of the text it last drew, not the text
            // it was just given, so straight after a refill it can refuse a position near the
            // end. The field is then treated as not holding that end, and is asked again once
            // it has drawn. If it still refuses then, asking a third time would change nothing.
            bool refused = _pushedCursor != cursor || _pushedSelect != select;

            _selectionPushPending = refused && !_layoutCurrent;

            // A field that has not drawn its text yet and does not have the focus can accept a
            // selection, report it back correctly, and then move one end of it to the start
            // when it first draws. Nobody can be typing into a field without the focus, so the
            // selection is simply given again once the text is drawn.
            _selectionUnconfirmed = !_layoutCurrent && !_hasFocus;

            _cursorClamped = _pushedCursor != cursor || !_window.Contains(_selection.Caret);
            _selectClamped = _pushedSelect != select || !_window.Contains(_selection.Anchor);
        }

        // Notices that the field moved its caret or selection (arrow keys, the mouse, typing)
        // and copies the move into the document's selection.
        private void PullSelection()
        {
            // While the field has yet to accept the selection it was given, what it reports is
            // left over from the text it held before and says nothing about the user.
            if (!_windowValid || _selectionPushPending || _selectionUnconfirmed) return;

            int cursor = _fieldSelection.cursorIndex;
            int select = _fieldSelection.selectIndex;

            if (cursor == _pushedCursor && select == _pushedSelect) return;

            // An end that was standing in for an off-window position and has not moved still
            // means that position. That is what lets Shift+click extend a selection whose
            // other end has scrolled far out of the field.
            int caret = _cursorClamped && cursor == _pushedCursor ? _selection.Caret : _window.ToDocumentOffset(cursor);
            int anchor = _selectClamped && select == _pushedSelect ? _selection.Anchor : _window.ToDocumentOffset(select);

            if (cursor != _pushedCursor) _cursorClamped = false;
            if (select != _pushedSelect) _selectClamped = false;

            _pushedCursor = cursor;
            _pushedSelect = select;

            var selection = new CodeSelection(anchor, caret);

            if (selection == _selection) return;

            _selection = selection;
            _preferredColumn = -1;

            // Typing moves the caret too; only a move that was not an edit ends an undo step.
            if (!_editedSinceTick) _document.BreakUndoMerge();

            OnSelectionMoved(true);
        }

        private void ApplySelection(CodeSelection selection, bool reveal, bool keepColumn, bool breakUndo = true)
        {
            selection = ClampSelection(selection);

            bool changed = selection != _selection;

            _selection = selection;

            if (!keepColumn) _preferredColumn = -1;

            if (_bound)
            {
                // A caret sent into a folded block (by undo, a search, Go to Line) opens it.
                if (reveal) RevealFoldsAt(_document.GetPosition(selection.Caret).Line);

                PushSelection();

                if (breakUndo) _document.BreakUndoMerge();
            }

            if (changed || reveal) OnSelectionMoved(reveal);
        }

        private void OnSelectionMoved(bool reveal)
        {
            _decorDirty = true;

            if (reveal) RequestReveal();

            SelectionChanged?.Invoke(this);
        }

        private CodeSelection ClampSelection(CodeSelection selection)
        {
            int length = _document.Length;

            return new CodeSelection(
                Math.Max(0, Math.Min(selection.Anchor, length)),
                Math.Max(0, Math.Min(selection.Caret, length)));
        }

        private bool UndoOrRedo(bool undo)
        {
            if (IsReadOnly) return false;

            TextSpan span;
            bool done;

            _syncSuspended++;

            try
            {
                done = undo ? _document.Undo(out span) : _document.Redo(out span);
            }
            finally
            {
                _syncSuspended--;
            }

            if (!done) return false;
            if (_syncPending) SyncFromDocument();

            ApplySelection(new CodeSelection(span.Start, span.End), true, false);
            return true;
        }

        #endregion
    }
}
