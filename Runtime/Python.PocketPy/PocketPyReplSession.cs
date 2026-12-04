using System;
using System.Collections.Generic;
using Hitbox.Python;

namespace Hitbox.Code.Python.PocketPy
{
    /// <summary>
    /// An interactive Python session: one statement at a time, with variables that last from
    /// one to the next.
    /// </summary>
    /// <remarks>
    /// The session has a VM of its own, created when the first statement is run, so nothing
    /// typed here reaches the VM the game uses. The interpreter destroys every VM when scripts
    /// are recompiled and when Play mode starts or stops; the session then starts again with a
    /// new one on the next statement and says that its variables are gone.
    /// </remarks>
    public sealed class PocketPyReplSession : IReplSession
    {
        #region Fields

        private const string FileName = "<console>";

        // Python that gives every name as one string, a name to a line. This interpreter's
        // dir() wants an argument, so the session's own names are asked of its module.
        private const string ListGlobals = "'\\n'.join(dir(__import__('__main__')))";
        private const string ListMembers = "'\\n'.join(dir({0}))";

        private readonly Func<PythonVMOptions> _options;

        private volatile PythonVM _vm;
        private bool _hadVm;
        private bool _running;

        #endregion

        #region Properties

        public string Prompt => ">>> ";

        public string ContinuationPrompt => "... ";

        /// <summary>True when the session has an interpreter that could be asked something right now.</summary>
        public bool IsIdle
        {
            get
            {
                PythonVM vm = _vm;

                return vm != null && vm.IsAlive && !_running && !vm.IsRunning;
            }
        }

        #endregion

        #region Methods

        public ReplInputState CheckInput(string pending)
        {
            return PythonInputScanner.Check(pending);
        }

        public ExecutionResult Submit(string source, IExecutionSink sink)
        {
            if (!PocketPyServices.IsAvailable) return PocketPyServices.Unavailable();
            if (_running) return ExecutionResult.Failure("Busy", "A statement is already running.");
            if (string.IsNullOrWhiteSpace(source)) return ExecutionResult.Success();

            PythonVM vm = _vm;

            if (vm == null || !vm.IsAlive)
            {
                try
                {
                    vm = PythonRuntime.CreateVM(PocketPyVm.Options(_options, "code-console"));
                }
                catch (Exception exception) when (PocketPyServices.IsUnavailable(exception))
                {
                    return PocketPyServices.Unavailable();
                }
                catch (InvalidOperationException exception)
                {
                    return ExecutionResult.Failure("Unavailable", exception.Message);
                }

                if (_hadVm) sink?.Write(OutputStream.Echo, "# The interpreter was restarted. Variables from before are gone.");

                _vm = vm;
                _hadVm = true;
            }

            Action<string> print = line => sink?.Write(OutputStream.Out, line);

            vm.Output += print;
            vm.Tick = PocketPyServices.Tick;

            _running = true;

            try
            {
                return PocketPyVm.Run(() => RunStatement(vm, source), FileName);
            }
            finally
            {
                _running = false;

                if (vm.IsAlive) vm.Output -= print;

                PocketPyServices.RaiseRunFinished();
            }
        }

        public void RequestCancel()
        {
            PythonVM vm = _vm;

            if (vm != null && vm.IsRunning) vm.RequestKill();
        }

        public void Reset()
        {
            DestroyVm();

            // A reset is asked for, so the next statement need not explain the empty session.
            _hadVm = false;
        }

        public void Dispose()
        {
            DestroyVm();
        }

        /// <summary>
        /// Lists the names the session knows: its variables, or the members of what
        /// <paramref name="target"/> names.
        /// </summary>
        /// <param name="target">A name or a dotted path of names such as <c>player.inventory</c>,
        /// or null for the session's own variables. It is evaluated, so it must be nothing
        /// more than names: reading an attribute can run a script's code, calling something
        /// certainly does.</param>
        /// <param name="output">Receives the names.</param>
        /// <returns>False when there is no interpreter to ask or the target does not exist.</returns>
        public bool TryListNames(string target, List<string> output)
        {
            if (output == null) throw new ArgumentNullException(nameof(output));
            if (!IsIdle) return false;
            if (target != null && !IsDottedName(target)) return false;

            string joined;

            try
            {
                joined = _vm.Eval<string>(target == null ? ListGlobals : string.Format(ListMembers, target));
            }
            catch (PythonException)
            {
                return false;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
            catch (ArgumentException)
            {
                return false;
            }
            catch (InvalidCastException)
            {
                return false;
            }

            if (string.IsNullOrEmpty(joined)) return true;

            foreach (string name in joined.Split('\n'))
            {
                if (name.Length > 0) output.Add(name);
            }

            return true;
        }

        /// <summary>True for one name, or several joined by single dots, and nothing else.</summary>
        internal static bool IsDottedName(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;

            var partStart = true;

            foreach (char character in text)
            {
                if (character == '.')
                {
                    if (partStart) return false;

                    partStart = true;
                    continue;
                }

                bool letter = character == '_' || char.IsLetter(character);

                if (!letter && (partStart || !char.IsDigit(character))) return false;

                partStart = false;
            }

            return !partStart;
        }

        // As the interactive prompt does it: one statement whose value, if it is an
        // expression, is printed. Several statements pasted together are not "one statement"
        // to the compiler, and are run as a block instead.
        private static void RunStatement(PythonVM vm, string source)
        {
            PyObject code;

            try
            {
                code = vm.Compile(source, FileName, PythonCompileMode.Single);
            }
            catch (PythonSyntaxException)
            {
                code = vm.Compile(source, FileName, PythonCompileMode.Exec);
            }

            using (code) vm.Exec(code);
        }

        private void DestroyVm()
        {
            PythonVM vm = _vm;

            _vm = null;

            // A VM cannot be destroyed from inside one of its own scripts; it is left to the
            // interpreter's own shutdown in that case.
            if (vm != null && vm.IsAlive && !vm.IsRunning) vm.Dispose();
        }

        #endregion

        #region Constructors

        /// <param name="options">Gives the options for the session's VM. Null for the restricted profile.</param>
        public PocketPyReplSession(Func<PythonVMOptions> options = null)
        {
            _options = options;
        }

        #endregion
    }
}
