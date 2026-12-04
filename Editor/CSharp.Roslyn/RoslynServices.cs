using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Hitbox.Code.Editor;
using UnityEditor;
using UnityEngine;

namespace Hitbox.Code.CSharp.Roslyn.Editor
{
    /// <summary>
    /// Adds the compiler's checks, and with the whole project in view its completion, to C#
    /// scripts opened in the Unity Editor.
    /// </summary>
    /// <remarks>
    /// Only for script assets: a C# snippet in a string field or a runtime panel is not a
    /// whole file, and the compiler would find fault with it for that alone. The compiler's
    /// syntax checks replace the language's own checks made from tokens, which find a subset
    /// of the same mistakes with less exact messages.
    /// </remarks>
    internal sealed class RoslynServices : ICodeServiceProvider
    {
        #region Fields

        private static bool _failed;

        #endregion

        #region Methods

        public void Contribute(CodeSessionContext context, ICodeServiceCollection services)
        {
            if (_failed || !context.IsEditor || !(context.Source is AssetFileSource asset)) return;

            RoslynSettings settings = RoslynSettings.instance;

            if (!settings.Enabled) return;

            RoslynDocument document;

            try
            {
                document = new RoslynDocument(RoslynProject.Find(asset.AssetPath), settings.WholeProject);
            }
            catch (Exception exception) when (exception is TypeLoadException || exception is FileNotFoundException || exception is BadImageFormatException || exception is MissingMethodException)
            {
                // The compiler could not be loaded. The checks made from tokens stay, and this
                // is said once rather than for every script opened.
                _failed = true;
                Debug.LogWarning("Hitbox Code: C# is checked without the compiler, which could not be loaded. " + exception.Message);
                return;
            }

            services.Remove<IDiagnosticProvider>(provider => provider is LexicalDiagnosticProvider);
            services.Add<IDiagnosticProvider>(new RoslynDiagnosticProvider(document));

            if (document.WholeProject)
            {
                // The compiler knows every name in scope; the words in the file add only noise.
                services.Remove<ICompletionProvider>(provider => provider is DocumentWordCompletionProvider);
                services.Add<ICompletionProvider>(new RoslynCompletionProvider(document));
            }

            // Disposed with the session.
            services.Add(document);
        }

        [InitializeOnLoadMethod]
        private static void Register()
        {
            CodeLanguageRegistry.AddServiceProvider(CSharpLanguage.LanguageId, new RoslynServices());

            RoslynSettings.Changed -= OnSettingsChanged;
            RoslynSettings.Changed += OnSettingsChanged;
        }

        // A new provider in place of the old one tells every open editor to build its
        // services again, with the new settings.
        private static void OnSettingsChanged()
        {
            CodeLanguageRegistry.AddServiceProvider(CSharpLanguage.LanguageId, new RoslynServices());
        }

        #endregion
    }

    /// <summary>The compiler's messages, as diagnostics.</summary>
    internal sealed class RoslynDiagnosticProvider : IDiagnosticProvider
    {
        #region Fields

        private readonly RoslynDocument _document;

        #endregion

        #region Properties

        public AnalysisThread Thread => AnalysisThread.Background;

        public int DebounceMs => 250;

        #endregion

        #region Methods

        public void Analyze(DocumentSnapshot snapshot, List<CodeDiagnostic> output, CancellationToken cancellation)
        {
            _document.Analyze(snapshot, output, cancellation);
        }

        #endregion

        #region Constructors

        public RoslynDiagnosticProvider(RoslynDocument document)
        {
            _document = document;
        }

        #endregion
    }

    /// <summary>The names the compiler knows, as completions.</summary>
    internal sealed class RoslynCompletionProvider : ICompletionProvider
    {
        #region Fields

        private readonly RoslynDocument _document;

        #endregion

        #region Properties

        public AnalysisThread Thread => AnalysisThread.Background;

        #endregion

        #region Methods

        public bool IsTrigger(char typed)
        {
            return typed == '.';
        }

        public void GetCompletions(DocumentSnapshot snapshot, int offset, List<CompletionItem> output, CancellationToken cancellation)
        {
            _document.Complete(snapshot, offset, output, cancellation);
        }

        #endregion

        #region Constructors

        public RoslynCompletionProvider(RoslynDocument document)
        {
            _document = document;
        }

        #endregion
    }
}
