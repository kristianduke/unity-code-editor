using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Hitbox.Code.Editor
{
    /// <summary>
    /// How a buffer stands in relation to what is stored.
    /// </summary>
    public enum CodeBufferConflict
    {
        /// <summary>The stored text is what the buffer was loaded from or last saved as.</summary>
        None,

        /// <summary>Something else changed the stored text while the buffer held unsaved edits.</summary>
        ChangedOutside,

        /// <summary>The stored text is gone: the file was deleted or cannot be read.</summary>
        Missing
    }

    /// <summary>
    /// Tells open buffers to look at their files whenever Unity has reimported something.
    /// </summary>
    internal sealed class CodeBufferAssetWatcher : AssetPostprocessor
    {
        #region Methods

        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            if (imported.Length > 0 || deleted.Length > 0) CodeBuffer.CheckAllSoon();
        }

        #endregion
    }

    /// <summary>
    /// One document that is open for editing in the Editor, with what it takes to save it
    /// safely: whether it has unsaved edits, and whether the file changed underneath it.
    /// </summary>
    /// <remarks>
    /// Every view of the same file shares one buffer, found by the source's
    /// <see cref="ICodeDocumentSource.PersistentKey"/>. That is what keeps a window and an
    /// Inspector showing the same script from holding two different sets of edits.
    /// <para>
    /// A buffer does not outlive a domain reload, but its unsaved text does: it is handed to
    /// the session store just before, and the next <see cref="Acquire"/> for the same key
    /// picks it up again. Only the undo history is lost.
    /// </para>
    /// </remarks>
    public sealed class CodeBuffer
    {
        #region Fields

        private static readonly Dictionary<string, CodeBuffer> Shared = new Dictionary<string, CodeBuffer>(StringComparer.Ordinal);

        private static bool _checkQueued;

        private readonly string _key;

        private string _baseHash;
        private int _references;
        private bool _loading;
        private bool _saving;
        private bool _storeStale;

        #endregion

        #region Events

        /// <summary>Raised when <see cref="IsDirty"/> or <see cref="Conflict"/> has changed.</summary>
        public event Action<CodeBuffer> StateChanged;

        /// <summary>Raised after the whole text was replaced from what is stored.</summary>
        public event Action<CodeBuffer> Reloaded;

        /// <summary>Raised after the text was written out.</summary>
        public event Action<CodeBuffer> Saved;

        #endregion

        #region Properties

        /// <summary>Where the text is stored.</summary>
        public ICodeDocumentSource Source { get; }

        /// <summary>The text being edited.</summary>
        public CodeDocument Document { get; }

        /// <summary>True when the document holds edits that have not been saved.</summary>
        public bool IsDirty { get; private set; }

        public CodeBufferConflict Conflict { get; private set; }

        public bool IsReadOnly => Source.IsReadOnly;

        #endregion

        #region Methods

        /// <summary>
        /// The buffer for a source, shared with every other view of the same thing. Each call
        /// must be matched by a <see cref="Release"/>.
        /// </summary>
        public static CodeBuffer Acquire(ICodeDocumentSource source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));

            string key = source.PersistentKey;

            if (string.IsNullOrEmpty(key) || !Shared.TryGetValue(key, out CodeBuffer buffer))
            {
                buffer = new CodeBuffer(source, key);

                if (!string.IsNullOrEmpty(key)) Shared[key] = buffer;
            }

            buffer._references++;

            return buffer;
        }

        /// <summary>
        /// Gives the buffer up. When the last view lets go, unsaved edits are kept in the
        /// session store and the buffer is forgotten.
        /// </summary>
        public void Release()
        {
            if (_references <= 0) return;
            if (--_references > 0) return;

            HandOver();

            Document.Changed -= OnDocumentChanged;

            if (_key != null)
            {
                Shared.Remove(_key);
                CodeSessionStore.instance.BeforeSave -= HandOver;
                CodeSessionStore.instance.QueueSave();
            }
        }

        /// <summary>Writes the text out.</summary>
        /// <returns>False when the source is read-only or the write failed.</returns>
        public bool Save()
        {
            if (IsReadOnly) return false;

            string hash;

            // Writing an asset reimports it, and a reimport can come back here to ask whether
            // the file changed. It did, and we did it.
            _saving = true;

            try
            {
                if (!Source.TryWrite(Document.GetText(), out hash)) return false;
            }
            finally
            {
                _saving = false;
            }

            _baseHash = hash;

            SetState(false, CodeBufferConflict.None);
            HandOver(true);

            // Saving a script is followed by a reload, so the store goes to disk at once.
            if (_key != null) CodeSessionStore.instance.Flush();

            Saved?.Invoke(this);

            return true;
        }

        /// <summary>Throws the unsaved edits away and loads what is stored.</summary>
        public void Revert()
        {
            if (!Source.TryRead(out string text, out string hash))
            {
                SetState(IsDirty, CodeBufferConflict.Missing);
                return;
            }

            Load(text, hash);
        }

        /// <summary>
        /// Settles a <see cref="CodeBufferConflict.ChangedOutside"/> conflict in favour of the
        /// edits in the buffer: the next save overwrites what the other program wrote.
        /// </summary>
        public void KeepEdits()
        {
            _baseHash = Source.GetContentHash();

            SetState(true, _baseHash == null ? CodeBufferConflict.Missing : CodeBufferConflict.None);
        }

        /// <summary>
        /// Looks at what is stored. If it changed and the buffer has no edits, the new text is
        /// loaded quietly; if the buffer has edits, <see cref="Conflict"/> says so and nothing
        /// is touched.
        /// </summary>
        public void CheckSource()
        {
            if (_saving || _loading) return;

            string hash = Source.GetContentHash();

            if (hash == null)
            {
                SetState(IsDirty, CodeBufferConflict.Missing);
                return;
            }

            if (hash == _baseHash)
            {
                SetState(IsDirty, CodeBufferConflict.None);
                return;
            }

            if (IsDirty)
            {
                SetState(true, CodeBufferConflict.ChangedOutside);
                return;
            }

            if (Source.TryRead(out string text, out hash)) Load(text, hash);
        }

        /// <summary>Remembers where a view's caret and scroll position were.</summary>
        public void StoreView(CodeSelection selection, Vector2 scroll)
        {
            if (_key == null) return;

            CodeSessionState state = CodeSessionStore.instance.GetOrCreate(_key);

            state.Anchor = selection.Anchor;
            state.Caret = selection.Caret;
            state.ScrollX = scroll.x;
            state.ScrollY = scroll.y;

            CodeSessionStore.instance.QueueSave();
        }

        /// <summary>Remembers where a view's caret and scroll position were, and what it had folded.</summary>
        public void StoreView(CodeSelection selection, Vector2 scroll, IReadOnlyList<FoldingRange> folds)
        {
            if (_key == null) return;

            CodeSessionState state = CodeSessionStore.instance.GetOrCreate(_key);

            if (state.Folds == null) state.Folds = new List<Vector2Int>();

            state.Folds.Clear();

            for (var i = 0; folds != null && i < folds.Count; i++) state.Folds.Add(new Vector2Int(folds[i].StartLine, folds[i].EndLine));

            StoreView(selection, scroll);
        }

        /// <summary>Where a view of this buffer last had its caret and scroll position.</summary>
        public bool TryGetView(out CodeSelection selection, out Vector2 scroll)
        {
            CodeSessionState state = _key != null ? CodeSessionStore.instance.Find(_key) : null;

            selection = state != null ? new CodeSelection(state.Anchor, state.Caret) : default;
            scroll = state != null ? new Vector2(state.ScrollX, state.ScrollY) : default;

            return state != null;
        }

        /// <summary>The blocks a view of this buffer last had folded. Never null.</summary>
        public IReadOnlyList<FoldingRange> GetFolds()
        {
            CodeSessionState state = _key != null ? CodeSessionStore.instance.Find(_key) : null;

            if (state?.Folds == null || state.Folds.Count == 0) return Array.Empty<FoldingRange>();

            var folds = new List<FoldingRange>(state.Folds.Count);

            foreach (Vector2Int fold in state.Folds)
            {
                if (fold.x >= 0 && fold.y > fold.x) folds.Add(new FoldingRange(fold.x, fold.y));
            }

            return folds;
        }

        private void Load(string text, string hash)
        {
            _loading = true;

            try
            {
                Document.SetText(text);
            }
            finally
            {
                _loading = false;
            }

            _baseHash = hash;

            SetState(false, CodeBufferConflict.None);
            HandOver(true);

            Reloaded?.Invoke(this);
        }

        private void OnDocumentChanged(CodeDocument document, TextChange change)
        {
            if (_loading) return;

            _storeStale = true;

            if (_key != null) CodeSessionStore.instance.QueueSave();

            SetState(true, Conflict);
        }

        private void SetState(bool dirty, CodeBufferConflict conflict)
        {
            if (IsDirty == dirty && Conflict == conflict) return;

            IsDirty = dirty;
            Conflict = conflict;

            StateChanged?.Invoke(this);
        }

        private void HandOver()
        {
            HandOver(false);
        }

        // Copies the buffer's text into the session store. The text is not copied on every
        // keystroke, only when the store is about to be written or carried across a reload.
        private void HandOver(bool force)
        {
            if (_key == null || (!_storeStale && !force)) return;

            _storeStale = false;

            CodeSessionState state = CodeSessionStore.instance.GetOrCreate(_key);

            state.Dirty = IsDirty;
            state.Text = IsDirty ? Document.GetText() : null;
            state.BaseHash = _baseHash;
        }

        /// <summary>
        /// Looks at the stored text of every open buffer, as <see cref="CheckSource"/> does for
        /// one. Unity calls this itself when it regains focus and when assets are reimported;
        /// call it after writing files from your own code.
        /// </summary>
        public static void CheckAll()
        {
            if (Shared.Count == 0) return;

            // Checking can load text, and loading raises events whose handlers may open or
            // close buffers, so the collection is not walked directly.
            foreach (CodeBuffer buffer in new List<CodeBuffer>(Shared.Values)) buffer.CheckSource();
        }

        // Coming back to Unity from another program is when a file is most likely to have been
        // edited elsewhere. For assets Unity notices the change itself and reimports, which
        // the watcher below picks up; this covers files that are not assets.
        [InitializeOnLoadMethod]
        private static void WatchForOutsideChanges()
        {
            EditorApplication.focusChanged += focused =>
            {
                if (focused) CheckAll();
            };
        }

        internal static void CheckAllSoon()
        {
            if (Shared.Count == 0 || _checkQueued) return;

            _checkQueued = true;

            // Not from inside the import itself: a reload raises events, and what handles
            // them may want to use the asset database.
            EditorApplication.delayCall += () =>
            {
                _checkQueued = false;
                CheckAll();
            };
        }

        #endregion

        #region Constructors

        private CodeBuffer(ICodeDocumentSource source, string key)
        {
            Source = source;
            _key = string.IsNullOrEmpty(key) ? null : key;

            CodeSessionState state = _key != null ? CodeSessionStore.instance.Find(_key) : null;
            bool stored = source.TryRead(out string text, out string hash);

            if (state != null && state.Dirty && state.Text != null)
            {
                // Unsaved edits from before a reload, or from the last time this was open.
                _baseHash = state.BaseHash;

                IsDirty = true;
                Conflict = !stored ? CodeBufferConflict.Missing : hash != _baseHash ? CodeBufferConflict.ChangedOutside : CodeBufferConflict.None;

                text = state.Text;
            }
            else
            {
                _baseHash = stored ? hash : null;

                Conflict = stored ? CodeBufferConflict.None : CodeBufferConflict.Missing;
            }

            Document = new CodeDocument(text ?? string.Empty, CodeLanguageRegistry.FromExtension(source.Extension)?.Id);
            Document.Changed += OnDocumentChanged;

            if (_key != null) CodeSessionStore.instance.BeforeSave += HandOver;
        }

        #endregion
    }
}
