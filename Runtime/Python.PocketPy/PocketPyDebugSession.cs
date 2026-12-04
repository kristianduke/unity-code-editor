using System;
using System.Collections.Generic;
using Hitbox.Python;

namespace Hitbox.Code.Python.PocketPy
{
    /// <summary>
    /// A Hitbox Python <see cref="PythonTask"/> seen as a generic <see cref="IDebugSession"/>,
    /// so a <see cref="CodeEditorElement"/> can show where it is and set its breakpoints.
    /// </summary>
    /// <remarks>
    /// Sessions made by <see cref="PocketPyExecutor.StartDebugging"/> run in a VM of their own,
    /// destroyed when the session is disposed. A game that runs its own task (a unit driven by
    /// a player's script, say) wraps it with <see cref="FromTask"/> and keeps its VM; it then
    /// usually drives the task itself and sets <see cref="CodeEditorElement.DriveDebugSession"/>
    /// to false on the editor that shows it.
    /// </remarks>
    public sealed class PocketPyDebugSession : IDebugSession
    {
        #region Fields

        private readonly PythonTask _task;
        private readonly PythonVM _ownedVm;
        private readonly Action<string> _print;
        private readonly int[] _noLines = Array.Empty<int>();

        private ExecutionResult _result;
        private ExecutionResult? _failedToStart;
        private int _currentLine = -1;
        private bool _disposed;

        #endregion

        #region Events

        public event Action<IDebugSession> Changed;

        #endregion

        #region Properties

        public string Name { get; }

        /// <summary>The task behind the session. Null for a session whose script never started.</summary>
        public PythonTask Task => _task;

        public DebugState State
        {
            get
            {
                if (_task == null || _task.IsDone) return DebugState.Ended;

                return _task.State == PythonTaskState.Paused ? DebugState.Paused : DebugState.Running;
            }
        }

        public int CurrentLine => State == DebugState.Ended ? -1 : _currentLine;

        public string StopReason
        {
            get
            {
                if (_task == null) return null;

                switch (_task.StopReason)
                {
                    case PythonStopReason.Breakpoint: return "Breakpoint";
                    case PythonStopReason.Step: return "Step";
                    case PythonStopReason.PauseRequest: return "Paused";
                    case PythonStopReason.Waiting: return "Waiting";
                    case PythonStopReason.TimeSlice:
                    case PythonStopReason.LineBudget: return "Running";
                    default: return null;
                }
            }
        }

        public ExecutionResult Result => _failedToStart ?? _result;

        public double LinesPerSecond
        {
            get => _task != null ? _task.LinesPerSecond : 0d;
            set
            {
                if (_task != null) _task.LinesPerSecond = Math.Max(0d, value);
            }
        }

        #endregion

        #region Methods

        /// <summary>
        /// Wraps a task the game created and drives. The session never disposes the task's VM.
        /// </summary>
        public static PocketPyDebugSession FromTask(PythonTask task)
        {
            if (task == null) throw new ArgumentNullException(nameof(task));

            return new PocketPyDebugSession(task, task.FileName, null, null);
        }

        internal static PocketPyDebugSession Failed(string name, ExecutionResult result)
        {
            return new PocketPyDebugSession(name, result);
        }

        internal static PocketPyDebugSession Owning(PythonTask task, string name, PythonVM vm, Action<string> print)
        {
            return new PocketPyDebugSession(task, name, vm, print);
        }

        public void Update(float deltaTime)
        {
            if (_task == null || _disposed) return;

            _task.Update(deltaTime);
        }

        public IReadOnlyList<DebugFrame> GetCallStack(bool includeVariables)
        {
            if (_task == null || State != DebugState.Paused) return Array.Empty<DebugFrame>();

            IReadOnlyList<PythonStackFrame> stack = _task.GetCallStack(includeVariables);
            var frames = new List<DebugFrame>(stack.Count);

            foreach (PythonStackFrame frame in stack)
            {
                DebugVariable[] variables = null;

                if (includeVariables)
                {
                    variables = new DebugVariable[frame.Variables.Count];

                    for (var i = 0; i < variables.Length; i++) variables[i] = new DebugVariable(frame.Variables[i].Key, frame.Variables[i].Value);
                }

                frames.Add(new DebugFrame(frame.Function, frame.File, frame.Line - 1, variables));
            }

            return frames;
        }

        public void SetBreakpoints(IReadOnlyCollection<int> lines)
        {
            if (_task == null || !_task.VM.IsAlive) return;

            var oneBased = new List<int>(lines != null ? lines.Count : 0);

            if (lines != null)
            {
                foreach (int line in lines) oneBased.Add(line + 1);
            }

            _task.VM.SetBreakpoints(Name, oneBased.Count > 0 ? oneBased : (IEnumerable<int>)_noLines);
        }

        public void Continue()
        {
            _task?.Continue();
            RaiseChanged();
        }

        public void Pause()
        {
            _task?.Pause();
            RaiseChanged();
        }

        public void StepInto()
        {
            _task?.StepInto();
            RaiseChanged();
        }

        public void StepOver()
        {
            _task?.StepOver();
            RaiseChanged();
        }

        public void StepOut()
        {
            _task?.StepOut();
            RaiseChanged();
        }

        public void Stop()
        {
            _task?.Cancel();
        }

        public void Dispose()
        {
            if (_disposed) return;

            _disposed = true;

            if (_task != null)
            {
                _task.Cancel();
                _task.Paused -= OnTaskMoved;
                _task.Advanced -= OnTaskMoved;
                _task.Ended -= OnTaskEnded;
            }

            if (_ownedVm != null)
            {
                // Destroyed while the handler is still attached: destroying a VM hands over
                // whatever the script printed without ending the line.
                if (_ownedVm.IsAlive) _ownedVm.Dispose();

                if (_print != null) _ownedVm.Output -= _print;
            }
        }

        private void OnTaskMoved(PythonTask task)
        {
            _currentLine = FindLine();
            RaiseChanged();
        }

        private void OnTaskEnded(PythonTask task)
        {
            _currentLine = -1;
            _result = ToResult(task);

            RaiseChanged();
            PocketPyServices.RaiseRunFinished();
        }

        // The innermost line that belongs to this session's script. Inside a function from
        // another module the stack is searched for the call that led there.
        private int FindLine()
        {
            if (_task.IsDone) return -1;
            if (string.Equals(_task.File, Name, StringComparison.Ordinal)) return _task.Line - 1;

            foreach (PythonStackFrame frame in _task.GetCallStack())
            {
                if (string.Equals(frame.File, Name, StringComparison.Ordinal)) return frame.Line - 1;
            }

            return -1;
        }

        private ExecutionResult ToResult(PythonTask task)
        {
            switch (task.State)
            {
                case PythonTaskState.Finished:
                    return ExecutionResult.Success();
                case PythonTaskState.Cancelled:
                    return ExecutionResult.Stopped("Cancelled", "The script was stopped.");
            }

            PythonException error = task.Error;

            if (error == null) return ExecutionResult.Failure("RuntimeError", "The script failed.");
            if (error is PythonTimeoutException) return ExecutionResult.Stopped(error.PythonType, "The script ran for longer than it is allowed to in one step and was stopped.");
            if (error is PythonMemoryException) return ExecutionResult.Stopped(error.PythonType, "The script used more memory than it is allowed to and was stopped.");
            if (error is PythonKilledException) return ExecutionResult.Stopped(error.PythonType, "The script was stopped.");

            string traceback = string.IsNullOrEmpty(error.PythonTraceback) ? null : error.PythonTraceback.TrimEnd();

            return ExecutionResult.Failure(error.PythonType, error.PythonMessage, traceback, PythonTraceback.FindLine(traceback, Name));
        }

        private void RaiseChanged()
        {
            Changed?.Invoke(this);
        }

        #endregion

        #region Constructors

        private PocketPyDebugSession(PythonTask task, string name, PythonVM ownedVm, Action<string> print)
        {
            _task = task;
            _ownedVm = ownedVm;
            _print = print;
            Name = name;

            _task.Paused += OnTaskMoved;
            _task.Advanced += OnTaskMoved;
            _task.Ended += OnTaskEnded;
        }

        private PocketPyDebugSession(string name, ExecutionResult result)
        {
            Name = name;
            _failedToStart = result;
        }

        #endregion
    }
}
