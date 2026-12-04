using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Hitbox.Code
{
    /// <summary>
    /// Runs a document's diagnostic providers at the right moments and keeps what they found.
    /// </summary>
    /// <remarks>
    /// Providers are plain synchronous code. This is what makes them feel live without getting
    /// in the way of typing:
    /// <list type="bullet">
    /// <item>A provider runs only after the document has been left alone for as long as the
    /// provider asked, so nothing is analysed halfway through a word.</item>
    /// <item>A provider that says it may run in the background is given a snapshot and a worker
    /// thread. If the document changes while it works, it is cancelled and its answer, being
    /// about text that no longer exists, is thrown away.</item>
    /// <item>Between an edit and the next answer, the diagnostics already known are moved along
    /// with the text, so an underline stays under its word instead of blinking off and on.</item>
    /// </list>
    /// Everything here except the providers' own work happens on the main thread, and nothing
    /// happens at all unless <see cref="Update"/> is called regularly. The editor element does
    /// both; create a scheduler yourself only to get diagnostics for a document that no editor
    /// is showing.
    /// </remarks>
    public sealed class AnalysisScheduler : IDisposable
    {
        #region Fields

        private static readonly Stopwatch Clock = Stopwatch.StartNew();

        private static readonly Comparison<CodeDiagnostic> ByPosition = (a, b) =>
        {
            int order = a.Span.Start.CompareTo(b.Span.Start);

            // Where two start together the more serious is listed first.
            return order != 0 ? order : b.Severity.CompareTo(a.Severity);
        };

        private readonly CodeDocument _document;
        private readonly string _documentKey;
        private readonly Func<long> _clock;
        private readonly List<Slot> _slots = new List<Slot>();
        private readonly List<IDiagnosticPublisher> _publishers = new List<IDiagnosticPublisher>();
        private readonly ConcurrentQueue<Finished> _finished = new ConcurrentQueue<Finished>();
        private readonly List<CodeDiagnostic> _merged = new List<CodeDiagnostic>();
        private readonly HashSet<(string Code, int Line)> _reported = new HashSet<(string Code, int Line)>();

        private bool _mergedDirty;
        private bool _changed;
        private bool _disposed;

        #endregion

        #region Events

        /// <summary>
        /// Raised from <see cref="Update"/> when <see cref="Diagnostics"/> is no longer what it
        /// was: new results arrived, or an edit moved or removed existing ones.
        /// </summary>
        public event Action<AnalysisScheduler> DiagnosticsChanged;

        #endregion

        #region Properties

        /// <summary>
        /// Everything currently known to be wrong with the document, in document order. Spans
        /// are offsets into the document as it is now.
        /// </summary>
        public IReadOnlyList<CodeDiagnostic> Diagnostics
        {
            get
            {
                if (_mergedDirty) Merge();

                return _merged;
            }
        }

        /// <summary>True when every provider has answered for the document as it is now.</summary>
        public bool IsIdle
        {
            get
            {
                for (var i = 0; i < _slots.Count; i++)
                {
                    if (_slots[i].Dirty || _slots[i].Run != null) return false;
                }

                return _finished.IsEmpty;
            }
        }

        /// <summary>
        /// False to run every provider on the main thread whatever it asked for. Always false
        /// where there are no threads to run on.
        /// </summary>
        public bool UseBackgroundThreads { get; set; } = ThreadsAvailable;

        private static bool ThreadsAvailable
        {
            get
            {
#if UNITY_WEBGL && !UNITY_EDITOR
                return false;
#else
                return true;
#endif
            }
        }

        #endregion

        #region Methods

        /// <summary>
        /// Takes in finished work and starts whatever is due. Call it regularly from the main
        /// thread; it returns at once when there is nothing to do.
        /// </summary>
        public void Update()
        {
            if (_disposed) return;

            while (_finished.TryDequeue(out Finished finished)) Accept(finished);

            long now = _clock();

            for (var i = 0; i < _slots.Count; i++)
            {
                Slot slot = _slots[i];

                // One run at a time for each provider: it need not be safe to enter twice.
                if (!slot.Dirty || slot.Run != null || now < slot.Due) continue;

                Start(slot);
            }

            RaiseIfChanged();
        }

        /// <summary>
        /// Asks every provider to look at the document again, as if it had just been edited.
        /// For when something outside the text has changed what is right, such as a setting.
        /// </summary>
        public void Invalidate()
        {
            if (_disposed) return;

            long now = _clock();

            for (var i = 0; i < _slots.Count; i++)
            {
                // The publishers' slot has nothing to run.
                if (_slots[i].Provider == null) continue;

                _slots[i].Dirty = true;
                _slots[i].Due = now;
                _slots[i].Run?.Cancellation.Cancel();
            }
        }

        /// <summary>
        /// Runs everything that is waiting, without regard to how long providers asked to wait,
        /// and blocks until all of it has answered or the time is up.
        /// </summary>
        /// <returns>True when the diagnostics are up to date on return.</returns>
        public bool Flush(int timeoutMs = 5000)
        {
            if (_disposed) return false;

            long deadline = Clock.ElapsedMilliseconds + Math.Max(0, timeoutMs);

            while (true)
            {
                for (var i = 0; i < _slots.Count; i++)
                {
                    if (_slots[i].Dirty) _slots[i].Due = long.MinValue;
                }

                Update();

                if (IsIdle) return true;
                if (Clock.ElapsedMilliseconds >= deadline) return false;

                Thread.Sleep(1);
            }
        }

        public void Dispose()
        {
            if (_disposed) return;

            _disposed = true;
            _document.Changed -= OnDocumentChanged;

            for (var i = 0; i < _publishers.Count; i++) _publishers[i].Published -= OnPublished;

            // A worker still running is told to stop. Whatever it hands back is never looked at.
            for (var i = 0; i < _slots.Count; i++) _slots[i].Run?.Cancellation.Cancel();

            _slots.Clear();
            _publishers.Clear();
            _merged.Clear();
        }

        /// <summary>
        /// Where a span ends up after an edit. Text typed inside a span stretches it; a span
        /// whose text was deleted is dropped, because what it complained about is gone.
        /// </summary>
        /// <returns>False when the span did not survive the edit.</returns>
        internal static bool TryShift(TextSpan span, TextChange change, out TextSpan shifted)
        {
            int changeEnd = change.Start + change.OldLength;
            int start = span.Start;
            int end = span.End;

            if (start >= changeEnd) start += change.Delta;
            else if (start >= change.Start) start = change.Start + change.NewLength;

            if (end > changeEnd) end += change.Delta;
            else if (end > change.Start) end = change.Start;

            if (end < start) end = start;

            shifted = new TextSpan(start, end - start);

            return !shifted.IsEmpty || span.IsEmpty;
        }

        private void Start(Slot slot)
        {
            DocumentSnapshot snapshot = _document.Snapshot();
            var run = new Run(slot, snapshot.Version);

            slot.Run = run;

            if (UseBackgroundThreads && slot.Provider.Thread == AnalysisThread.Background)
            {
                Task.Run(() => _finished.Enqueue(Execute(run, snapshot)));
                return;
            }

            // On the main thread nothing can change the document mid-run, so the answer is
            // taken straight away.
            Accept(Execute(run, snapshot));
        }

        private static Finished Execute(Run run, DocumentSnapshot snapshot)
        {
            var found = new List<CodeDiagnostic>();

            try
            {
                run.Slot.Provider.Analyze(snapshot, found, run.Cancellation.Token);

                return new Finished(run, found, null);
            }
            catch (OperationCanceledException)
            {
                return new Finished(run, null, null);
            }
            catch (Exception exception)
            {
                return new Finished(run, null, exception);
            }
        }

        private void Accept(Finished finished)
        {
            Run run = finished.Run;
            Slot slot = run.Slot;

            if (ReferenceEquals(slot.Run, run)) slot.Run = null;

            bool cancelled = run.Cancellation.IsCancellationRequested;

            run.Cancellation.Dispose();

            if (_disposed) return;

            if (finished.Error != null)
            {
                // A provider that throws is left alone until the next edit, and says so once,
                // so one broken provider cannot fill the console or stall the others.
                slot.Dirty = false;

                if (slot.Current.Count > 0)
                {
                    slot.Current.Clear();
                    MarkChanged();
                }

                if (!slot.Faulted)
                {
                    slot.Faulted = true;
                    UnityEngine.Debug.LogException(finished.Error);
                }

                return;
            }

            // Out of date: the slot is still marked dirty from the edit that made it so, and
            // runs again when its wait is over.
            if (finished.Found == null || cancelled || run.Version != _document.Version) return;

            slot.Dirty = false;
            slot.Faulted = false;

            Replace(slot.Current, finished.Found);
        }

        private void Replace(List<CodeDiagnostic> current, IReadOnlyList<CodeDiagnostic> found)
        {
            // Nothing before and nothing now is no news: a second provider that finds the
            // text clean must not make everyone redraw what the first one reported.
            if (current.Count == 0 && found.Count == 0) return;

            int length = _document.Length;

            current.Clear();

            for (var i = 0; i < found.Count; i++)
            {
                CodeDiagnostic diagnostic = found[i];

                // A provider's arithmetic is not trusted to stay inside the text.
                int start = Math.Max(0, Math.Min(diagnostic.Span.Start, length));
                int end = Math.Max(start, Math.Min(diagnostic.Span.End, length));

                current.Add(start == diagnostic.Span.Start && end == diagnostic.Span.End
                    ? diagnostic
                    : diagnostic.WithSpan(new TextSpan(start, end - start)));
            }

            MarkChanged();
        }

        private void OnDocumentChanged(CodeDocument document, TextChange change)
        {
            long now = _clock();

            for (var i = 0; i < _slots.Count; i++)
            {
                Slot slot = _slots[i];

                Shift(slot.Current, change);

                if (slot.Provider == null) continue;

                slot.Dirty = true;
                slot.Due = now + Math.Max(0, slot.Provider.DebounceMs);
                slot.Run?.Cancellation.Cancel();
            }
        }

        private void Shift(List<CodeDiagnostic> diagnostics, TextChange change)
        {
            if (diagnostics.Count == 0) return;

            var kept = 0;

            for (var i = 0; i < diagnostics.Count; i++)
            {
                CodeDiagnostic diagnostic = diagnostics[i];

                if (!TryShift(diagnostic.Span, change, out TextSpan shifted)) continue;

                diagnostics[kept++] = shifted == diagnostic.Span ? diagnostic : diagnostic.WithSpan(shifted);
            }

            diagnostics.RemoveRange(kept, diagnostics.Count - kept);

            MarkChanged();
        }

        private void OnPublished(string documentKey, IReadOnlyList<CodeDiagnostic> diagnostics)
        {
            if (_disposed || _documentKey == null) return;
            if (!string.Equals(documentKey, _documentKey, StringComparison.Ordinal)) return;

            // Publishers share the one slot that has no provider. Each publication is a
            // complete set, so the newest simply replaces the last.
            Slot slot = _slots[0];

            if (diagnostics == null || diagnostics.Count == 0)
            {
                if (slot.Current.Count == 0) return;

                slot.Current.Clear();
                MarkChanged();

                return;
            }

            Replace(slot.Current, diagnostics);
        }

        private void MarkChanged()
        {
            _mergedDirty = true;
            _changed = true;
        }

        private void RaiseIfChanged()
        {
            if (!_changed) return;

            _changed = false;
            DiagnosticsChanged?.Invoke(this);
        }

        // Two sources may report the same mistake: a live compiler and the compiler messages
        // from the last save, say. A message with a code is kept once per line; the source
        // that comes first, the providers before the publishers, is the one shown.
        private void Merge()
        {
            _mergedDirty = false;
            _merged.Clear();
            _reported.Clear();

            int length = _document.Length;

            // Slot zero holds what was published; it is visited last, after the providers.
            for (var k = 1; k <= _slots.Count; k++)
            {
                IReadOnlyList<CodeDiagnostic> current = _slots[k % _slots.Count].Current;

                for (var j = 0; j < current.Count; j++)
                {
                    CodeDiagnostic diagnostic = current[j];

                    if (!string.IsNullOrEmpty(diagnostic.Code))
                    {
                        int line = _document.GetPosition(Math.Min(Math.Max(diagnostic.Span.Start, 0), length)).Line;

                        if (!_reported.Add((diagnostic.Code, line))) continue;
                    }

                    _merged.Add(diagnostic);
                }
            }

            _reported.Clear();
            _merged.Sort(ByPosition);
        }

        #endregion

        #region Constructors

        /// <summary>
        /// A scheduler for the diagnostic services of a language session.
        /// </summary>
        /// <param name="document">The document to watch.</param>
        /// <param name="session">Where the providers and publishers come from.</param>
        /// <param name="documentKey">The document's <see cref="ICodeDocumentSource.PersistentKey"/>,
        /// which is how published diagnostics find it. Null for a document with no source.</param>
        public AnalysisScheduler(CodeDocument document, ICodeLanguageSession session, string documentKey = null)
            : this(document, session?.GetServices<IDiagnosticProvider>(), session?.GetServices<IDiagnosticPublisher>(), documentKey, null)
        {
        }

        internal AnalysisScheduler(CodeDocument document, IReadOnlyList<IDiagnosticProvider> providers, IReadOnlyList<IDiagnosticPublisher> publishers, string documentKey, Func<long> clock)
        {
            _document = document ?? throw new ArgumentNullException(nameof(document));
            _documentKey = documentKey;
            _clock = clock ?? (() => Clock.ElapsedMilliseconds);

            long now = _clock();

            // Slot zero belongs to the publishers.
            _slots.Add(new Slot(null));

            if (providers != null)
            {
                for (var i = 0; i < providers.Count; i++)
                {
                    if (providers[i] == null) continue;

                    // The first look at a document does not wait.
                    _slots.Add(new Slot(providers[i]) { Dirty = true, Due = now });
                }
            }

            if (publishers != null)
            {
                for (var i = 0; i < publishers.Count; i++)
                {
                    if (publishers[i] == null) continue;

                    publishers[i].Published += OnPublished;
                    _publishers.Add(publishers[i]);
                }
            }

            _document.Changed += OnDocumentChanged;
        }

        #endregion

        #region Types

        private sealed class Slot
        {
            public readonly IDiagnosticProvider Provider;
            public readonly List<CodeDiagnostic> Current = new List<CodeDiagnostic>();

            public bool Dirty;
            public bool Faulted;
            public long Due;
            public Run Run;

            public Slot(IDiagnosticProvider provider)
            {
                Provider = provider;
            }
        }

        private sealed class Run
        {
            public readonly Slot Slot;
            public readonly int Version;
            public readonly CancellationTokenSource Cancellation = new CancellationTokenSource();

            public Run(Slot slot, int version)
            {
                Slot = slot;
                Version = version;
            }
        }

        private readonly struct Finished
        {
            public readonly Run Run;
            public readonly List<CodeDiagnostic> Found;
            public readonly Exception Error;

            public Finished(Run run, List<CodeDiagnostic> found, Exception error)
            {
                Run = run;
                Found = found;
                Error = error;
            }
        }

        #endregion
    }
}
