using System;
using System.Collections.Generic;

namespace Hitbox.Code
{
    /// <summary>
    /// Where a script being debugged is.
    /// </summary>
    public enum DebugState
    {
        /// <summary>The script runs, or waits for its next turn: a few lines a frame, or a game action that takes time.</summary>
        Running,

        /// <summary>The script is stopped at a line: a breakpoint, a finished step, or a pause. Only the debugger moves it on.</summary>
        Paused,

        /// <summary>The script has finished, failed or been stopped. <see cref="IDebugSession.Result"/> says how.</summary>
        Ended
    }

    /// <summary>
    /// One variable as the debugger shows it: its name and its value as text.
    /// </summary>
    public readonly struct DebugVariable
    {
        #region Fields

        public readonly string Name;

        /// <summary>The value as the language writes it, shortened when long.</summary>
        public readonly string Value;

        #endregion

        #region Constructors

        public DebugVariable(string name, string value)
        {
            Name = name;
            Value = value;
        }

        #endregion
    }

    /// <summary>
    /// One call on the stack of a paused script.
    /// </summary>
    public sealed class DebugFrame
    {
        #region Properties

        /// <summary>The function's name, or the language's name for top-level code.</summary>
        public string Function { get; }

        /// <summary>The file or script name the code came from.</summary>
        public string File { get; }

        /// <summary>Zero-based line about to run.</summary>
        public int Line { get; }

        /// <summary>The frame's variables, when they were asked for; otherwise empty.</summary>
        public IReadOnlyList<DebugVariable> Variables { get; }

        #endregion

        #region Methods

        public override string ToString()
        {
            return Function + " (" + File + ":" + (Line + 1) + ")";
        }

        #endregion

        #region Constructors

        public DebugFrame(string function, string file, int line, IReadOnlyList<DebugVariable> variables = null)
        {
            Function = function;
            File = file;
            Line = line;
            Variables = variables ?? Array.Empty<DebugVariable>();
        }

        #endregion
    }

    /// <summary>
    /// How a debug run starts.
    /// </summary>
    public sealed class DebugOptions
    {
        #region Properties

        /// <summary>Stop on the first line, before anything runs.</summary>
        public bool PauseAtStart { get; set; }

        /// <summary>Zero-based lines to stop at. May be changed later with <see cref="IDebugSession.SetBreakpoints"/>.</summary>
        public IReadOnlyCollection<int> Breakpoints { get; set; }

        /// <summary>Lines run per second, to watch a script work. Zero runs at full speed.</summary>
        public double LinesPerSecond { get; set; }

        #endregion
    }

    /// <summary>
    /// A script run that can be paused, stepped and inspected, a little at a time.
    /// </summary>
    /// <remarks>
    /// Nothing runs on its own: whoever owns the session calls <see cref="Update"/> once a
    /// frame, and the script runs for a moment each time. A <see cref="CodeEditorElement"/>
    /// given the session with <see cref="CodeEditorElement.DebugSession"/> does that while it
    /// is on screen, unless told to leave it to a game that drives the script itself.
    /// <para>
    /// Lines are zero-based, as everywhere in the editor, and refer to the session's own
    /// script (<see cref="Name"/>).
    /// </para>
    /// </remarks>
    public interface IDebugSession : IDisposable
    {
        /// <summary>The name the script runs under, as passed to the executor.</summary>
        string Name { get; }

        DebugState State { get; }

        /// <summary>
        /// Zero-based line of the script about to run, or -1 when that is not known or the
        /// script is inside code from somewhere else.
        /// </summary>
        int CurrentLine { get; }

        /// <summary>Why the script last stopped, in a few words ("Breakpoint", "Step", "Paused"), or null.</summary>
        string StopReason { get; }

        /// <summary>How the run ended, once <see cref="State"/> is <see cref="DebugState.Ended"/>.</summary>
        ExecutionResult Result { get; }

        /// <summary>Lines run per second. Zero runs at full speed. May be changed at any time.</summary>
        double LinesPerSecond { get; set; }

        /// <summary>Raised whenever the state or the current line changes.</summary>
        event Action<IDebugSession> Changed;

        /// <summary>Runs the script for a moment, if it is running. Call once a frame.</summary>
        void Update(float deltaTime);

        /// <summary>The call stack while paused, innermost call first; empty otherwise.</summary>
        IReadOnlyList<DebugFrame> GetCallStack(bool includeVariables);

        /// <summary>Replaces the breakpoints. Zero-based lines of this session's script.</summary>
        void SetBreakpoints(IReadOnlyCollection<int> lines);

        /// <summary>Lets a paused script run on.</summary>
        void Continue();

        /// <summary>Stops a running script at its next line.</summary>
        void Pause();

        /// <summary>Runs a paused script to the next line, going into calls.</summary>
        void StepInto();

        /// <summary>Runs a paused script to the next line of the same function.</summary>
        void StepOver();

        /// <summary>Runs a paused script until the current function returns.</summary>
        void StepOut();

        /// <summary>Ends the run for good.</summary>
        void Stop();
    }

    /// <summary>
    /// An executor that can also run a script under the debugger. Offered as a language service
    /// beside <see cref="IScriptExecutor"/> by languages that support it.
    /// </summary>
    public interface IDebuggableExecutor
    {
        /// <summary>
        /// Prepares <paramref name="source"/> to run under the debugger. Nothing runs until the
        /// session's first <see cref="IDebugSession.Update"/>. A script that cannot start (a
        /// syntax error, say) gives a session that has already ended, with the error as its
        /// result.
        /// </summary>
        IDebugSession StartDebugging(string source, string name, IExecutionSink sink, DebugOptions options);
    }
}
