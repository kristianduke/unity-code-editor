using System.Collections.Generic;
using UnityEngine;

namespace Hitbox.Code.Python
{
    /// <summary>
    /// Python, as far as it can be supported from text alone: colouring and indentation.
    /// </summary>
    /// <remarks>
    /// Nothing here needs an interpreter, so it works in any project and on any platform. Checking
    /// for errors, running code and the interactive console are added to this same language by a
    /// separate assembly that is only compiled when the Hitbox Python package is installed.
    /// </remarks>
    public sealed class PythonLanguage : ICodeLanguage
    {
        #region Fields

        /// <summary>The id Python is registered under.</summary>
        public const string LanguageId = "python";

        /// <summary>The one instance, as registered.</summary>
        public static readonly PythonLanguage Instance = new PythonLanguage();

        private static readonly string[] Extensions = { ".py" };

        // The built-in names that are types rather than functions, for the completion list.
        private static readonly WordSet BuiltinTypes = new WordSet(
            "bool", "bytes", "dict", "float", "int", "list", "object", "property", "set", "slice",
            "str", "tuple", "type");

        private static readonly ICompletionProvider KeywordCompletions = new WordListCompletionProvider(PythonTokenizer.Keywords.Words, CompletionKind.Keyword);
        private static readonly ICompletionProvider BuiltinCompletions = new WordListCompletionProvider(CreateBuiltinCompletions());

        #endregion

        #region Properties

        public string Id => LanguageId;

        public string DisplayName => "Python";

        public IReadOnlyList<string> FileExtensions => Extensions;

        public LanguageConfiguration Configuration { get; } = new LanguageConfiguration
        {
            LineComment = "#",
            Indent = new IndentOptions(false, 4, 4)
        };

        #endregion

        #region Methods

        public void Contribute(CodeSessionContext context, ICodeServiceCollection services)
        {
            services.Add<ILineTokenizer>(PythonTokenizer.Instance);
            services.Add<IIndentationService>(PythonIndentation.Instance);

            // One for each session: a pass keeps its working state in the instance.
            services.Add<IDiagnosticProvider>(new PythonLexicalDiagnostics());
            services.Add<IFoldingProvider>(new IndentationFoldingProvider(Configuration.Indent.TabSize));

            services.Add<ICompletionProvider>(KeywordCompletions);
            services.Add<ICompletionProvider>(BuiltinCompletions);
            services.Add<ICompletionProvider>(new DocumentWordCompletionProvider());
        }

        private static List<CompletionItem> CreateBuiltinCompletions()
        {
            var items = new List<CompletionItem>();

            foreach (string word in PythonTokenizer.Builtins.Words)
            {
                CompletionKind kind = CompletionKind.Function;

                // Exceptions are spelt with a capital; nothing else built in is.
                if (char.IsUpper(word[0]) || BuiltinTypes.Contains(word)) kind = CompletionKind.Type;
                else if (word == "self" || word == "cls") kind = CompletionKind.Variable;

                items.Add(new CompletionItem(word, kind));
            }

            return items;
        }

        /// <summary>
        /// The checks that need no interpreter: brackets, strings and indentation. A new
        /// instance each time, since a pass keeps its working state in the instance. For a
        /// tool that wants to check Python text without an editor.
        /// </summary>
        public static LexicalDiagnosticProvider CreateLexicalDiagnostics()
        {
            return new PythonLexicalDiagnostics();
        }

        // Registering is idempotent, so doing it on every subsystem registration also covers
        // entering play mode with domain reload turned off.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void RegisterAtRuntime()
        {
            CodeLanguageRegistry.Register(Instance);
        }

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        private static void RegisterInEditor()
        {
            CodeLanguageRegistry.Register(Instance);
        }
#endif

        #endregion

        #region Constructors

        private PythonLanguage()
        {
        }

        #endregion
    }
}
