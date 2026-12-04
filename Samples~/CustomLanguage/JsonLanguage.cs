using System.Collections.Generic;
using UnityEngine;

namespace Hitbox.Code.Samples
{
    /// <summary>
    /// JSON as a language for the code editor: the whole of what it takes to add one.
    /// </summary>
    /// <remarks>
    /// Once this is registered, an editor element with <c>LanguageId = "json"</c> colours and
    /// checks JSON, and in the Unity Editor a <c>.json</c> file gets an "Open in Code Editor"
    /// button at the top of its Inspector. Try it on the <c>Example.json</c> beside this file:
    /// delete a closing bracket or a quote and the mistake is underlined.
    /// </remarks>
    public sealed class JsonLanguage : ICodeLanguage
    {
        #region Fields

        public const string LanguageId = "json";

        public static readonly JsonLanguage Instance = new JsonLanguage();

        private static readonly string[] Extensions = { ".json" };

        // Shared by every session: a list of words has nothing that changes.
        private static readonly ICompletionProvider Literals = new WordListCompletionProvider(new[] { "true", "false", "null" }, CompletionKind.Keyword);

        #endregion

        #region Properties

        public string Id => LanguageId;

        public string DisplayName => "JSON";

        public IReadOnlyList<string> FileExtensions => Extensions;

        // JSON has no comments, so there is nothing for the comment command to use; the
        // brackets it should match are the default round, square and curly ones.
        public LanguageConfiguration Configuration { get; } = new LanguageConfiguration
        {
            Indent = new IndentOptions(false, 2, 2)
        };

        #endregion

        #region Methods

        public void Contribute(CodeSessionContext context, ICodeServiceCollection services)
        {
            // The only service the editor insists on.
            services.Add<ILineTokenizer>(JsonTokenizer.Instance);

            // Brackets that do not match, strings that are not closed and characters the
            // tokenizer marked as errors, found from the tokens alone. A new one for each
            // session: a pass keeps its working state in the instance.
            services.Add<IDiagnosticProvider>(new LexicalDiagnosticProvider(JsonTokenizer.Instance, Configuration));

            services.Add<ICompletionProvider>(Literals);
        }

        // Registering twice is harmless, so doing it here also covers entering Play mode
        // with domain reload turned off.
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
    }
}
