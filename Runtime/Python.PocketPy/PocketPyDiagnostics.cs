using System;
using System.Collections.Generic;
using System.Threading;
using Hitbox.Python;

namespace Hitbox.Code.Python.PocketPy
{
    /// <summary>
    /// Asks the interpreter's own compiler whether the text is valid Python.
    /// </summary>
    /// <remarks>
    /// The compiler stops at the first mistake and names only its line, so this adds at most
    /// one mark, on the whole of that line. That is worth less than a mark on the offending
    /// bracket, so when the checks that need no interpreter have already found an error this
    /// provider stays quiet: the compiler would only be reporting the same mistake again, and
    /// often on a later line where it finally gave up.
    /// <para>
    /// Nothing is run. The text is compiled in a VM the interpreter keeps for tools, on the
    /// main thread because the interpreter allows no other.
    /// </para>
    /// </remarks>
    public sealed class PocketPyDiagnostics : IDiagnosticProvider
    {
        #region Fields

        public const string SourceName = "python";

        /// <summary>Text longer than this is not compiled on every pause in typing.</summary>
        public const int MaxLength = 400000;

        private const string DefaultFileName = "<editor>";

        private readonly LexicalDiagnosticProvider _lexical = PythonLanguage.CreateLexicalDiagnostics();
        private readonly List<CodeDiagnostic> _lexicalOutput = new List<CodeDiagnostic>();
        private readonly string _fileName;

        #endregion

        #region Properties

        public AnalysisThread Thread => AnalysisThread.Main;

        /// <summary>Longer than the lexical checks wait: compiling is the dearer of the two.</summary>
        public int DebounceMs => 400;

        #endregion

        #region Methods

        public void Analyze(DocumentSnapshot snapshot, List<CodeDiagnostic> output, CancellationToken cancellation)
        {
            if (!PocketPyServices.IsAvailable || snapshot.Length == 0 || snapshot.Length > MaxLength) return;

            // The interpreter refuses text with a NUL in it, and it is not Python anyway.
            if (snapshot.Text.IndexOf('\0') >= 0) return;

            _lexicalOutput.Clear();
            _lexical.Analyze(snapshot, _lexicalOutput, cancellation);

            for (var i = 0; i < _lexicalOutput.Count; i++)
            {
                if (_lexicalOutput[i].Severity == DiagnosticSeverity.Error) return;
            }

            if (cancellation.IsCancellationRequested) return;

            string message;
            int line;

            try
            {
                message = PythonRuntime.CheckSyntax(snapshot.Text, _fileName, out line);
            }
            catch (Exception exception) when (PocketPyServices.IsUnavailable(exception))
            {
                return;
            }
            catch (InvalidOperationException)
            {
                // No VM to spare, or the interpreter is shutting down. Try again on the next edit.
                return;
            }

            if (message == null) return;

            output.Add(new CodeDiagnostic(Locate(snapshot, line), DiagnosticSeverity.Error, message, null, SourceName));
        }

        /// <summary>
        /// The part of a line to mark: from its first character that is not indentation to
        /// its last that is not trailing space.
        /// </summary>
        /// <param name="line">The line as the interpreter counts it, from one.</param>
        internal static TextSpan Locate(DocumentSnapshot snapshot, int line)
        {
            int index = Math.Min(Math.Max(line - 1, 0), snapshot.LineCount - 1);
            TextSpan span = snapshot.GetLineSpan(index);
            string text = snapshot.Text;

            int start = span.Start, end = span.End;

            while (start < end && char.IsWhiteSpace(text[start])) start++;
            while (end > start && char.IsWhiteSpace(text[end - 1])) end--;

            // An error on an empty line is usually about the end of the one before, as when
            // the file stops in the middle of a block.
            if (start == end && index > 0) return Locate(snapshot, index);

            return new TextSpan(start, end - start);
        }

        #endregion

        #region Constructors

        /// <param name="fileName">The name to compile under, as it should appear in messages.</param>
        public PocketPyDiagnostics(string fileName = null)
        {
            _fileName = string.IsNullOrEmpty(fileName) ? DefaultFileName : fileName;
        }

        #endregion
    }
}
