using System;
using Hitbox.Python;
using UnityEngine;

namespace Hitbox.Code.Python.PocketPy
{
    /// <summary>
    /// Connects the Python language of the code editor to the Hitbox Python interpreter:
    /// syntax checks by the real compiler, running a script, and an interactive session.
    /// </summary>
    /// <remarks>
    /// This assembly only compiles when the <c>com.hitbox.python</c> package is installed.
    /// Without it Python still has colouring, indentation and the checks that need no
    /// interpreter; nothing here is missed at compile time.
    /// </remarks>
    public sealed class PocketPyServices : ICodeServiceProvider
    {
        #region Fields

        private static readonly PocketPyServices Instance = new PocketPyServices();

        private static Func<CodeSessionContext, PythonVMOptions> _optionsFactory = DefaultOptions;
        private static bool _unavailable;

        #endregion

        #region Events

        /// <summary>Raised on the main thread each time a script or console input has finished running.</summary>
        public static event Action RunFinished;

        #endregion

        #region Properties

        /// <summary>
        /// Decides how much a script run from an editor or a console may do. Called for each
        /// editor and console as it is set up.
        /// </summary>
        /// <remarks>
        /// By default, code run from a panel of the Unity Editor gets the trusted profile, as
        /// the project's own scripts do, and code run from a runtime panel (in a player, or in
        /// Play mode) gets the restricted profile with its time and memory limits. Replace
        /// this to grant a runtime console more, or an Editor tool less. Assigning null puts
        /// the default back.
        /// </remarks>
        public static Func<CodeSessionContext, PythonVMOptions> OptionsFactory
        {
            get => _optionsFactory;
            set => _optionsFactory = value ?? DefaultOptions;
        }

        /// <summary>
        /// Called a few times a second while a script runs, with the milliseconds it has run
        /// for so far; return true to stop it. The Unity Editor uses this to show a progress
        /// bar with a Cancel button. Null for none.
        /// </summary>
        public static Func<long, bool> Tick { get; set; }

        /// <summary>
        /// False once the interpreter's native library has turned out to be missing for this
        /// platform. Checks and runs then report that instead of trying again.
        /// </summary>
        public static bool IsAvailable => !_unavailable;

        #endregion

        #region Methods

        public void Contribute(CodeSessionContext context, ICodeServiceCollection services)
        {
            // After the checks that need no interpreter, which give better positions.
            services.Add<IDiagnosticProvider>(new PocketPyDiagnostics(context.Source?.DisplayName), -10);
            var executor = new PocketPyExecutor(() => _optionsFactory(context));

            services.Add<IScriptExecutor>(executor);
            services.Add<IDebuggableExecutor>(executor);
            var repl = new PocketPyReplSession(() => _optionsFactory(context));

            services.Add<IReplSession>(repl);
            services.Add<ICompletionProvider>(new PocketPyCompletionProvider(repl));
        }

        internal static PythonVMOptions DefaultOptions(CodeSessionContext context)
        {
            return context != null && context.IsEditor ? PythonVMOptions.Trusted : PythonVMOptions.Sandboxed();
        }

        /// <summary>True for the exceptions that mean the native library cannot be used at all.</summary>
        internal static bool IsUnavailable(Exception exception)
        {
            if (!(exception is DllNotFoundException) && !(exception is EntryPointNotFoundException) && !(exception is BadImageFormatException)) return false;

            _unavailable = true;

            return true;
        }

        internal static void RaiseRunFinished()
        {
            RunFinished?.Invoke();
        }

        internal static ExecutionResult Unavailable()
        {
            return ExecutionResult.Failure("Unavailable", "The Python interpreter has no native library for this platform.");
        }

        // Registering is idempotent, so doing it on every subsystem registration also covers
        // entering play mode with domain reload turned off. The hooks are left as they are:
        // whoever set them did so on purpose.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void RegisterAtRuntime()
        {
            CodeLanguageRegistry.AddServiceProvider(PythonLanguage.LanguageId, Instance);
        }

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        private static void RegisterInEditor()
        {
            CodeLanguageRegistry.AddServiceProvider(PythonLanguage.LanguageId, Instance);
        }
#endif

        #endregion

        #region Constructors

        private PocketPyServices()
        {
        }

        #endregion
    }
}
