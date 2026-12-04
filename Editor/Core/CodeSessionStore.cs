using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Hitbox.Code.Editor
{
    /// <summary>
    /// What is remembered about one document between the times it is shown.
    /// </summary>
    [Serializable]
    internal sealed class CodeSessionState
    {
        #region Fields

        /// <summary>The document's <see cref="ICodeDocumentSource.PersistentKey"/>.</summary>
        public string Key;

        /// <summary>True when <see cref="Text"/> holds edits that were never saved.</summary>
        public bool Dirty;

        /// <summary>The unsaved text. Null when there is none.</summary>
        public string Text;

        /// <summary>The hash of the stored text that the unsaved edits were made on top of.</summary>
        public string BaseHash;

        public int Anchor;
        public int Caret;
        public float ScrollX;
        public float ScrollY;

        /// <summary>The folded blocks: x is the first line, y the last hidden line.</summary>
        public List<Vector2Int> Folds = new List<Vector2Int>();

        /// <summary>When the entry was last touched, for deciding what to forget first.</summary>
        public long LastUsed;

        #endregion
    }

    /// <summary>
    /// What was typed at a language's console, so Up finds it again another day.
    /// </summary>
    [Serializable]
    internal sealed class CodeConsoleHistory
    {
        #region Fields

        public string LanguageId;
        public List<string> Inputs = new List<string>();

        #endregion
    }

    /// <summary>
    /// Keeps unsaved edits, carets and scroll positions alive across the things that would
    /// otherwise lose them: a script recompile, entering play mode, closing a window, and
    /// restarting the Editor.
    /// </summary>
    /// <remarks>
    /// Saving a script makes Unity recompile and reload every assembly, which throws away
    /// every object the editor is made of. A <see cref="ScriptableSingleton{T}"/> is one of
    /// the few things Unity carries across that, so what must survive is kept here and the
    /// editor is rebuilt from it afterwards.
    /// <para>
    /// It is also written to the project's <c>UserSettings</c> folder, which is per user and
    /// not meant for version control, so unsaved work outlives a crash.
    /// </para>
    /// </remarks>
    [FilePath("UserSettings/Hitbox.Code/Sessions.asset", FilePathAttribute.Location.ProjectFolder)]
    internal sealed class CodeSessionStore : ScriptableSingleton<CodeSessionStore>
    {
        #region Fields

        private const int MaxEntries = 200;
        private const double SaveDelaySeconds = 2.0;
        private const int MaxHistoryInputs = 200;
        private const int MaxHistoryInputLength = 4000;

        [SerializeField] private List<CodeSessionState> _states = new List<CodeSessionState>();
        [SerializeField] private List<CodeConsoleHistory> _histories = new List<CodeConsoleHistory>();

        [NonSerialized] private Dictionary<string, CodeSessionState> _byKey;
        [NonSerialized] private bool _saveQueued;
        [NonSerialized] private double _saveAt;

        #endregion

        #region Events

        /// <summary>
        /// Raised just before the store is written out or carried across a reload, so that
        /// whoever holds newer text than the store does can hand it over.
        /// </summary>
        public event Action BeforeSave;

        #endregion

        #region Methods

        /// <summary>The state remembered for a key, or null.</summary>
        public CodeSessionState Find(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;

            return Index().TryGetValue(key, out CodeSessionState state) ? state : null;
        }

        /// <summary>The state for a key, created empty when there is none yet.</summary>
        public CodeSessionState GetOrCreate(string key)
        {
            if (string.IsNullOrEmpty(key)) throw new ArgumentException("A session needs a key.", nameof(key));

            if (Index().TryGetValue(key, out CodeSessionState state))
            {
                state.LastUsed = DateTime.UtcNow.Ticks;
                return state;
            }

            state = new CodeSessionState { Key = key, LastUsed = DateTime.UtcNow.Ticks };

            _states.Add(state);
            _byKey[key] = state;

            Trim();

            return state;
        }

        public void Remove(string key)
        {
            if (string.IsNullOrEmpty(key) || !Index().TryGetValue(key, out CodeSessionState state)) return;

            _states.Remove(state);
            _byKey.Remove(key);

            QueueSave();
        }

        /// <summary>What was typed at a language's console, oldest first. Never null.</summary>
        public IReadOnlyList<string> GetConsoleHistory(string languageId)
        {
            CodeConsoleHistory history = FindHistory(languageId);

            return history != null ? history.Inputs : (IReadOnlyList<string>)Array.Empty<string>();
        }

        /// <summary>Remembers what was typed at a language's console.</summary>
        public void SetConsoleHistory(string languageId, IReadOnlyList<string> inputs)
        {
            if (string.IsNullOrEmpty(languageId)) return;

            CodeConsoleHistory history = FindHistory(languageId);

            if (history == null)
            {
                history = new CodeConsoleHistory { LanguageId = languageId };

                _histories.Add(history);
            }

            history.Inputs.Clear();

            // The newest are kept. Something very long was pasted, not typed, and is not
            // worth carrying from one day to the next.
            int first = inputs != null ? Math.Max(0, inputs.Count - MaxHistoryInputs) : 0;

            for (int i = first; inputs != null && i < inputs.Count; i++)
            {
                if (!string.IsNullOrEmpty(inputs[i]) && inputs[i].Length <= MaxHistoryInputLength) history.Inputs.Add(inputs[i]);
            }

            QueueSave();
        }

        private CodeConsoleHistory FindHistory(string languageId)
        {
            if (string.IsNullOrEmpty(languageId)) return null;

            foreach (CodeConsoleHistory history in _histories)
            {
                if (history != null && string.Equals(history.LanguageId, languageId, StringComparison.Ordinal)) return history;
            }

            return null;
        }

        /// <summary>Writes the store to disk a little later, once things have gone quiet.</summary>
        public void QueueSave()
        {
            _saveAt = EditorApplication.timeSinceStartup + SaveDelaySeconds;

            if (_saveQueued) return;

            _saveQueued = true;
            EditorApplication.update += SaveWhenDue;
        }

        /// <summary>Writes the store to disk now.</summary>
        public void Flush()
        {
            if (_saveQueued)
            {
                _saveQueued = false;
                EditorApplication.update -= SaveWhenDue;
            }

            BeforeSave?.Invoke();
            Save(true);
        }

        private void SaveWhenDue()
        {
            if (EditorApplication.timeSinceStartup >= _saveAt) Flush();
        }

        private Dictionary<string, CodeSessionState> Index()
        {
            if (_byKey != null) return _byKey;

            _byKey = new Dictionary<string, CodeSessionState>(StringComparer.Ordinal);

            for (int i = _states.Count - 1; i >= 0; i--)
            {
                CodeSessionState state = _states[i];

                if (state == null || string.IsNullOrEmpty(state.Key) || _byKey.ContainsKey(state.Key))
                {
                    _states.RemoveAt(i);
                    continue;
                }

                _byKey[state.Key] = state;
            }

            return _byKey;
        }

        // Unsaved edits are never forgotten to make room; only carets and scroll positions are.
        private void Trim()
        {
            if (_states.Count <= MaxEntries) return;

            _states.Sort((a, b) => a.LastUsed.CompareTo(b.LastUsed));

            for (var i = 0; i < _states.Count && _states.Count > MaxEntries;)
            {
                if (_states[i].Dirty)
                {
                    i++;
                    continue;
                }

                _byKey.Remove(_states[i].Key);
                _states.RemoveAt(i);
            }
        }

        private void OnEnable()
        {
            // The text held by open buffers is newer than the copy here until it is handed
            // over, and a reload or a quit is the last chance to hand it over.
            AssemblyReloadEvents.beforeAssemblyReload += HandOver;
            EditorApplication.quitting += Flush;
        }

        private void OnDisable()
        {
            // Whichever of the two comes first during a reload, the text is handed over.
            HandOver();

            AssemblyReloadEvents.beforeAssemblyReload -= HandOver;
            EditorApplication.quitting -= Flush;

            if (_saveQueued)
            {
                _saveQueued = false;
                EditorApplication.update -= SaveWhenDue;
            }
        }

        private void HandOver()
        {
            BeforeSave?.Invoke();
        }

        #endregion
    }
}
