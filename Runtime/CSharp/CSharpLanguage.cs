using System.Collections.Generic;
using UnityEngine;

namespace Hitbox.Code.CSharp
{
    /// <summary>
    /// C#, as far as it can be supported from text alone: colouring and brace-based indentation.
    /// </summary>
    /// <remarks>
    /// Nothing here needs a compiler, so it works in a player. In the Editor, further assemblies
    /// add to this same language: diagnostics from Unity's own compiler after a save, and live
    /// analysis where the bundled compiler front end is present.
    /// </remarks>
    public sealed class CSharpLanguage : ICodeLanguage
    {
        #region Fields

        /// <summary>The id C# is registered under.</summary>
        public const string LanguageId = "csharp";

        /// <summary>The one instance, as registered.</summary>
        public static readonly CSharpLanguage Instance = new CSharpLanguage();

        private static readonly string[] Extensions = { ".cs" };

        private static readonly ICompletionProvider KeywordCompletions = new WordListCompletionProvider(CSharpTokenizer.Keywords.Words, CompletionKind.Keyword);

        #endregion

        #region Properties

        public string Id => LanguageId;

        public string DisplayName => "C#";

        public IReadOnlyList<string> FileExtensions => Extensions;

        public LanguageConfiguration Configuration { get; } = new LanguageConfiguration
        {
            LineComment = "//",
            Indent = new IndentOptions(false, 4, 4)
        };

        #endregion

        #region Methods

        public void Contribute(CodeSessionContext context, ICodeServiceCollection services)
        {
            services.Add<ILineTokenizer>(CSharpTokenizer.Instance);
            services.Add<IIndentationService>(CSharpIndentation.Instance);

            // One for each session: a pass keeps its working state in the instance.
            services.Add<IDiagnosticProvider>(new CSharpLexicalDiagnostics());

            // One for each session, like the diagnostics: it keeps its working lists.
            services.Add<IFoldingProvider>(new BracketFoldingProvider());

            services.Add<ICompletionProvider>(KeywordCompletions);
            services.Add<ICompletionProvider>(new DocumentWordCompletionProvider());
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

        private CSharpLanguage()
        {
        }

        #endregion
    }
}
