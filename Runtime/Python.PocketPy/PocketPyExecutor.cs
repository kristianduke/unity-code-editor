using System;
using Hitbox.Python;

namespace Hitbox.Code.Python.PocketPy
{
    /// <summary>
    /// Runs a whole Python script in an interpreter of its own.
    /// </summary>
    /// <remarks>
    /// Each run gets a fresh VM that is destroyed afterwards, so a run starts from nothing and
    /// leaves nothing behind: no variables from the last run, and nothing added to the VM the
    /// game itself uses.
    /// <para>
    /// The interpreter runs on the calling thread and <see cref="Execute"/> returns when the
    /// script ends. What bounds a script that never ends is the VM's time limit, where its
    /// options set one, and <see cref="PocketPyServices.Tick"/>.
    /// </para>
    /// </remarks>
    public sealed class PocketPyExecutor : IScriptExecutor, IDebuggableExecutor
    {
        #region Fields

        private const string DefaultName = "<script>";

        private readonly Func<PythonVMOptions> _options;

        // Read from other threads by RequestCancel.
        private volatile PythonVM _running;

        #endregion

        #region Methods

        public ExecutionResult Execute(string source, string name, IExecutionSink sink)
        {
            if (!PocketPyServices.IsAvailable) return PocketPyServices.Unavailable();
            if (_running != null) return ExecutionResult.Failure("Busy", "A script is already running.");

            if (string.IsNullOrEmpty(name)) name = DefaultName;

            PythonVM vm;

            try
            {
                vm = PythonRuntime.CreateVM(PocketPyVm.Options(_options, "code-run"));
            }
            catch (Exception exception) when (PocketPyServices.IsUnavailable(exception))
            {
                return PocketPyServices.Unavailable();
            }
            catch (InvalidOperationException exception)
            {
                return ExecutionResult.Failure("Unavailable", exception.Message);
            }

            Action<string> print = line => sink?.Write(OutputStream.Out, line);

            vm.Output += print;
            vm.Tick = PocketPyServices.Tick;

            _running = vm;

            try
            {
                return PocketPyVm.Run(() => vm.Exec(source ?? string.Empty, name), name);
            }
            finally
            {
                _running = null;

                // Destroyed first, while the handler is still attached: destroying a VM hands
                // over whatever the script printed without ending the line.
                if (vm.IsAlive) vm.Dispose();

                vm.Output -= print;

                PocketPyServices.RaiseRunFinished();
            }
        }

        public void RequestCancel()
        {
            _running?.RequestKill();
        }

        /// <summary>
        /// Prepares a script to run under the debugger, in a VM of its own that the session
        /// destroys when it is disposed.
        /// </summary>
        public IDebugSession StartDebugging(string source, string name, IExecutionSink sink, DebugOptions options)
        {
            if (string.IsNullOrEmpty(name)) name = DefaultName;
            if (!PocketPyServices.IsAvailable) return PocketPyDebugSession.Failed(name, PocketPyServices.Unavailable());

            PythonVM vm;

            try
            {
                vm = PythonRuntime.CreateVM(PocketPyVm.Options(_options, "code-debug"));
            }
            catch (Exception exception) when (PocketPyServices.IsUnavailable(exception))
            {
                return PocketPyDebugSession.Failed(name, PocketPyServices.Unavailable());
            }
            catch (InvalidOperationException exception)
            {
                return PocketPyDebugSession.Failed(name, ExecutionResult.Failure("Unavailable", exception.Message));
            }

            Action<string> print = line => sink?.Write(OutputStream.Out, line);

            vm.Output += print;

            PythonTask task = null;
            string fileName = name;

            // Compiling can fail (a syntax error, a locked feature); the session then starts
            // out ended, with the error as its result.
            ExecutionResult compiled = PocketPyVm.Run(() =>
            {
                task = vm.StartTask(source ?? string.Empty, fileName, new PythonTaskOptions
                {
                    PauseAtStart = options != null && options.PauseAtStart,
                    LinesPerSecond = options != null ? Math.Max(0d, options.LinesPerSecond) : 0d
                });
            }, name);

            if (task == null)
            {
                if (vm.IsAlive) vm.Dispose();

                vm.Output -= print;

                return PocketPyDebugSession.Failed(name, compiled);
            }

            PocketPyDebugSession session = PocketPyDebugSession.Owning(task, name, vm, print);

            if (options?.Breakpoints != null) session.SetBreakpoints(options.Breakpoints);

            return session;
        }

        #endregion

        #region Constructors

        /// <param name="options">Gives the options for each run's VM. Null for the restricted profile.</param>
        public PocketPyExecutor(Func<PythonVMOptions> options = null)
        {
            _options = options;
        }

        #endregion
    }

    /// <summary>
    /// What running a script and running console input have in common.
    /// </summary>
    internal static class PocketPyVm
    {
        #region Methods

        public static PythonVMOptions Options(Func<PythonVMOptions> factory, string name)
        {
            PythonVMOptions options = factory?.Invoke() ?? PythonVMOptions.Sandboxed();

            if (string.IsNullOrEmpty(options.Name)) options.Name = name;

            return options;
        }

        /// <summary>Runs something in a VM and turns the ways it can end into a result.</summary>
        public static ExecutionResult Run(Action action, string fileName)
        {
            try
            {
                action();

                return ExecutionResult.Success();
            }
            catch (PythonKilledException exception)
            {
                return ExecutionResult.Stopped(exception.PythonType, Describe(exception));
            }
            catch (PythonException exception)
            {
                string traceback = string.IsNullOrEmpty(exception.PythonTraceback) ? null : exception.PythonTraceback.TrimEnd();

                return ExecutionResult.Failure(exception.PythonType, exception.PythonMessage, traceback, PythonTraceback.FindLine(traceback, fileName));
            }
            catch (ArgumentException exception)
            {
                // Text the interpreter will not take: too long for the VM's limit, or with a
                // NUL in it.
                return ExecutionResult.Failure("ValueError", exception.Message);
            }
            catch (InvalidOperationException exception)
            {
                return ExecutionResult.Failure("RuntimeError", exception.Message);
            }
        }

        private static string Describe(PythonKilledException exception)
        {
            if (exception is PythonTimeoutException) return "The script ran for longer than it is allowed to and was stopped.";
            if (exception is PythonMemoryException) return "The script used more memory than it is allowed to and was stopped.";

            return "The script was stopped.";
        }

        #endregion
    }
}
