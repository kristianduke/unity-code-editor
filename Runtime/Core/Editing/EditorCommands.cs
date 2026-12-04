using System;
using System.Collections.Generic;

namespace Hitbox.Code
{
    /// <summary>
    /// The editing commands that are more than "insert what was typed": new line with indent,
    /// Tab, block indent and outdent, and toggling line comments.
    /// </summary>
    /// <remarks>
    /// Each command edits the document and returns where the selection belongs afterwards. None
    /// of them touches the UI, which keeps them testable without a panel and lets the editor
    /// element stay a thin layer that maps keys to calls.
    /// <para>
    /// Commands never merge into the undo step before them, and a command that makes several
    /// edits wraps them in one undo group, so one key press is always one undo.
    /// </para>
    /// </remarks>
    internal static class EditorCommands
    {
        #region Methods

        /// <summary>Replaces the selection with <paramref name="text"/> and puts the caret after it.</summary>
        public static CodeSelection Replace(CodeDocument document, CodeSelection selection, string text, bool mergeUndo = false)
        {
            text = CodeDocument.NormalizeLineEndings(text);

            int start = selection.Start;

            document.Apply(new TextChange(start, selection.Length, text), mergeUndo);

            return CodeSelection.At(start + text.Length);
        }

        /// <summary>
        /// Starts a new line at the caret, indented as the language asks, or like the line being
        /// left when the language has no opinion.
        /// </summary>
        public static CodeSelection NewLine(CodeDocument document, CodeSelection selection, IIndentationService indentation, IndentOptions options)
        {
            int start = selection.Start;

            string indent = indentation != null
                ? indentation.GetNewLineIndent(document.Snapshot(), start, options) ?? string.Empty
                : GetLeadingWhitespace(document, start);

            return Replace(document, selection, "\n" + indent);
        }

        /// <summary>
        /// What Tab does: indents the selected lines when the selection spans more than one,
        /// and otherwise moves the caret to the next indent stop.
        /// </summary>
        public static CodeSelection Tab(CodeDocument document, CodeSelection selection, IndentOptions options)
        {
            if (document.GetPosition(selection.Start).Line != document.GetPosition(selection.End).Line)
            {
                return Indent(document, selection, options);
            }

            string insert = "\t";

            if (!options.UseTabs)
            {
                int column = GetVisualColumn(document, selection.Start, options.TabSize);

                insert = new string(' ', options.IndentSize - column % options.IndentSize);
            }

            return Replace(document, selection, insert);
        }

        /// <summary>Adds one indent to every selected line that is not blank.</summary>
        public static CodeSelection Indent(CodeDocument document, CodeSelection selection, IndentOptions options)
        {
            GetLineRange(document, selection, out int first, out int last);

            var edits = new List<TextChange>();
            string unit = options.Unit;

            for (int line = first; line <= last; line++)
            {
                TextSpan span = document.GetLineSpan(line);

                if (!IsBlank(document, span)) edits.Add(new TextChange(span.Start, 0, unit));
            }

            return ApplyAll(document, selection, edits);
        }

        /// <summary>Takes up to one indent off the front of every selected line.</summary>
        public static CodeSelection Outdent(CodeDocument document, CodeSelection selection, IndentOptions options)
        {
            GetLineRange(document, selection, out int first, out int last);

            var edits = new List<TextChange>();

            for (int line = first; line <= last; line++)
            {
                TextSpan span = document.GetLineSpan(line);
                int remove = 0;

                if (span.Length > 0 && document[span.Start] == '\t')
                {
                    remove = 1;
                }
                else
                {
                    while (remove < options.IndentSize && remove < span.Length && document[span.Start + remove] == ' ') remove++;
                }

                if (remove > 0) edits.Add(new TextChange(span.Start, remove, string.Empty));
            }

            return ApplyAll(document, selection, edits);
        }

        /// <summary>
        /// Comments the selected lines out, or back in when every one of them already is.
        /// </summary>
        /// <param name="lineComment">The language's line comment marker, such as <c>#</c> or <c>//</c>.</param>
        public static CodeSelection ToggleLineComment(CodeDocument document, CodeSelection selection, string lineComment)
        {
            if (string.IsNullOrEmpty(lineComment)) return selection;

            GetLineRange(document, selection, out int first, out int last);

            // The marker goes in at the shallowest indent among the lines, so a commented block
            // keeps its shape and comes back unchanged when the comment is taken off again.
            var allCommented = true;
            var anyCode = false;
            int minIndent = int.MaxValue;

            for (int line = first; line <= last; line++)
            {
                TextSpan span = document.GetLineSpan(line);

                if (IsBlank(document, span)) continue;

                int indent = CountLeadingWhitespace(document, span);

                anyCode = true;
                minIndent = Math.Min(minIndent, indent);

                if (!StartsWith(document, span.Start + indent, span.End, lineComment)) allCommented = false;
            }

            var edits = new List<TextChange>();

            if (!anyCode)
            {
                // Nothing but blank lines: start a comment where the caret's line ends.
                TextSpan span = document.GetLineSpan(document.GetPosition(selection.Caret).Line);

                edits.Add(new TextChange(span.End, 0, lineComment + " "));
            }
            else
            {
                for (int line = first; line <= last; line++)
                {
                    TextSpan span = document.GetLineSpan(line);

                    if (IsBlank(document, span)) continue;

                    if (allCommented)
                    {
                        int at = span.Start + CountLeadingWhitespace(document, span);
                        int length = lineComment.Length;

                        if (at + length < span.End && document[at + length] == ' ') length++;

                        edits.Add(new TextChange(at, length, string.Empty));
                    }
                    else
                    {
                        edits.Add(new TextChange(span.Start + minIndent, 0, lineComment + " "));
                    }
                }
            }

            return ApplyAll(document, selection, edits);
        }

        /// <summary>
        /// Where <paramref name="offset"/> ends up after <paramref name="change"/>. An offset
        /// inside removed text snaps to where the removal began; one sitting exactly where text
        /// is inserted stays in front of it.
        /// </summary>
        public static int MapOffset(int offset, TextChange change)
        {
            if (offset <= change.Start) return offset;
            if (offset >= change.Start + change.OldLength) return offset + change.Delta;

            return change.Start;
        }

        /// <summary>The lines a selection touches. A selection that stops at the very start of
        /// a line does not count as touching it.</summary>
        internal static void GetLineRange(CodeDocument document, CodeSelection selection, out int first, out int last)
        {
            first = document.GetPosition(selection.Start).Line;

            LinePosition end = document.GetPosition(selection.End);

            last = end.Line;

            if (last > first && end.Column == 0) last--;
        }

        /// <summary>
        /// The column <paramref name="offset"/> is drawn in, counting a tab as far as the next
        /// tab stop.
        /// </summary>
        internal static int GetVisualColumn(CodeDocument document, int offset, int tabSize)
        {
            int start = document.GetLineSpan(document.GetPosition(offset).Line).Start;
            var column = 0;

            for (int i = start; i < offset; i++)
            {
                column += document[i] == '\t' ? tabSize - column % tabSize : 1;
            }

            return column;
        }

        private static CodeSelection ApplyAll(CodeDocument document, CodeSelection selection, List<TextChange> edits)
        {
            if (edits.Count == 0) return selection;

            int anchor = selection.Anchor;
            int caret = selection.Caret;

            document.BeginUndoGroup();

            try
            {
                // Bottom up, so the offsets of the edits still to come are not disturbed.
                for (int i = edits.Count - 1; i >= 0; i--)
                {
                    document.Apply(edits[i], false);
                }
            }
            finally
            {
                document.EndUndoGroup();
            }

            var shift = 0;
            int newAnchor = anchor, newCaret = caret;
            bool anchorDone = false, caretDone = false;

            // The edits are in ascending order and in terms of the text before any of them, so
            // walking them once with a running shift maps both ends of the selection.
            foreach (TextChange edit in edits)
            {
                if (!anchorDone) anchorDone = MapThrough(anchor, edit, shift, ref newAnchor);
                if (!caretDone) caretDone = MapThrough(caret, edit, shift, ref newCaret);

                shift += edit.Delta;
            }

            if (!anchorDone) newAnchor = anchor + shift;
            if (!caretDone) newCaret = caret + shift;

            return new CodeSelection(newAnchor, newCaret);
        }

        // Returns true once the offset's final place is known, because the edit is at or after it.
        private static bool MapThrough(int offset, TextChange edit, int shift, ref int mapped)
        {
            if (offset <= edit.Start)
            {
                mapped = offset + shift;
                return true;
            }

            if (offset >= edit.Start + edit.OldLength) return false;

            mapped = edit.Start + shift;
            return true;
        }

        private static string GetLeadingWhitespace(CodeDocument document, int offset)
        {
            TextSpan span = document.GetLineSpan(document.GetPosition(offset).Line);
            int end = span.Start;

            while (end < offset && (document[end] == ' ' || document[end] == '\t')) end++;

            return document.GetText(TextSpan.FromBounds(span.Start, end));
        }

        private static int CountLeadingWhitespace(CodeDocument document, TextSpan line)
        {
            var count = 0;

            while (count < line.Length && (document[line.Start + count] == ' ' || document[line.Start + count] == '\t')) count++;

            return count;
        }

        private static bool IsBlank(CodeDocument document, TextSpan line)
        {
            return CountLeadingWhitespace(document, line) == line.Length;
        }

        private static bool StartsWith(CodeDocument document, int offset, int end, string value)
        {
            if (offset + value.Length > end) return false;

            for (var i = 0; i < value.Length; i++)
            {
                if (document[offset + i] != value[i]) return false;
            }

            return true;
        }

        #endregion
    }
}
