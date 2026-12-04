using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace Hitbox.Code
{
    // Keys and clipboard. The handlers run on the way down to the text field, so anything
    // dealt with here never reaches it.
    public sealed partial class CodeEditorElement
    {
        #region Fields

        private const long ClipboardRepeatMs = 150;

        private char _pendingCharacter;
        private string _lastClipboardCommand;
        private long _lastClipboardStamp;

        #endregion

        #region Methods

        private void OnKeyDown(KeyDownEvent evt)
        {
            if (!_bound) return;

            KeyCode key = evt.keyCode;
            char character = evt.character;

            if (key == KeyCode.None && character == '\0') return;
            if (IsModifier(key)) return;

            ClearHover();

            // The previous key may have moved the caret in the field within this same frame.
            PullSelection();

            // A key press arrives as a key-code event and, for keys that type something, a
            // character event as well. Tab and Enter are acted on when the key code arrives,
            // and their character must then be kept from the field. A character with no key
            // code before it is acted on in its own right.
            if (key == KeyCode.None && (character == '\n' || character == '\r' || character == '\t'))
            {
                char expected = character == '\t' ? '\t' : '\n';
                bool alreadyHandled = _pendingCharacter == expected;

                _pendingCharacter = '\0';

                if (!alreadyHandled)
                {
                    if (expected == '\t') RunTab(evt.shiftKey);
                    else RunNewLine();
                }

                Swallow(evt);
                return;
            }

            // The space of a Ctrl+Space that opened the completion list.
            if (key == KeyCode.None && character == ' ' && _pendingCharacter == ' ')
            {
                _pendingCharacter = '\0';
                Swallow(evt);
                return;
            }

            _pendingCharacter = '\0';

            // AltGr is reported as Ctrl+Alt and types ordinary characters, so a shortcut is
            // the action key without Alt.
            bool command = evt.actionKey && !evt.altKey;
            bool shift = evt.shiftKey;

            // Ctrl on every platform, as other editors have it: on a Mac the Command key
            // with Space belongs to the system.
            if (key == KeyCode.Space && evt.ctrlKey && !evt.altKey)
            {
                _pendingCharacter = ' ';
                ShowCompletions();
                Swallow(evt);
                return;
            }

            if (HandleCompletionKey(key, command, shift, evt.altKey))
            {
                Swallow(evt);
                return;
            }

            // What the list of completions does about a typed character waits until the
            // document has it.
            if (character >= ' ' && character != (char)127 && !command) NoteTyped(character);

            // Whatever the key is, it is about the caret, so the caret has to be on screen
            // and in the field first.
            if (!IsShortcutThatLeavesTheViewAlone(key, command)) BringCaretIntoField();

            switch (key)
            {
                case KeyCode.Tab:
                    if (command || evt.altKey) return;

                    _pendingCharacter = '\t';
                    RunTab(shift);
                    Swallow(evt);
                    return;

                case KeyCode.Return:
                case KeyCode.KeypadEnter:
                    _pendingCharacter = '\n';
                    RunNewLine();
                    Swallow(evt);
                    return;

                case KeyCode.Escape:
                    // Left to itself the field would undo everything typed since it got focus.
                    Swallow(evt);
                    return;

                case KeyCode.PageUp:
                case KeyCode.PageDown:
                    MoveByPage(key == KeyCode.PageDown, shift);
                    Swallow(evt);
                    return;

                case KeyCode.Insert when command:
                    Copy(evt.timestamp);
                    Swallow(evt);
                    return;

                case KeyCode.Insert when shift:
                    Paste(evt.timestamp);
                    Swallow(evt);
                    return;

                case KeyCode.Delete when shift && !command:
                    Cut(evt.timestamp);
                    Swallow(evt);
                    return;
            }

            if (command && HandleShortcut(key, shift, evt.timestamp))
            {
                Swallow(evt);
                return;
            }

            // The field deals with the remaining keys itself, except where it cannot: when part
            // of the selection is outside it, or when its text has changed and it has not drawn
            // the new text yet. Until it has, it still works from the layout of the old text,
            // and would move or delete in the wrong place. The document does the work instead.
            bool detached = _cursorClamped || _selectClamped || !_layoutCurrent;

            if (IsNavigation(key))
            {
                if (detached || (command && (key == KeyCode.Home || key == KeyCode.End)))
                {
                    NavigateInDocument(key, shift, command);
                    Swallow(evt);
                }

                return;
            }

            if (!detached) return;

            if (key == KeyCode.Backspace || key == KeyCode.Delete)
            {
                if (_selection.IsEmpty && !IsReadOnly)
                {
                    int caret = _selection.Caret;
                    int other;

                    if (key == KeyCode.Backspace) other = command ? CaretNavigation.WordLeft(_document, caret) : CaretNavigation.Left(_document, caret);
                    else other = command ? CaretNavigation.WordRight(_document, caret) : CaretNavigation.Right(_document, caret);

                    _selection = new CodeSelection(other, caret);
                }

                if (!_selection.IsEmpty) RunReplace(string.Empty);

                Swallow(evt);
                return;
            }

            if (character >= ' ' && character != (char)127 && !command)
            {
                if (!IsReadOnly) RunCommand(EditCommand.Type, character.ToString());

                Swallow(evt);
            }
        }

        private bool HandleShortcut(KeyCode key, bool shift, long timestamp)
        {
            switch (key)
            {
                case KeyCode.Z:
                    UndoOrRedo(!shift);
                    return true;

                case KeyCode.Y:
                    UndoOrRedo(false);
                    return true;

                case KeyCode.S:
                    SaveRequested?.Invoke(this);
                    return true;

                case KeyCode.A:
                    ApplySelection(new CodeSelection(0, _document.Length), false, false);
                    return true;

                case KeyCode.Slash:
                case KeyCode.KeypadDivide:
                    RunToggleComment();
                    return true;

                case KeyCode.LeftBracket when shift && _showFolding:
                    OnFoldShortcut(true);
                    return true;

                case KeyCode.RightBracket when shift && _showFolding:
                    OnFoldShortcut(false);
                    return true;

                case KeyCode.C:
                    Copy(timestamp);
                    return true;

                case KeyCode.X:
                    Cut(timestamp);
                    return true;

                case KeyCode.V:
                    Paste(timestamp);
                    return true;

                default:
                    return false;
            }
        }

        // In the Editor the clipboard keys do not arrive as keys at all: the Edit menu takes
        // them and sends its commands to whatever has focus.
        private void OnExecuteCommand(ExecuteCommandEvent evt)
        {
            if (!_bound) return;

            PullSelection();

            switch (evt.commandName)
            {
                case "Copy":
                    Copy(evt.timestamp);
                    break;

                case "Cut":
                    Cut(evt.timestamp);
                    break;

                case "Paste":
                    Paste(evt.timestamp);
                    break;

                case "SelectAll":
                    ApplySelection(new CodeSelection(0, _document.Length), false, false);
                    break;

                default:
                    return;
            }

            evt.StopPropagation();
        }

        private void Swallow(EventBase evt)
        {
            evt.StopPropagation();

            // Stops the panel from treating Tab as "move focus to the next control".
            focusController?.IgnoreEvent(evt);
        }

        // If the caret has been scrolled away from, a key press goes back to it, which also
        // puts its line (and the lines around it) back in the field.
        private void BringCaretIntoField()
        {
            int line = _document.GetPosition(_selection.Caret).Line;

            GetVisibleLines(out int first, out int last);

            if (line >= first && line <= last && !_cursorClamped) return;

            RequestReveal();
            ApplyReveal();
            PlanWindow(false);

            // The horizontal half of the reveal waits for layout.
            RequestReveal();
        }

        private void RunTab(bool outdent)
        {
            if (IsReadOnly) return;

            RunCommand(outdent ? EditCommand.Outdent : EditCommand.Tab, null);
        }

        private void RunNewLine()
        {
            if (IsReadOnly) return;

            RunCommand(EditCommand.NewLine, null);
        }

        private void RunToggleComment()
        {
            if (IsReadOnly) return;

            RunCommand(EditCommand.ToggleComment, null);
        }

        private void RunReplace(string text)
        {
            if (IsReadOnly) return;

            RunCommand(EditCommand.Replace, text);
        }

        private void RunCommand(EditCommand command, string text)
        {
            CodeSelection result;

            _syncSuspended++;

            try
            {
                switch (command)
                {
                    case EditCommand.Tab:
                        result = EditorCommands.Tab(_document, _selection, _indentOptions);
                        break;

                    case EditCommand.Outdent:
                        result = EditorCommands.Outdent(_document, _selection, _indentOptions);
                        break;

                    case EditCommand.NewLine:
                        result = EditorCommands.NewLine(_document, _selection, _indentation, _indentOptions);
                        break;

                    case EditCommand.ToggleComment:
                        result = EditorCommands.ToggleLineComment(_document, _selection, _session?.Language?.Configuration?.LineComment);
                        break;

                    default:
                        // Typing joins the undo step of the typing before it, as it does when
                        // the field handles it.
                        result = EditorCommands.Replace(_document, _selection, text, command == EditCommand.Type);
                        break;
                }
            }
            finally
            {
                _syncSuspended--;
            }

            if (_syncPending) SyncFromDocument();

            ApplySelection(result, true, false, command != EditCommand.Type);

            if (command == EditCommand.Type) _editedSinceTick = true;
        }

        private void NavigateInDocument(KeyCode key, bool extend, bool command)
        {
            int caret = _selection.Caret;
            int target;
            var vertical = false;

            switch (key)
            {
                case KeyCode.LeftArrow:
                    if (!extend && !_selection.IsEmpty) target = _selection.Start;
                    else target = command ? CaretNavigation.WordLeft(_document, caret) : CaretNavigation.Left(_document, caret);
                    break;

                case KeyCode.RightArrow:
                    if (!extend && !_selection.IsEmpty) target = _selection.End;
                    else target = command ? CaretNavigation.WordRight(_document, caret) : CaretNavigation.Right(_document, caret);
                    break;

                case KeyCode.UpArrow:
                    target = MoveVertically(caret, -1);
                    vertical = true;
                    break;

                case KeyCode.DownArrow:
                    target = MoveVertically(caret, 1);
                    vertical = true;
                    break;

                case KeyCode.Home:
                    target = command ? 0 : CaretNavigation.LineStart(_document, caret);
                    break;

                case KeyCode.End:
                    target = command ? _document.Length : CaretNavigation.LineEnd(_document, caret);
                    break;

                default:
                    return;
            }

            ApplySelection(extend ? _selection.WithCaret(target) : CodeSelection.At(target), true, vertical);
        }

        private void MoveByPage(bool down, bool extend)
        {
            GetVisibleRows(out int first, out int last);

            int rows = Math.Max(1, last - first - 1);
            int target = MoveVertically(_selection.Caret, down ? rows : -rows);

            ApplySelection(extend ? _selection.WithCaret(target) : CodeSelection.At(target), true, true);
        }

        // A clipboard key can arrive both as a key and as a menu command for the one press.
        private bool IsRepeatedClipboardCommand(string command, long timestamp)
        {
            bool repeated = command == _lastClipboardCommand && Math.Abs(timestamp - _lastClipboardStamp) < ClipboardRepeatMs;

            _lastClipboardCommand = command;
            _lastClipboardStamp = timestamp;

            return repeated;
        }

        private void Copy(long timestamp)
        {
            if (IsRepeatedClipboardCommand("Copy", timestamp) || _selection.IsEmpty) return;

            GUIUtility.systemCopyBuffer = _document.GetText(_selection.Span);
        }

        private void Cut(long timestamp)
        {
            if (IsRepeatedClipboardCommand("Cut", timestamp) || _selection.IsEmpty) return;

            GUIUtility.systemCopyBuffer = _document.GetText(_selection.Span);
            RunReplace(string.Empty);
        }

        private void Paste(long timestamp)
        {
            if (IsRepeatedClipboardCommand("Paste", timestamp)) return;

            string text = GUIUtility.systemCopyBuffer;

            if (!string.IsNullOrEmpty(text)) RunReplace(text);
        }

        private static bool IsShortcutThatLeavesTheViewAlone(KeyCode key, bool command)
        {
            return command && (key == KeyCode.S || key == KeyCode.A || key == KeyCode.C || key == KeyCode.Insert);
        }

        private static bool IsNavigation(KeyCode key)
        {
            return key == KeyCode.LeftArrow || key == KeyCode.RightArrow || key == KeyCode.UpArrow
                || key == KeyCode.DownArrow || key == KeyCode.Home || key == KeyCode.End;
        }

        private static bool IsModifier(KeyCode key)
        {
            switch (key)
            {
                case KeyCode.LeftShift:
                case KeyCode.RightShift:
                case KeyCode.LeftControl:
                case KeyCode.RightControl:
                case KeyCode.LeftAlt:
                case KeyCode.RightAlt:
                case KeyCode.LeftCommand:
                case KeyCode.RightCommand:
                case KeyCode.LeftWindows:
                case KeyCode.RightWindows:
                case KeyCode.AltGr:
                case KeyCode.CapsLock:
                case KeyCode.Numlock:
                    return true;

                default:
                    return false;
            }
        }

        #endregion

        #region Types

        private enum EditCommand
        {
            Tab,
            Outdent,
            NewLine,
            ToggleComment,
            Replace,
            Type
        }

        #endregion
    }
}
