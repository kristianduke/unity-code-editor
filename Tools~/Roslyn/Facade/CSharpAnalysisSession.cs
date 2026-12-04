using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace Hitbox.Code.Roslyn
{
    /// <summary>
    /// One C# document being edited, and optionally the project it belongs to.
    /// </summary>
    /// <remarks>
    /// Without a project this knows only syntax: what the text says, not what its names refer
    /// to. <see cref="SetCompilation"/> adds the rest of the project's source files and its
    /// references, after which the errors a compiler would report and the members of a type
    /// are available too.
    /// <para>
    /// Every method may be called from any thread. The state is a syntax tree and a
    /// compilation, both immutable, so a query takes the current ones under a lock and then
    /// works without it; an edit made meanwhile does not disturb a query in progress.
    /// </para>
    /// <para>
    /// The public surface uses only plain types so that nothing of Roslyn's leaks out of the
    /// DLL this is merged into.
    /// </para>
    /// </remarks>
    public sealed class CSharpAnalysisSession : IDisposable
    {
        #region Fields

        private const string DocumentPath = "<editor>.cs";

        private readonly object _gate = new object();

        private CSharpParseOptions _options;
        private SyntaxTree _tree;
        private CSharpCompilation _compilation;
        private int _compilationRequest;
        private bool _disposed;

        #endregion

        #region Properties

        /// <summary>The language version the text is parsed with, such as <c>"9.0"</c>.</summary>
        public string LanguageVersion
        {
            get
            {
                lock (_gate) return _options.LanguageVersion.ToDisplayString();
            }
        }

        /// <summary>True once <see cref="SetCompilation"/> has finished and until it is cleared.</summary>
        public bool HasCompilation
        {
            get
            {
                lock (_gate) return _compilation != null;
            }
        }

        /// <summary>Length of the text as the session has it.</summary>
        public int Length
        {
            get
            {
                lock (_gate) return _tree.Length;
            }
        }

        #endregion

        #region Methods

        /// <summary>Forgets every reference read by any session, so that the next project reads them again.</summary>
        public static void ClearReferenceCache()
        {
            ReferenceCache.Clear();
        }

        /// <summary>
        /// Changes the language version and the defined symbols. The text is parsed again and
        /// the project, if any, is dropped: its other files were parsed with the old symbols.
        /// </summary>
        public void SetOptions(string languageVersion, string[] preprocessorSymbols)
        {
            lock (_gate)
            {
                _options = CreateOptions(languageVersion, preprocessorSymbols);
                _compilationRequest++;
                _compilation = null;
                _tree = CSharpSyntaxTree.ParseText(_tree.GetText(), _options, DocumentPath);
            }
        }

        /// <summary>Replaces the whole text.</summary>
        public void SetText(string text)
        {
            SyntaxTree tree = CSharpSyntaxTree.ParseText(SourceText.From(text ?? string.Empty), CurrentOptions(), DocumentPath);

            lock (_gate) Replace(tree);
        }

        /// <summary>
        /// Replaces <paramref name="oldLength"/> characters at <paramref name="start"/> with
        /// <paramref name="newText"/>. Only the part of the tree the change touches is parsed
        /// again, which is what makes this cheaper than <see cref="SetText"/>.
        /// </summary>
        public void ApplyChange(int start, int oldLength, string newText)
        {
            lock (_gate)
            {
                SourceText before = _tree.GetText();

                if (start < 0 || oldLength < 0 || start + oldLength > before.Length)
                {
                    throw new ArgumentOutOfRangeException(nameof(start), "The change is outside the text.");
                }

                SourceText after = before.WithChanges(new TextChange(new TextSpan(start, oldLength), newText ?? string.Empty));

                Replace(_tree.WithChangedText(after));
            }
        }

        /// <summary>The text as the session has it.</summary>
        public string GetText()
        {
            lock (_gate) return _tree.GetText().ToString();
        }

        /// <summary>The mistakes in the text itself: what fails to parse.</summary>
        public void GetSyntaxDiagnostics(List<RoslynDiagnostic> output, CancellationToken cancellation)
        {
            if (output == null) throw new ArgumentNullException(nameof(output));

            SyntaxTree tree;

            lock (_gate) tree = _tree;

            foreach (Diagnostic diagnostic in tree.GetDiagnostics(cancellation)) Add(output, diagnostic, tree, RoslynSeverity.Warning);
        }

        /// <summary>
        /// Everything a compiler would report about the text, its syntax included, as far as
        /// the project set with <see cref="SetCompilation"/> allows.
        /// </summary>
        /// <param name="output">Receives the diagnostics.</param>
        /// <param name="minimumSeverity">The least serious kind to report, a <see cref="RoslynSeverity"/> value.</param>
        /// <param name="cancellation">Stops the work early.</param>
        /// <returns>False, with nothing added, when there is no project yet.</returns>
        public bool GetSemanticDiagnostics(List<RoslynDiagnostic> output, int minimumSeverity, CancellationToken cancellation)
        {
            if (output == null) throw new ArgumentNullException(nameof(output));

            SyntaxTree tree;
            CSharpCompilation compilation;

            lock (_gate)
            {
                tree = _tree;
                compilation = _compilation;
            }

            if (compilation == null) return false;

            SemanticModel model = compilation.GetSemanticModel(tree);

            foreach (Diagnostic diagnostic in model.GetDiagnostics(null, cancellation)) Add(output, diagnostic, tree, minimumSeverity);

            return true;
        }

        /// <summary>
        /// Builds the project the document belongs to. Slow: every other source file is read
        /// and parsed and every reference loaded, so call it from a worker thread.
        /// </summary>
        /// <param name="assemblyName">Name of the assembly being built, which decides what is internal to it.</param>
        /// <param name="referencePaths">Paths of the assemblies it references, framework included.</param>
        /// <param name="otherSourcePaths">Its other source files. Must not include the document itself.</param>
        /// <param name="allowUnsafe">Whether <c>unsafe</c> code is allowed.</param>
        /// <param name="cancellation">Stops the work; the previous project, if any, is kept.</param>
        /// <returns>False when the work was cancelled or overtaken by a later call.</returns>
        public bool SetCompilation(string assemblyName, string[] referencePaths, string[] otherSourcePaths, bool allowUnsafe, CancellationToken cancellation)
        {
            CSharpParseOptions options;
            int request;

            lock (_gate)
            {
                options = _options;
                request = ++_compilationRequest;
            }

            var references = new List<MetadataReference>();

            foreach (string path in referencePaths ?? Array.Empty<string>())
            {
                if (cancellation.IsCancellationRequested) return false;

                MetadataReference reference = ReferenceCache.Get(path);

                if (reference != null) references.Add(reference);
            }

            var trees = new List<SyntaxTree>();

            foreach (string path in otherSourcePaths ?? Array.Empty<string>())
            {
                if (cancellation.IsCancellationRequested) return false;
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) continue;

                SourceText text;

                try
                {
                    using (FileStream stream = File.OpenRead(path)) text = SourceText.From(stream);
                }
                catch (IOException)
                {
                    continue;
                }
                catch (UnauthorizedAccessException)
                {
                    continue;
                }

                trees.Add(CSharpSyntaxTree.ParseText(text, options, path, cancellation));
            }

            var compilationOptions = new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                allowUnsafe: allowUnsafe,
                nullableContextOptions: NullableContextOptions.Disable);

            CSharpCompilation built = CSharpCompilation.Create(string.IsNullOrEmpty(assemblyName) ? "Analysis" : assemblyName, trees, references, compilationOptions);

            lock (_gate)
            {
                if (_disposed || request != _compilationRequest || !ReferenceEquals(options, _options)) return false;

                _compilation = built.AddSyntaxTrees(_tree);
            }

            return true;
        }

        /// <summary>Drops the project. The session knows only syntax again.</summary>
        public void ClearCompilation()
        {
            lock (_gate)
            {
                _compilationRequest++;
                _compilation = null;
            }
        }

        /// <summary>
        /// Colours part of the text. With a project, names are coloured by what they refer to;
        /// without one, by where they stand.
        /// </summary>
        public void Classify(int start, int length, List<RoslynSpan> output, CancellationToken cancellation)
        {
            if (output == null) throw new ArgumentNullException(nameof(output));

            SyntaxTree tree;
            CSharpCompilation compilation;

            lock (_gate)
            {
                tree = _tree;
                compilation = _compilation;
            }

            Classifier.Classify(tree, compilation?.GetSemanticModel(tree), start, length, output, cancellation);
        }

        /// <summary>
        /// The names that could be written at <paramref name="offset"/>: after a dot, the members
        /// of what is before it; elsewhere, everything in scope. Needs a project.
        /// </summary>
        /// <returns>False, with nothing added, when there is no project or nothing to complete there.</returns>
        public bool GetCompletions(int offset, List<RoslynCompletion> output, CancellationToken cancellation)
        {
            if (output == null) throw new ArgumentNullException(nameof(output));

            SyntaxTree tree;
            CSharpCompilation compilation;

            lock (_gate)
            {
                tree = _tree;
                compilation = _compilation;
            }

            if (compilation == null) return false;

            return Completer.Complete(tree, compilation.GetSemanticModel(tree), offset, output, cancellation);
        }

        public void Dispose()
        {
            lock (_gate)
            {
                _disposed = true;
                _compilationRequest++;
                _compilation = null;
            }
        }

        private static CSharpParseOptions CreateOptions(string languageVersion, string[] preprocessorSymbols)
        {
            LanguageVersion version = Microsoft.CodeAnalysis.CSharp.LanguageVersion.CSharp9;

            if (!string.IsNullOrEmpty(languageVersion) && LanguageVersionFacts.TryParse(languageVersion, out LanguageVersion parsed)) version = parsed;

            return new CSharpParseOptions(version, DocumentationMode.None, SourceCodeKind.Regular, preprocessorSymbols ?? Array.Empty<string>());
        }

        private static void Add(List<RoslynDiagnostic> output, Diagnostic diagnostic, SyntaxTree tree, int minimumSeverity)
        {
            if ((int)diagnostic.Severity < minimumSeverity) return;
            if (!diagnostic.Location.IsInSource || diagnostic.Location.SourceTree != tree) return;

            TextSpan span = diagnostic.Location.SourceSpan;

            output.Add(new RoslynDiagnostic
            {
                Start = span.Start,
                Length = span.Length,
                Severity = (int)diagnostic.Severity,
                Id = diagnostic.Id,
                Message = diagnostic.GetMessage()
            });
        }

        private CSharpParseOptions CurrentOptions()
        {
            lock (_gate) return _options;
        }

        // Called under the lock. The project holds the document's tree too, so it is swapped there as well.
        private void Replace(SyntaxTree tree)
        {
            if (_compilation != null) _compilation = _compilation.ReplaceSyntaxTree(_tree, tree);

            _tree = tree;
        }

        #endregion

        #region Constructors

        /// <param name="languageVersion">Such as <c>"9.0"</c>, as Unity's compiler options give it. Null for C# 9.</param>
        /// <param name="preprocessorSymbols">The symbols defined, such as <c>UNITY_EDITOR</c>.</param>
        public CSharpAnalysisSession(string languageVersion, string[] preprocessorSymbols)
        {
            _options = CreateOptions(languageVersion, preprocessorSymbols);
            _tree = CSharpSyntaxTree.ParseText(SourceText.From(string.Empty), _options, DocumentPath);
        }

        #endregion
    }
}
