using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;

namespace Hitbox.Code.CSharp.Editor
{
    /// <summary>
    /// One message from Unity's script compiler, kept in a form that survives a domain reload.
    /// </summary>
    [Serializable]
    internal sealed class CompilerMessageRecord
    {
        #region Fields

        /// <summary>The assembly whose compilation produced the message.</summary>
        public string Assembly;

        /// <summary>The GUID of the script the message is about.</summary>
        public string Guid;

        /// <summary>Line and column as the compiler counts them, from one.</summary>
        public int Line;
        public int Column;

        public DiagnosticSeverity Severity;

        /// <summary>The compiler's code, such as <c>CS1002</c>. May be empty.</summary>
        public string Code;

        public string Message;

        #endregion
    }

    /// <summary>
    /// Remembers what Unity's script compiler last said about each script.
    /// </summary>
    /// <remarks>
    /// The compiler reports once, when an assembly finishes compiling, and a successful
    /// compile is followed by a domain reload that would take the report with it. Warnings
    /// from a compile that succeeded would therefore never be seen. A
    /// <see cref="ScriptableSingleton{T}"/> is carried across the reload, so the messages are
    /// kept here and handed to each editor as it is rebuilt.
    /// </remarks>
    internal sealed class CompilerMessageStore : ScriptableSingleton<CompilerMessageStore>
    {
        #region Fields

        private const int MaxPerAssembly = 2000;

        [SerializeField] private List<CompilerMessageRecord> _records = new List<CompilerMessageRecord>();

        #endregion

        #region Events

        /// <summary>Raised with a script's GUID when the messages about it have changed.</summary>
        public event Action<string> Changed;

        #endregion

        #region Methods

        /// <summary>Collects the messages about one script.</summary>
        public void Get(string guid, List<CompilerMessageRecord> output)
        {
            output.Clear();

            if (string.IsNullOrEmpty(guid)) return;

            for (var i = 0; i < _records.Count; i++)
            {
                if (_records[i].Guid == guid) output.Add(_records[i]);
            }
        }

        /// <summary>
        /// Replaces everything known from one assembly's compilation with a new set of
        /// messages, and tells whoever is showing an affected script.
        /// </summary>
        public void Replace(string assembly, IReadOnlyList<CompilerMessageRecord> messages)
        {
            var affected = new HashSet<string>(StringComparer.Ordinal);

            for (int i = _records.Count - 1; i >= 0; i--)
            {
                if (_records[i].Assembly != assembly) continue;

                affected.Add(_records[i].Guid);
                _records.RemoveAt(i);
            }

            int count = Math.Min(messages.Count, MaxPerAssembly);

            for (var i = 0; i < count; i++)
            {
                CompilerMessageRecord record = messages[i];

                if (string.IsNullOrEmpty(record.Guid)) continue;

                record.Assembly = assembly;

                _records.Add(record);
                affected.Add(record.Guid);
            }

            if (Changed == null) return;

            foreach (string guid in affected) Changed.Invoke(guid);
        }

        /// <summary>
        /// Turns the compiler's own messages into records. Messages about files that are not
        /// assets of the project are left out; there is nothing to show them in.
        /// </summary>
        internal static List<CompilerMessageRecord> Convert(CompilerMessage[] messages)
        {
            var records = new List<CompilerMessageRecord>();

            if (messages == null) return records;

            for (var i = 0; i < messages.Length; i++)
            {
                CompilerMessage message = messages[i];

                if (string.IsNullOrEmpty(message.file)) continue;

                string guid = AssetDatabase.AssetPathToGUID(NormalizePath(message.file));

                if (string.IsNullOrEmpty(guid)) continue;

                SplitMessage(message.message, out string code, out string text);

                records.Add(new CompilerMessageRecord
                {
                    Guid = guid,
                    Line = message.line,
                    Column = message.column,
                    Severity = ToSeverity(message.type),
                    Code = code,
                    Message = text
                });
            }

            return records;
        }

        internal static string NormalizePath(string path)
        {
            path = path.Replace('\\', '/');

            return path.StartsWith("./", StringComparison.Ordinal) ? path.Substring(2) : path;
        }

        /// <summary>
        /// Takes the code and the sentence out of a compiler message, which arrives as one
        /// string in the form <c>Assets/A.cs(8,20): error CS1002: ; expected</c>.
        /// </summary>
        internal static void SplitMessage(string message, out string code, out string text)
        {
            code = string.Empty;
            text = message ?? string.Empty;

            int location = text.IndexOf("): ", StringComparison.Ordinal);

            if (location < 0) return;

            string rest = text.Substring(location + 3);
            int space = rest.IndexOf(' ');
            int colon = rest.IndexOf(": ", StringComparison.Ordinal);

            // "error CS1002: ; expected": the word before the code is the severity.
            if (space < 0 || colon < space) return;

            code = rest.Substring(space + 1, colon - space - 1).Trim();
            text = rest.Substring(colon + 2).Trim();
        }

        private static DiagnosticSeverity ToSeverity(CompilerMessageType type)
        {
            switch (type)
            {
                case CompilerMessageType.Error: return DiagnosticSeverity.Error;
                case CompilerMessageType.Warning: return DiagnosticSeverity.Warning;
                default: return DiagnosticSeverity.Info;
            }
        }

        private void OnEnable()
        {
            CompilationPipeline.assemblyCompilationFinished += OnAssemblyCompiled;
        }

        private void OnDisable()
        {
            CompilationPipeline.assemblyCompilationFinished -= OnAssemblyCompiled;
        }

        private void OnAssemblyCompiled(string assembly, CompilerMessage[] messages)
        {
            Replace(assembly, Convert(messages));
        }

        // The store only listens once it exists, and nothing else would create it before the
        // first compile.
        [InitializeOnLoadMethod]
        private static void Start()
        {
            _ = instance;
        }

        #endregion
    }

    /// <summary>
    /// Shows a script the errors and warnings Unity's own compiler found in it the last time
    /// the project compiled.
    /// </summary>
    /// <remarks>
    /// These are the real thing: the same messages as the Console, placed in the text. They
    /// arrive only after a save, and they are in terms of the file as it was saved, so marks
    /// drift if the text is edited further; the editor moves them with the edits as best it
    /// can until the next compile replaces them.
    /// <para>
    /// The compiler gives a position, not a range, so the mark covers the word at that
    /// position.
    /// </para>
    /// </remarks>
    internal sealed class UnityCompilerDiagnostics : IDiagnosticPublisher, IDisposable
    {
        #region Fields

        public const string SourceName = "compiler";

        private static readonly List<CompilerMessageRecord> Scratch = new List<CompilerMessageRecord>();

        private readonly CodeDocument _document;
        private readonly string _guid;

        private Action<string, IReadOnlyList<CodeDiagnostic>> _published;
        private bool _disposed;

        #endregion

        #region Events

        /// <summary>
        /// Raised when the compiler's messages about this script change. A new subscriber is
        /// told at once what is already known, since the compile that produced it may be long
        /// over.
        /// </summary>
        public event Action<string, IReadOnlyList<CodeDiagnostic>> Published
        {
            add
            {
                _published += value;

                if (value == null || _disposed) return;

                List<CodeDiagnostic> current = Build();

                if (current.Count > 0) value(_guid, current);
            }
            remove => _published -= value;
        }

        #endregion

        #region Methods

        public void Dispose()
        {
            if (_disposed) return;

            _disposed = true;
            _published = null;

            CompilerMessageStore.instance.Changed -= OnStoreChanged;
        }

        private void OnStoreChanged(string guid)
        {
            if (_disposed || guid != _guid) return;

            _published?.Invoke(_guid, Build());
        }

        private List<CodeDiagnostic> Build()
        {
            var diagnostics = new List<CodeDiagnostic>();

            CompilerMessageStore.instance.Get(_guid, Scratch);

            for (var i = 0; i < Scratch.Count; i++)
            {
                CompilerMessageRecord record = Scratch[i];

                diagnostics.Add(new CodeDiagnostic(Locate(_document, record.Line, record.Column), record.Severity, record.Message, record.Code, SourceName));
            }

            Scratch.Clear();

            return diagnostics;
        }

        /// <summary>
        /// The characters to mark for a compiler position: the identifier or number that
        /// starts there, or the single character if it is anything else.
        /// </summary>
        internal static TextSpan Locate(CodeDocument document, int line, int column)
        {
            int lineIndex = Mathf.Clamp(line - 1, 0, document.LineCount - 1);
            TextSpan lineSpan = document.GetLineSpan(lineIndex);
            string text = document.GetText(lineSpan);
            int start = Mathf.Clamp(column - 1, 0, text.Length);

            // A position at the end of a line, as for a missing semicolon, marks the last
            // thing on the line instead of nothing.
            while (start > 0 && (start >= text.Length || char.IsWhiteSpace(text[start]))) start--;

            // Nothing before it either: the position was in the indentation.
            while (start < text.Length && char.IsWhiteSpace(text[start])) start++;

            int end = start;

            if (start < text.Length && IsWordCharacter(text[start]))
            {
                while (start > 0 && IsWordCharacter(text[start - 1])) start--;
                while (end < text.Length && IsWordCharacter(text[end])) end++;
            }
            else if (start < text.Length)
            {
                end = start + 1;
            }

            return new TextSpan(lineSpan.Start + start, end - start);
        }

        private static bool IsWordCharacter(char c)
        {
            return char.IsLetterOrDigit(c) || c == '_';
        }

        #endregion

        #region Constructors

        /// <param name="document">The text the marks are placed in.</param>
        /// <param name="guid">The GUID of the script the document was loaded from.</param>
        public UnityCompilerDiagnostics(CodeDocument document, string guid)
        {
            _document = document ?? throw new ArgumentNullException(nameof(document));
            _guid = guid ?? throw new ArgumentNullException(nameof(guid));

            CompilerMessageStore.instance.Changed += OnStoreChanged;
        }

        #endregion
    }

    /// <summary>
    /// Adds the Editor-only parts of C# support to the language the runtime assembly
    /// registers.
    /// </summary>
    internal sealed class CSharpEditorServices : ICodeServiceProvider
    {
        #region Methods

        public void Contribute(CodeSessionContext context, ICodeServiceCollection services)
        {
            // Compiler messages are about scripts in the project; a C# snippet in a string
            // field or a runtime panel was never compiled by Unity.
            if (!context.IsEditor || !(context.Source is Hitbox.Code.Editor.AssetFileSource asset)) return;

            services.Add<IDiagnosticPublisher>(new UnityCompilerDiagnostics(context.Document, asset.Guid));
        }

        [InitializeOnLoadMethod]
        private static void Register()
        {
            CodeLanguageRegistry.AddServiceProvider(CSharpLanguage.LanguageId, new CSharpEditorServices());
        }

        #endregion
    }
}
