using System;
using System.Collections.Generic;

namespace Hitbox.Code
{
    /// <summary>
    /// The languages the editor knows about, and the place a document session is built.
    /// </summary>
    /// <remarks>
    /// Registration is explicit and idempotent. Nothing here scans assemblies, which keeps startup
    /// cheap in a player and keeps the set of languages predictable under code stripping. Because
    /// registering twice is harmless, a language can register on every subsystem registration and
    /// the registry needs no reset of its own when play mode is entered without a domain reload.
    /// <para>Main thread only.</para>
    /// </remarks>
    public static class CodeLanguageRegistry
    {
        #region Fields

        private static readonly Dictionary<string, ICodeLanguage> Languages =
            new Dictionary<string, ICodeLanguage>(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, ICodeLanguage> ByExtension =
            new Dictionary<string, ICodeLanguage>(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, List<ICodeServiceProvider>> Providers =
            new Dictionary<string, List<ICodeServiceProvider>>(StringComparer.OrdinalIgnoreCase);

        #endregion

        #region Events

        /// <summary>Raised when a language or a service provider is added or removed.</summary>
        public static event Action Changed;

        #endregion

        #region Properties

        /// <summary>Every registered language, in no particular order.</summary>
        public static IReadOnlyCollection<ICodeLanguage> All => Languages.Values;

        #endregion

        #region Methods

        /// <summary>
        /// Adds a language, replacing any language already registered under the same id.
        /// </summary>
        public static void Register(ICodeLanguage language)
        {
            if (language == null) throw new ArgumentNullException(nameof(language));
            if (string.IsNullOrEmpty(language.Id)) throw new ArgumentException("A language needs an id.", nameof(language));

            if (Languages.TryGetValue(language.Id, out ICodeLanguage existing))
            {
                if (ReferenceEquals(existing, language)) return;

                RemoveExtensions(existing);
            }

            Languages[language.Id] = language;

            if (language.FileExtensions != null)
            {
                foreach (string extension in language.FileExtensions)
                {
                    string key = NormalizeExtension(extension);

                    if (key != null) ByExtension[key] = language;
                }
            }

            Changed?.Invoke();
        }

        /// <summary>Removes a language and the service providers added for it.</summary>
        /// <returns>False when no language had that id.</returns>
        public static bool Unregister(string languageId)
        {
            if (languageId == null || !Languages.TryGetValue(languageId, out ICodeLanguage existing)) return false;

            RemoveExtensions(existing);
            Languages.Remove(languageId);
            Providers.Remove(languageId);

            Changed?.Invoke();
            return true;
        }

        /// <summary>
        /// Adds services to a language from outside it.
        /// </summary>
        /// <remarks>
        /// The language does not have to be registered yet, so the order two assemblies happen to
        /// initialise in does not matter. Adding a provider of a type that is already present
        /// replaces the earlier one.
        /// </remarks>
        public static void AddServiceProvider(string languageId, ICodeServiceProvider provider)
        {
            if (string.IsNullOrEmpty(languageId)) throw new ArgumentException("A language id is required.", nameof(languageId));
            if (provider == null) throw new ArgumentNullException(nameof(provider));

            if (!Providers.TryGetValue(languageId, out List<ICodeServiceProvider> list))
            {
                list = new List<ICodeServiceProvider>();
                Providers[languageId] = list;
            }

            Type type = provider.GetType();

            for (var i = 0; i < list.Count; i++)
            {
                if (list[i].GetType() != type) continue;
                if (ReferenceEquals(list[i], provider)) return;

                list[i] = provider;
                Changed?.Invoke();
                return;
            }

            list.Add(provider);
            Changed?.Invoke();
        }

        /// <summary>The language registered under an id, or null.</summary>
        public static ICodeLanguage Find(string languageId)
        {
            if (string.IsNullOrEmpty(languageId)) return null;

            return Languages.TryGetValue(languageId, out ICodeLanguage language) ? language : null;
        }

        /// <summary>
        /// The language that claims a file extension, or null. The dot is optional and case is ignored.
        /// </summary>
        public static ICodeLanguage FromExtension(string extension)
        {
            string key = NormalizeExtension(extension);

            if (key == null) return null;

            return ByExtension.TryGetValue(key, out ICodeLanguage language) ? language : null;
        }

        /// <summary>The language for a file name or path, going by its extension, or null.</summary>
        public static ICodeLanguage FromPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;

            int dot = path.LastIndexOf('.');
            int slash = Math.Max(path.LastIndexOf('/'), path.LastIndexOf('\\'));

            return dot > slash ? FromExtension(path.Substring(dot)) : null;
        }

        /// <summary>
        /// Builds the services for one document.
        /// </summary>
        /// <param name="languageId">Language to build for. An unknown or null id gives a session
        /// with no services, which the editor shows as plain text.</param>
        /// <param name="context">The document and where it lives.</param>
        /// <returns>A session to dispose when the document is closed or changes language.</returns>
        public static ICodeLanguageSession CreateSession(string languageId, CodeSessionContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));

            ICodeLanguage language = Find(languageId);
            var session = new CodeLanguageSession(language);

            if (language == null) return session;

            language.Contribute(context, session);

            if (Providers.TryGetValue(language.Id, out List<ICodeServiceProvider> list))
            {
                for (var i = 0; i < list.Count; i++)
                {
                    list[i].Contribute(context, session);
                }
            }

            return session;
        }

        private static void RemoveExtensions(ICodeLanguage language)
        {
            if (language.FileExtensions == null) return;

            foreach (string extension in language.FileExtensions)
            {
                string key = NormalizeExtension(extension);

                if (key != null && ByExtension.TryGetValue(key, out ICodeLanguage owner) && ReferenceEquals(owner, language))
                {
                    ByExtension.Remove(key);
                }
            }
        }

        private static string NormalizeExtension(string extension)
        {
            if (string.IsNullOrWhiteSpace(extension)) return null;

            extension = extension.Trim();
            return extension[0] == '.' ? extension : "." + extension;
        }

        #endregion
    }

    /// <summary>
    /// The services built for one document, sorted by priority within each type.
    /// </summary>
    internal sealed class CodeLanguageSession : ICodeLanguageSession, ICodeServiceCollection
    {
        #region Fields

        private readonly Dictionary<Type, object> _lists = new Dictionary<Type, object>();
        private readonly List<IDisposable> _disposables = new List<IDisposable>();

        private bool _disposed;

        #endregion

        #region Properties

        public ICodeLanguage Language { get; }

        #endregion

        #region Methods

        public void Add<T>(T service, int priority = 0) where T : class
        {
            if (service == null) throw new ArgumentNullException(nameof(service));

            if (!_lists.TryGetValue(typeof(T), out object boxed))
            {
                boxed = new ServiceList<T>();
                _lists[typeof(T)] = boxed;
            }

            ((ServiceList<T>)boxed).Add(service, priority);

            if (service is IDisposable disposable && !_disposables.Contains(disposable))
            {
                _disposables.Add(disposable);
            }
        }

        public int Remove<T>(Predicate<T> match) where T : class
        {
            if (match == null) throw new ArgumentNullException(nameof(match));
            if (!_lists.TryGetValue(typeof(T), out object boxed)) return 0;

            var removed = new List<T>();

            ((ServiceList<T>)boxed).Remove(match, removed);

            foreach (T service in removed)
            {
                // The same object may still be registered under another type.
                if (!(service is IDisposable disposable) || IsRegistered(service)) continue;

                _disposables.Remove(disposable);
                disposable.Dispose();
            }

            return removed.Count;
        }

        public T GetService<T>() where T : class
        {
            IReadOnlyList<T> services = GetServices<T>();
            return services.Count > 0 ? services[0] : null;
        }

        public IReadOnlyList<T> GetServices<T>() where T : class
        {
            if (_lists.TryGetValue(typeof(T), out object boxed)) return ((ServiceList<T>)boxed).Items;

            return Array.Empty<T>();
        }

        private bool IsRegistered(object service)
        {
            foreach (object boxed in _lists.Values)
            {
                if (((IServiceList)boxed).Contains(service)) return true;
            }

            return false;
        }

        public void Dispose()
        {
            if (_disposed) return;

            _disposed = true;

            for (int i = _disposables.Count - 1; i >= 0; i--)
            {
                _disposables[i].Dispose();
            }

            _disposables.Clear();
            _lists.Clear();
        }

        #endregion

        #region Constructors

        public CodeLanguageSession(ICodeLanguage language)
        {
            Language = language;
        }

        #endregion

        #region Types

        private interface IServiceList
        {
            bool Contains(object service);
        }

        private sealed class ServiceList<T> : IServiceList where T : class
        {
            public readonly List<T> Items = new List<T>();

            private readonly List<int> _priorities = new List<int>();

            public bool Contains(object service)
            {
                return service is T typed && Items.Contains(typed);
            }

            public void Remove(Predicate<T> match, List<T> removed)
            {
                for (int i = Items.Count - 1; i >= 0; i--)
                {
                    if (!match(Items[i])) continue;

                    removed.Add(Items[i]);
                    Items.RemoveAt(i);
                    _priorities.RemoveAt(i);
                }
            }

            public void Add(T service, int priority)
            {
                var index = 0;

                // Equal priorities keep the order they were added in.
                while (index < _priorities.Count && _priorities[index] >= priority) index++;

                Items.Insert(index, service);
                _priorities.Insert(index, priority);
            }
        }

        #endregion
    }
}
