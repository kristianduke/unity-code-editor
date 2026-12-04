using System;
using System.Collections.Generic;
using System.Threading;

namespace Hitbox.Code
{
    /// <summary>
    /// Where a service wants its slow work to run.
    /// </summary>
    /// <remarks>
    /// Services are written as plain synchronous code and declare this; the editor does the
    /// scheduling. A service that wraps something bound to the main thread (most embedded
    /// interpreters) says <see cref="Main"/>. One that only reads the snapshot it is given says
    /// <see cref="Background"/> and must then touch no Unity API. On platforms without threads,
    /// background work is run on the main thread instead.
    /// </remarks>
    public enum AnalysisThread
    {
        /// <summary>Run on the main thread, between frames.</summary>
        Main,

        /// <summary>Run on a worker thread.</summary>
        Background
    }

    /// <summary>
    /// How serious a diagnostic is.
    /// </summary>
    public enum DiagnosticSeverity
    {
        /// <summary>A suggestion, drawn faintly.</summary>
        Hint,

        Info,

        Warning,

        Error
    }

    /// <summary>
    /// Something a language has to say about a stretch of the document: an error, a warning, a hint.
    /// </summary>
    public readonly struct CodeDiagnostic
    {
        #region Fields

        /// <summary>The characters the message is about. Underlined in the editor.</summary>
        public readonly TextSpan Span;

        public readonly DiagnosticSeverity Severity;

        /// <summary>The message shown when the pointer rests on the underline.</summary>
        public readonly string Message;

        /// <summary>The language's own code for the problem, such as <c>"CS1002"</c>. May be null.</summary>
        public readonly string Code;

        /// <summary>Who reported it, such as <c>"python"</c> or <c>"compiler"</c>. May be null.</summary>
        public readonly string Source;

        #endregion

        #region Methods

        /// <summary>The same diagnostic over a different span, used to keep it in place across an edit.</summary>
        public CodeDiagnostic WithSpan(TextSpan span)
        {
            return new CodeDiagnostic(span, Severity, Message, Code, Source);
        }

        public override string ToString()
        {
            return Severity + " " + Span + " " + Message;
        }

        #endregion

        #region Constructors

        public CodeDiagnostic(TextSpan span, DiagnosticSeverity severity, string message, string code = null, string source = null)
        {
            Span = span;
            Severity = severity;
            Message = message ?? string.Empty;
            Code = code;
            Source = source;
        }

        #endregion
    }

    /// <summary>
    /// Checks a document and reports what is wrong with it.
    /// </summary>
    /// <remarks>
    /// Called some time after the typing stops, with a snapshot. If the document changes while the
    /// provider is working, the token is cancelled and the result is thrown away, so there is no
    /// need to guard against stale text; stopping early when cancelled is a courtesy.
    /// </remarks>
    public interface IDiagnosticProvider
    {
        /// <summary>Where <see cref="Analyze"/> should run.</summary>
        AnalysisThread Thread { get; }

        /// <summary>
        /// How long to wait after the last edit before running, in milliseconds. Cheap checks can
        /// ask for very little; anything that compiles should ask for a few hundred.
        /// </summary>
        int DebounceMs { get; }

        /// <summary>
        /// Checks one snapshot.
        /// </summary>
        /// <param name="snapshot">The text to check.</param>
        /// <param name="output">List to add diagnostics to. Spans are offsets into the snapshot.</param>
        /// <param name="cancellation">Cancelled when the document has moved on.</param>
        void Analyze(DocumentSnapshot snapshot, List<CodeDiagnostic> output, CancellationToken cancellation);
    }

    /// <summary>
    /// Pushes diagnostics that arrive on their own schedule rather than in answer to an edit.
    /// </summary>
    /// <remarks>
    /// This is for results that only exist after something outside the editor has happened, the
    /// obvious one being Unity's own compiler finishing after a save. What it publishes is keyed by
    /// <see cref="ICodeDocumentSource.PersistentKey"/> and replaces whatever the same publisher last
    /// reported for that document.
    /// </remarks>
    public interface IDiagnosticPublisher
    {
        /// <summary>Raised on the main thread with a document key and its complete set of diagnostics.</summary>
        event Action<string, IReadOnlyList<CodeDiagnostic>> Published;
    }

    /// <summary>
    /// A stretch of the document given a token kind by something that understands more than the
    /// line tokenizer does.
    /// </summary>
    public readonly struct ClassifiedSpan
    {
        #region Fields

        /// <summary>The characters classified, as offsets into the snapshot.</summary>
        public readonly TextSpan Span;

        public readonly TokenKind Kind;

        #endregion

        #region Constructors

        public ClassifiedSpan(TextSpan span, TokenKind kind)
        {
            Span = span;
            Kind = kind;
        }

        #endregion
    }

    /// <summary>
    /// Refines the tokenizer's colours with knowledge it cannot have, such as which identifiers
    /// name types.
    /// </summary>
    /// <remarks>
    /// The line tokenizer's result is always drawn first, immediately. A classifier's spans are laid
    /// over it when they arrive, so highlighting never waits on a parser and never goes blank if a
    /// classifier is slow or absent.
    /// </remarks>
    public interface IDocumentClassifier
    {
        /// <summary>Where <see cref="Classify"/> should run.</summary>
        AnalysisThread Thread { get; }

        /// <summary>
        /// Classifies one snapshot.
        /// </summary>
        /// <param name="snapshot">The text to classify.</param>
        /// <param name="output">List to add spans to, in order and without overlaps.</param>
        /// <param name="cancellation">Cancelled when the document has moved on.</param>
        void Classify(DocumentSnapshot snapshot, List<ClassifiedSpan> output, CancellationToken cancellation);
    }

    /// <summary>
    /// How text is indented: with tabs or spaces, and how wide.
    /// </summary>
    public readonly struct IndentOptions
    {
        #region Fields

        /// <summary>Four spaces, with tabs shown four columns wide.</summary>
        public static readonly IndentOptions Default = new IndentOptions(false, 4, 4);

        /// <summary>True to indent with tab characters, false to indent with spaces.</summary>
        public readonly bool UseTabs;

        /// <summary>Columns in one level of indentation.</summary>
        public readonly int IndentSize;

        /// <summary>Columns a tab character spans when shown.</summary>
        public readonly int TabSize;

        #endregion

        #region Properties

        /// <summary>The characters that make one level of indentation.</summary>
        public string Unit => UseTabs ? "\t" : new string(' ', IndentSize);

        #endregion

        #region Constructors

        public IndentOptions(bool useTabs, int indentSize, int tabSize)
        {
            UseTabs = useTabs;
            IndentSize = Math.Max(1, indentSize);
            TabSize = Math.Max(1, tabSize);
        }

        #endregion
    }

    /// <summary>
    /// Decides how far to indent a new line.
    /// </summary>
    public interface IIndentationService
    {
        /// <summary>
        /// The whitespace to start a new line with when Enter is pressed.
        /// </summary>
        /// <param name="snapshot">The text before the line break is inserted.</param>
        /// <param name="offset">Where the caret is, and so where the line will break.</param>
        /// <param name="options">The indentation style in use.</param>
        string GetNewLineIndent(DocumentSnapshot snapshot, int offset, IndentOptions options);
    }

    /// <summary>
    /// What a completion stands for, which decides the icon beside it.
    /// </summary>
    public enum CompletionKind
    {
        Text,

        Keyword,

        Variable,

        Function,

        Type,

        Module,

        Property,

        Snippet
    }

    /// <summary>
    /// One entry in the completion list.
    /// </summary>
    public readonly struct CompletionItem
    {
        #region Fields

        /// <summary>What the list shows, and what typed characters are matched against.</summary>
        public readonly string Label;

        /// <summary>What is inserted when the entry is chosen.</summary>
        public readonly string InsertText;

        /// <summary>Extra text shown beside the label, such as a signature. May be null.</summary>
        public readonly string Detail;

        public readonly CompletionKind Kind;

        /// <summary>Higher sorts nearer the top among entries that match equally well.</summary>
        public readonly int Priority;

        #endregion

        #region Constructors

        public CompletionItem(string label, CompletionKind kind, string detail = null, string insertText = null, int priority = 0)
        {
            Label = label ?? string.Empty;
            InsertText = insertText ?? Label;
            Detail = detail;
            Kind = kind;
            Priority = priority;
        }

        #endregion
    }

    /// <summary>
    /// Offers completions at the caret.
    /// </summary>
    /// <remarks>
    /// Return everything that could follow at that position and leave matching to the editor: it
    /// filters and sorts against the word being typed, replaces that word when an entry is chosen,
    /// and merges the lists of every provider in the session.
    /// </remarks>
    public interface ICompletionProvider
    {
        /// <summary>Where <see cref="GetCompletions"/> should run.</summary>
        AnalysisThread Thread { get; }

        /// <summary>
        /// True when typing this character should open the list by itself, as <c>'.'</c> usually
        /// does. Typing an identifier and pressing Ctrl+Space open it regardless.
        /// </summary>
        bool IsTrigger(char typed);

        /// <summary>
        /// Lists what could be completed.
        /// </summary>
        /// <param name="snapshot">The text as it stands.</param>
        /// <param name="offset">Where the caret is.</param>
        /// <param name="output">List to add entries to.</param>
        /// <param name="cancellation">Cancelled when the document has moved on.</param>
        void GetCompletions(DocumentSnapshot snapshot, int offset, List<CompletionItem> output, CancellationToken cancellation);
    }
}
