using System;

namespace Hitbox.Code
{
    /// <summary>
    /// A document frozen at one version.
    /// </summary>
    /// <remarks>
    /// Language services are handed one of these rather than the live document, for two reasons: it
    /// can cross to a worker thread, and the text cannot shift under a service half-way through its
    /// work. <see cref="Version"/> lets the caller discard a result that arrives after newer edits.
    /// </remarks>
    public sealed class DocumentSnapshot
    {
        #region Fields

        private readonly int[] _lineStarts;

        #endregion

        #region Properties

        /// <summary>The document version this was taken at.</summary>
        public int Version { get; }

        /// <summary>The whole text, with <c>'\n'</c> line endings.</summary>
        public string Text { get; }

        /// <summary>The document's language at the time, or null for plain text.</summary>
        public string LanguageId { get; }

        /// <summary>Number of characters.</summary>
        public int Length => Text.Length;

        /// <summary>Number of lines. Never less than one.</summary>
        public int LineCount => _lineStarts.Length;

        #endregion

        #region Methods

        /// <summary>The characters of one line, without its line ending.</summary>
        public TextSpan GetLineSpan(int line)
        {
            int start = _lineStarts[line];
            int end = line + 1 < _lineStarts.Length ? _lineStarts[line + 1] - 1 : Text.Length;

            return new TextSpan(start, end - start);
        }

        /// <summary>The characters of one line as a slice of <see cref="Text"/>, with no copy made.</summary>
        public ReadOnlySpan<char> GetLine(int line)
        {
            TextSpan span = GetLineSpan(line);
            return Text.AsSpan(span.Start, span.Length);
        }

        /// <summary>Turns an offset into a line and column.</summary>
        public LinePosition GetPosition(int offset)
        {
            offset = Math.Max(0, Math.Min(offset, Text.Length));

            int line = LineIndex.Find(_lineStarts, offset);
            return new LinePosition(line, offset - _lineStarts[line]);
        }

        /// <summary>
        /// Turns a line and column into an offset, pulling a position outside the text back to the
        /// nearest one inside it.
        /// </summary>
        public int GetOffset(LinePosition position)
        {
            int line = Math.Max(0, Math.Min(position.Line, _lineStarts.Length - 1));
            TextSpan span = GetLineSpan(line);

            return span.Start + Math.Max(0, Math.Min(position.Column, span.Length));
        }

        #endregion

        #region Constructors

        internal DocumentSnapshot(int version, string text, string languageId, int[] lineStarts)
        {
            Version = version;
            Text = text;
            LanguageId = languageId;
            _lineStarts = lineStarts;
        }

        /// <summary>
        /// Builds a snapshot straight from text, for tools and tests that have no live document.
        /// </summary>
        public DocumentSnapshot(string text, string languageId = null)
        {
            var document = new CodeDocument(text, languageId);
            DocumentSnapshot snapshot = document.Snapshot();

            Version = snapshot.Version;
            Text = snapshot.Text;
            LanguageId = snapshot.LanguageId;
            _lineStarts = snapshot._lineStarts;
        }

        #endregion
    }
}
