using System;

namespace Hitbox.Code
{
    /// <summary>
    /// Which kind of text a running script produced.
    /// </summary>
    public enum OutputStream
    {
        /// <summary>What the script printed.</summary>
        Out,

        /// <summary>An error message or traceback.</summary>
        Error,

        /// <summary>The value of an expression entered at a prompt.</summary>
        Result,

        /// <summary>The input itself, repeated back so a console reads as a transcript.</summary>
        Echo
    }

    /// <summary>
    /// Receives what a running script writes.
    /// </summary>
    public interface IExecutionSink
    {
        /// <summary>
        /// Called with each piece of output, on the thread the script runs on.
        /// </summary>
        /// <param name="stream">Which kind of output this is.</param>
        /// <param name="text">The text, usually one line without its line ending.</param>
        void Write(OutputStream stream, string text);
    }

    /// <summary>
    /// How a run ended.
    /// </summary>
    public readonly struct ExecutionResult
    {
        #region Fields

        /// <summary>True when the script ran to the end without raising.</summary>
        public readonly bool Succeeded;

        /// <summary>True when the run was stopped from outside or ran out of its budget.</summary>
        public readonly bool Cancelled;

        /// <summary>The language's name for the error, such as <c>"NameError"</c>. Null on success.</summary>
        public readonly string ErrorType;

        /// <summary>The error's message. Null on success.</summary>
        public readonly string ErrorMessage;

        /// <summary>The full traceback as the language formats it. Null when there is none.</summary>
        public readonly string Traceback;

        /// <summary>Zero-based line the error points at, or -1 when it is not known.</summary>
        public readonly int ErrorLine;

        #endregion

        #region Methods

        /// <summary>A run that finished normally.</summary>
        public static ExecutionResult Success()
        {
            return new ExecutionResult(true, false, null, null, null, -1);
        }

        /// <summary>A run that ended in an error.</summary>
        public static ExecutionResult Failure(string errorType, string errorMessage, string traceback = null, int errorLine = -1)
        {
            return new ExecutionResult(false, false, errorType, errorMessage, traceback, errorLine);
        }

        /// <summary>A run that was stopped before it finished.</summary>
        public static ExecutionResult Stopped(string errorType, string errorMessage)
        {
            return new ExecutionResult(false, true, errorType, errorMessage, null, -1);
        }

        #endregion

        #region Constructors

        public ExecutionResult(bool succeeded, bool cancelled, string errorType, string errorMessage, string traceback, int errorLine)
        {
            Succeeded = succeeded;
            Cancelled = cancelled;
            ErrorType = errorType;
            ErrorMessage = errorMessage;
            Traceback = traceback;
            ErrorLine = errorLine;
        }

        #endregion
    }

    /// <summary>
    /// Runs a whole script.
    /// </summary>
    /// <remarks>
    /// <see cref="Execute"/> returns when the script has finished, which for most embedded
    /// interpreters means the calling thread is blocked meanwhile. An implementation is expected to
    /// bound that itself (a time budget, a periodic check) and to honour
    /// <see cref="RequestCancel"/> from any thread.
    /// </remarks>
    public interface IScriptExecutor
    {
        /// <summary>
        /// Runs <paramref name="source"/> to completion.
        /// </summary>
        /// <param name="source">The script text.</param>
        /// <param name="name">Name to show in error messages, such as a file name.</param>
        /// <param name="sink">Receives the script's output. May be null to discard it.</param>
        ExecutionResult Execute(string source, string name, IExecutionSink sink);

        /// <summary>Asks a run in progress to stop. Safe to call from any thread.</summary>
        void RequestCancel();
    }

    /// <summary>
    /// What a console should do with the input typed so far.
    /// </summary>
    public enum ReplInputState
    {
        /// <summary>The input is a whole statement and can be run.</summary>
        Complete,

        /// <summary>The input is the start of something longer; show a continuation prompt.</summary>
        Incomplete,

        /// <summary>The input can never become valid; run it so the error is reported.</summary>
        Invalid
    }

    /// <summary>
    /// An interactive session: statements are entered one at a time and share their variables.
    /// </summary>
    public interface IReplSession : IDisposable
    {
        /// <summary>Prompt before a new statement, such as <c>"&gt;&gt;&gt; "</c>.</summary>
        string Prompt { get; }

        /// <summary>Prompt before each further line of an unfinished statement, such as <c>"... "</c>.</summary>
        string ContinuationPrompt { get; }

        /// <summary>
        /// Decides whether the lines entered so far make a whole statement.
        /// </summary>
        /// <param name="pending">Everything entered since the last prompt, lines joined by <c>'\n'</c>.</param>
        ReplInputState CheckInput(string pending);

        /// <summary>
        /// Runs one statement in the session.
        /// </summary>
        /// <param name="source">The statement, as passed to <see cref="CheckInput"/>.</param>
        /// <param name="sink">Receives output, and the value of a bare expression.</param>
        ExecutionResult Submit(string source, IExecutionSink sink);

        /// <summary>Asks a statement in progress to stop. Safe to call from any thread.</summary>
        void RequestCancel();

        /// <summary>Forgets every variable and starts the session afresh.</summary>
        void Reset();
    }
}
