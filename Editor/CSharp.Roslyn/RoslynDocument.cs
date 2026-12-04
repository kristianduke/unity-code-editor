using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Hitbox.Code.Roslyn;

namespace Hitbox.Code.CSharp.Roslyn.Editor
{
    /// <summary>
    /// One script as the compiler sees it, shared by the services of one editor session.
    /// </summary>
    /// <remarks>
    /// The analysis services run on worker threads and are each handed a snapshot of the
    /// text. Before answering, the compiler's copy is brought up to that snapshot by applying
    /// just the part that differs, so a keystroke costs a small reparse rather than a whole
    /// one. Bringing the copy up to date and asking the question happen under one lock, so an
    /// answer is always about the snapshot it was asked for.
    /// <para>
    /// With the whole project in view, the project is built once on a worker thread when the
    /// first question is asked. Questions wait for it; a question that is cancelled while
    /// waiting does not cancel the build, so typing never starves it.
    /// </para>
    /// </remarks>
    internal sealed class RoslynDocument : IDisposable
    {
        #region Fields

        public const string SourceName = "C#";

        /// <summary>Text longer than this is not analysed.</summary>
        public const int MaxLength = 2000000;

        // Above the keywords and the names that merely appear in the text: these are known to exist.
        private const int CompletionPriority = 10;

        private readonly object _gate = new object();
        private readonly CSharpAnalysisSession _session;
        private readonly RoslynProject _project;
        private readonly CancellationTokenSource _lifetime = new CancellationTokenSource();
        private readonly List<RoslynDiagnostic> _diagnostics = new List<RoslynDiagnostic>();
        private readonly List<RoslynCompletion> _completions = new List<RoslynCompletion>();

        private string _text = string.Empty;
        private Task<bool> _build;
        private bool _disposed;

        #endregion

        #region Properties

        /// <summary>True when the whole project is in view, or will be once it is built.</summary>
        public bool WholeProject { get; }

        /// <summary>True once the project has been built.</summary>
        public bool IsProjectReady
        {
            get
            {
                Task<bool> build = _build;

                return build != null && build.Status == TaskStatus.RanToCompletion && build.Result;
            }
        }

        #endregion

        #region Methods

        /// <summary>The compiler's messages about the text in <paramref name="snapshot"/>.</summary>
        public void Analyze(DocumentSnapshot snapshot, List<CodeDiagnostic> output, CancellationToken cancellation)
        {
            if (snapshot.Length > MaxLength) return;

            bool semantic = WaitForProject(cancellation);

            if (cancellation.IsCancellationRequested) return;

            lock (_gate)
            {
                if (_disposed) return;

                Sync(snapshot.Text);

                _diagnostics.Clear();

                // Errors only: warnings depend on the analysers and suppressions Unity adds
                // to its own builds, so they are left to the compiler messages after a save.
                bool done = semantic && _session.GetSemanticDiagnostics(_diagnostics, RoslynSeverity.Error, cancellation);

                if (!done) _session.GetSyntaxDiagnostics(_diagnostics, cancellation);

                foreach (RoslynDiagnostic diagnostic in _diagnostics)
                {
                    output.Add(new CodeDiagnostic(Mark(snapshot.Text, diagnostic.Start, diagnostic.Length), ToSeverity(diagnostic.Severity), diagnostic.Message, diagnostic.Id, SourceName));
                }

                _diagnostics.Clear();
            }
        }

        /// <summary>The names the compiler knows that could be written at <paramref name="offset"/>.</summary>
        public void Complete(DocumentSnapshot snapshot, int offset, List<CompletionItem> output, CancellationToken cancellation)
        {
            if (!WholeProject || snapshot.Length > MaxLength) return;
            if (!WaitForProject(cancellation) || cancellation.IsCancellationRequested) return;

            lock (_gate)
            {
                if (_disposed) return;

                Sync(snapshot.Text);

                _completions.Clear();

                if (_session.GetCompletions(offset, _completions, cancellation))
                {
                    foreach (RoslynCompletion completion in _completions)
                    {
                        output.Add(new CompletionItem(completion.Label, ToKind(completion.Kind), completion.Detail, null, CompletionPriority));
                    }
                }

                _completions.Clear();
            }
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed) return;

                _disposed = true;
            }

            _lifetime.Cancel();
            _session.Dispose();
        }

        // Starts the build the first time it is needed and waits for it.
        private bool WaitForProject(CancellationToken cancellation)
        {
            if (!WholeProject) return false;

            Task<bool> build;

            lock (_gate)
            {
                if (_disposed) return false;

                _build ??= Task.Run(() => _session.SetCompilation(_project.AssemblyName, _project.References, _project.OtherSources, _project.AllowUnsafe, _lifetime.Token));
                build = _build;
            }

            try
            {
                build.Wait(cancellation);
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            catch (AggregateException)
            {
                // The build failed; the syntax is still worth checking.
                return false;
            }

            return build.Result;
        }

        // Called under the lock. Applies only the part of the text that changed.
        private void Sync(string text)
        {
            if (ReferenceEquals(text, _text) || string.Equals(text, _text, StringComparison.Ordinal)) return;

            int prefix = 0;
            int limit = Math.Min(text.Length, _text.Length);

            while (prefix < limit && text[prefix] == _text[prefix]) prefix++;

            int suffix = 0;

            limit -= prefix;

            while (suffix < limit && text[text.Length - 1 - suffix] == _text[_text.Length - 1 - suffix]) suffix++;

            _session.ApplyChange(prefix, _text.Length - prefix - suffix, text.Substring(prefix, text.Length - prefix - suffix));
            _text = text;
        }

        // A zero-width span, such as where a semicolon is missing, is marked on the last
        // character before it on the same line, which is where the eye looks for it.
        internal static TextSpan Mark(string text, int start, int length)
        {
            start = Math.Min(Math.Max(start, 0), text.Length);
            length = Math.Min(Math.Max(length, 0), text.Length - start);

            if (length > 0) return new TextSpan(start, length);

            int at = start;

            while (at > 0 && text[at - 1] != '\n' && char.IsWhiteSpace(text[at - 1])) at--;

            if (at > 0 && text[at - 1] != '\n') return new TextSpan(at - 1, 1);
            if (start < text.Length && text[start] != '\n') return new TextSpan(start, 1);

            return new TextSpan(start, 0);
        }

        private static DiagnosticSeverity ToSeverity(int severity)
        {
            switch (severity)
            {
                case RoslynSeverity.Error:
                    return DiagnosticSeverity.Error;

                case RoslynSeverity.Warning:
                    return DiagnosticSeverity.Warning;

                case RoslynSeverity.Info:
                    return DiagnosticSeverity.Info;

                default:
                    return DiagnosticSeverity.Hint;
            }
        }

        private static CompletionKind ToKind(int kind)
        {
            switch (kind)
            {
                case RoslynCompletionKind.Variable:
                    return CompletionKind.Variable;

                case RoslynCompletionKind.Method:
                    return CompletionKind.Function;

                case RoslynCompletionKind.Type:
                    return CompletionKind.Type;

                case RoslynCompletionKind.Namespace:
                    return CompletionKind.Module;

                default:
                    return CompletionKind.Property;
            }
        }

        #endregion

        #region Constructors

        /// <param name="project">What the script is compiled with.</param>
        /// <param name="wholeProject">Whether to build the project, for every compile error and for completion.</param>
        public RoslynDocument(RoslynProject project, bool wholeProject)
        {
            _project = project ?? throw new ArgumentNullException(nameof(project));
            _session = new CSharpAnalysisSession(project.LanguageVersion, project.Defines);

            WholeProject = wholeProject && project.CanBuild;
        }

        #endregion
    }
}
