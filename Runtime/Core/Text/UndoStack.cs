using System.Collections.Generic;

namespace Hitbox.Code
{
    /// <summary>
    /// The undo and redo history of one document.
    /// </summary>
    /// <remarks>
    /// UI Toolkit's text field has no undo of its own, and the editor's commands (block indent,
    /// completion) change text behind its back in any case, so the history has to live with the
    /// document. A step is a list of edits because one command can touch many lines and must come
    /// back out in one go.
    /// </remarks>
    internal sealed class UndoStack
    {
        #region Fields

        private const int MaxSteps = 2000;

        private readonly List<Step> _undo = new List<Step>();
        private readonly List<Step> _redo = new List<Step>();

        private Step _group;
        private int _groupDepth;
        private bool _mergeBroken;

        #endregion

        #region Properties

        public bool CanUndo => _undo.Count > 0;

        public bool CanRedo => _redo.Count > 0;

        #endregion

        #region Methods

        /// <summary>Adds an edit that has just been applied to the document.</summary>
        public void Record(Edit edit, bool allowMerge)
        {
            _redo.Clear();

            if (_groupDepth > 0)
            {
                _group ??= new Step(false);
                _group.Edits.Add(edit);
                return;
            }

            if (allowMerge && !_mergeBroken && _undo.Count > 0 && _undo[^1].TryMerge(edit)) return;

            _mergeBroken = false;

            var step = new Step(allowMerge);
            step.Edits.Add(edit);
            Push(step);
        }

        /// <summary>Starts collecting edits into a single step. Calls nest.</summary>
        public void BeginGroup()
        {
            _groupDepth++;
        }

        /// <summary>Closes the group opened by the matching <see cref="BeginGroup"/>.</summary>
        public void EndGroup()
        {
            if (_groupDepth == 0) return;
            if (--_groupDepth > 0 || _group == null) return;

            Push(_group);
            _group = null;
        }

        /// <summary>
        /// Stops the next edit from joining the one before it, as when the caret is moved between
        /// two bursts of typing.
        /// </summary>
        public void BreakMerge()
        {
            _mergeBroken = true;
        }

        /// <summary>Takes the newest step off the undo side and files it for redo.</summary>
        public bool TryUndo(out IReadOnlyList<Edit> edits)
        {
            return Move(_undo, _redo, out edits);
        }

        /// <summary>Takes the newest undone step back for reapplying.</summary>
        public bool TryRedo(out IReadOnlyList<Edit> edits)
        {
            return Move(_redo, _undo, out edits);
        }

        public void Clear()
        {
            _undo.Clear();
            _redo.Clear();
            _group = null;
            _groupDepth = 0;
            _mergeBroken = false;
        }

        private void Push(Step step)
        {
            _undo.Add(step);

            if (_undo.Count > MaxSteps) _undo.RemoveAt(0);
        }

        private bool Move(List<Step> from, List<Step> to, out IReadOnlyList<Edit> edits)
        {
            edits = null;

            if (from.Count == 0) return false;

            Step step = from[^1];
            from.RemoveAt(from.Count - 1);
            to.Add(step);

            // Whatever is typed next starts a step of its own, on either side of an undo.
            _mergeBroken = true;

            edits = step.Edits;
            return true;
        }

        #endregion

        #region Types

        /// <summary>One replacement, with both texts kept so it can run in either direction.</summary>
        internal readonly struct Edit
        {
            public readonly int Start;
            public readonly string Removed;
            public readonly string Inserted;

            public Edit(int start, string removed, string inserted)
            {
                Start = start;
                Removed = removed;
                Inserted = inserted;
            }
        }

        private sealed class Step
        {
            public readonly List<Edit> Edits = new List<Edit>(1);

            private readonly bool _mergeable;

            public Step(bool mergeable)
            {
                _mergeable = mergeable;
            }

            /// <summary>
            /// Folds a keystroke into this step when it continues the same run of typing or deleting.
            /// </summary>
            /// <remarks>
            /// Runs break at whitespace so undo walks back a word at a time. Undoing a letter at a
            /// time is tedious, and undoing a whole paragraph at once loses work.
            /// </remarks>
            public bool TryMerge(Edit edit)
            {
                if (!_mergeable || Edits.Count != 1) return false;

                Edit previous = Edits[0];

                bool typing = previous.Removed.Length == 0 && previous.Inserted.Length > 0 &&
                              edit.Removed.Length == 0 && edit.Inserted.Length == 1 &&
                              edit.Start == previous.Start + previous.Inserted.Length;

                if (typing)
                {
                    char before = previous.Inserted[^1];
                    char typed = edit.Inserted[0];

                    if (before == '\n' || typed == '\n') return false;
                    if (char.IsWhiteSpace(before) != char.IsWhiteSpace(typed)) return false;

                    Edits[0] = new Edit(previous.Start, string.Empty, previous.Inserted + edit.Inserted);
                    return true;
                }

                bool deleting = previous.Inserted.Length == 0 && previous.Removed.Length > 0 &&
                                edit.Inserted.Length == 0 && edit.Removed.Length == 1 &&
                                edit.Removed[0] != '\n' && previous.Removed.IndexOf('\n') < 0;

                if (!deleting) return false;

                if (edit.Start + 1 == previous.Start)
                {
                    // Backspace: the removed text grows to the left.
                    Edits[0] = new Edit(edit.Start, edit.Removed + previous.Removed, string.Empty);
                    return true;
                }

                if (edit.Start == previous.Start)
                {
                    // Delete key: the caret stays put and the removed text grows to the right.
                    Edits[0] = new Edit(previous.Start, previous.Removed + edit.Removed, string.Empty);
                    return true;
                }

                return false;
            }
        }

        #endregion
    }
}
