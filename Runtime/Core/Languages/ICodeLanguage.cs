using System;
using System.Collections.Generic;

namespace Hitbox.Code
{
    /// <summary>
    /// A language the editor can work with.
    /// </summary>
    /// <remarks>
    /// A language is little more than a name, the file extensions it claims, and a hand in building
    /// the services for one open document. The only service the editor insists on is an
    /// <see cref="ILineTokenizer"/>; diagnostics, indentation, completion and execution are each
    /// optional, and the editor simply does less when one is missing.
    /// <para>
    /// Register an instance with <see cref="CodeLanguageRegistry.Register"/> from a method marked
    /// <c>[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]</c>, and
    /// in the Editor from one marked <c>[InitializeOnLoadMethod]</c> as well.
    /// </para>
    /// </remarks>
    public interface ICodeLanguage : ICodeServiceProvider
    {
        /// <summary>Short stable identifier, such as <c>"python"</c>. Compared without regard to case.</summary>
        string Id { get; }

        /// <summary>Name to show to people, such as <c>"Python"</c>.</summary>
        string DisplayName { get; }

        /// <summary>File extensions this language claims, each with its dot, such as <c>".py"</c>.</summary>
        IReadOnlyList<string> FileExtensions { get; }

        /// <summary>The handful of facts the editor needs that are not worth a service.</summary>
        LanguageConfiguration Configuration { get; }
    }

    /// <summary>
    /// Something that adds services to a document session.
    /// </summary>
    /// <remarks>
    /// A language is one of these, and so is any optional add-on registered through
    /// <see cref="CodeLanguageRegistry.AddServiceProvider"/>. That second route is how an assembly
    /// that may or may not be present (an interpreter binding, a compiler front end) extends a
    /// language without the language's own assembly knowing it exists.
    /// </remarks>
    public interface ICodeServiceProvider
    {
        /// <summary>
        /// Adds this provider's services for one document.
        /// </summary>
        /// <param name="context">The document being opened and where it lives.</param>
        /// <param name="services">Collection to add services to.</param>
        void Contribute(CodeSessionContext context, ICodeServiceCollection services);
    }

    /// <summary>
    /// Receives the services for one document session.
    /// </summary>
    public interface ICodeServiceCollection
    {
        /// <summary>
        /// Adds a service under the type <typeparamref name="T"/>.
        /// </summary>
        /// <param name="service">The service. Disposed with the session when it is disposable.</param>
        /// <param name="priority">
        /// Higher wins where the editor wants a single service of a type, such as the tokenizer or
        /// the indenter. Where it uses all of them, such as diagnostics, higher runs first.
        /// </param>
        void Add<T>(T service, int priority = 0) where T : class;

        /// <summary>
        /// Removes the services of type <typeparamref name="T"/> that <paramref name="match"/>
        /// picks. For an add-on that does a job better than what the language contributed,
        /// such as a compiler replacing the checks made from tokens alone. The language
        /// contributes first, so its services are there to remove.
        /// </summary>
        /// <returns>How many were removed. A removed service that is disposable is disposed.</returns>
        int Remove<T>(Predicate<T> match) where T : class;
    }

    /// <summary>
    /// The services that were built for one open document.
    /// </summary>
    public interface ICodeLanguageSession : IDisposable
    {
        /// <summary>The language the session was built for, or null for plain text.</summary>
        ICodeLanguage Language { get; }

        /// <summary>The highest-priority service of a type, or null when there is none.</summary>
        T GetService<T>() where T : class;

        /// <summary>Every service of a type, highest priority first. Empty when there is none.</summary>
        IReadOnlyList<T> GetServices<T>() where T : class;
    }

    /// <summary>
    /// What a provider is told about the document it is building services for.
    /// </summary>
    public sealed class CodeSessionContext
    {
        #region Properties

        /// <summary>The document being opened.</summary>
        public CodeDocument Document { get; }

        /// <summary>Where the document's text is stored, or null for text that lives only in memory.</summary>
        public ICodeDocumentSource Source { get; }

        /// <summary>
        /// True when the session is for an Editor panel rather than a panel in a running game.
        /// Providers use it to hold back anything that only makes sense while authoring.
        /// </summary>
        public bool IsEditor { get; }

        #endregion

        #region Constructors

        public CodeSessionContext(CodeDocument document, ICodeDocumentSource source = null, bool isEditor = false)
        {
            Document = document ?? throw new ArgumentNullException(nameof(document));
            Source = source;
            IsEditor = isEditor;
        }

        #endregion
    }

    /// <summary>
    /// A pair of characters that open and close something, such as <c>(</c> and <c>)</c>.
    /// </summary>
    public readonly struct BracketPair
    {
        #region Fields

        public readonly char Open;
        public readonly char Close;

        #endregion

        #region Constructors

        public BracketPair(char open, char close)
        {
            Open = open;
            Close = close;
        }

        #endregion
    }

    /// <summary>
    /// Simple facts about a language that the editor's own commands rely on.
    /// </summary>
    /// <remarks>
    /// These drive comment toggling, bracket matching and the default indent without the language
    /// having to implement a service for each. Every member has a sensible default, so a new
    /// language can start from <c>new LanguageConfiguration()</c> and fill in what it knows.
    /// </remarks>
    public sealed class LanguageConfiguration
    {
        #region Fields

        private static readonly BracketPair[] DefaultBrackets =
        {
            new BracketPair('(', ')'), new BracketPair('[', ']'), new BracketPair('{', '}')
        };

        #endregion

        #region Properties

        /// <summary>What starts a comment that runs to the end of the line, or null when there is none.</summary>
        public string LineComment { get; set; }

        /// <summary>Brackets to match and to balance. Round, square and curly by default.</summary>
        public IReadOnlyList<BracketPair> Brackets { get; set; } = DefaultBrackets;

        /// <summary>How the language is conventionally indented.</summary>
        public IndentOptions Indent { get; set; } = IndentOptions.Default;

        #endregion
    }
}
