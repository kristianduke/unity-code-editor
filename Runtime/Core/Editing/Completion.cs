using System;
using System.Collections.Generic;
using System.Threading;

namespace Hitbox.Code
{
    /// <summary>
    /// Decides which completions fit what has been typed, and in what order to list them.
    /// </summary>
    /// <remarks>
    /// Providers offer everything that could go at the caret; this narrows that to what the
    /// characters typed so far could be the start of. An entry fits when it begins with those
    /// characters, or failing that when it has them in order somewhere, so that
    /// <c>gcomp</c> finds <c>GetComponent</c>. Capitals are ignored in the matching and only
    /// used to rank a match in the same case above one that is not.
    /// </remarks>
    public static class CompletionMatching
    {
        #region Fields

        private const int ExactCasePrefix = 0;
        private const int Prefix = 1;
        private const int Scattered = 2;
        private const int NoMatch = -1;

        [ThreadStatic] private static Dictionary<string, int> _seen;
        [ThreadStatic] private static List<Ranked> _ranked;

        #endregion

        #region Methods

        /// <summary>True for a character that can be part of a name: a letter, a digit or an underscore.</summary>
        public static bool IsWordCharacter(char character)
        {
            return character == '_' || char.IsLetterOrDigit(character);
        }

        /// <summary>
        /// Where the name that ends at <paramref name="offset"/> begins. Equal to
        /// <paramref name="offset"/> when no name ends there.
        /// </summary>
        public static int FindWordStart(CodeDocument document, int offset)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));

            int start = Math.Min(Math.Max(offset, 0), document.Length);

            while (start > 0 && IsWordCharacter(document[start - 1])) start--;

            return start;
        }

        /// <summary>
        /// Picks the entries that fit <paramref name="typed"/> out of <paramref name="items"/>,
        /// best first. An entry offered more than once is listed once.
        /// </summary>
        /// <param name="items">Everything the providers offered.</param>
        /// <param name="typed">The characters typed so far. Empty keeps every entry.</param>
        /// <param name="output">Receives the result. Emptied first.</param>
        public static void Filter(IReadOnlyList<CompletionItem> items, string typed, List<CompletionItem> output)
        {
            if (items == null) throw new ArgumentNullException(nameof(items));
            if (output == null) throw new ArgumentNullException(nameof(output));

            typed ??= string.Empty;

            Dictionary<string, int> seen = _seen ??= new Dictionary<string, int>(StringComparer.Ordinal);
            List<Ranked> ranked = _ranked ??= new List<Ranked>();

            seen.Clear();
            ranked.Clear();

            for (var i = 0; i < items.Count; i++)
            {
                CompletionItem item = items[i];

                if (string.IsNullOrEmpty(item.Label)) continue;

                int rank = Rank(item.Label, typed);

                if (rank == NoMatch) continue;

                // Offered twice, by a word list and by the words in the document say: the
                // one that knows more about it (it has the higher priority) is kept.
                if (seen.TryGetValue(item.Label, out int at))
                {
                    if (item.Priority > ranked[at].Item.Priority) ranked[at] = new Ranked(item, rank, ranked[at].Order);

                    continue;
                }

                seen[item.Label] = ranked.Count;
                ranked.Add(new Ranked(item, rank, i));
            }

            ranked.Sort(Compare);

            output.Clear();

            for (var i = 0; i < ranked.Count; i++) output.Add(ranked[i].Item);

            seen.Clear();
            ranked.Clear();
        }

        private static int Rank(string label, string typed)
        {
            if (typed.Length == 0) return Prefix;
            if (typed.Length > label.Length) return NoMatch;

            if (label.StartsWith(typed, StringComparison.Ordinal)) return ExactCasePrefix;
            if (label.StartsWith(typed, StringComparison.OrdinalIgnoreCase)) return Prefix;

            // The first character has to be the first character: without that, two letters
            // match half of everything.
            if (char.ToUpperInvariant(label[0]) != char.ToUpperInvariant(typed[0])) return NoMatch;

            var next = 1;

            for (var i = 1; i < label.Length && next < typed.Length; i++)
            {
                if (char.ToUpperInvariant(label[i]) == char.ToUpperInvariant(typed[next])) next++;
            }

            return next == typed.Length ? Scattered : NoMatch;
        }

        private static int Compare(Ranked a, Ranked b)
        {
            if (a.Rank != b.Rank) return a.Rank.CompareTo(b.Rank);
            if (a.Item.Priority != b.Item.Priority) return b.Item.Priority.CompareTo(a.Item.Priority);

            int byName = string.Compare(a.Item.Label, b.Item.Label, StringComparison.OrdinalIgnoreCase);

            if (byName != 0) return byName;

            byName = string.CompareOrdinal(a.Item.Label, b.Item.Label);

            // List.Sort is not stable; the order things were offered in settles what is left.
            return byName != 0 ? byName : a.Order.CompareTo(b.Order);
        }

        #endregion

        #region Types

        private readonly struct Ranked
        {
            public readonly CompletionItem Item;
            public readonly int Rank;
            public readonly int Order;

            public Ranked(CompletionItem item, int rank, int order)
            {
                Item = item;
                Rank = rank;
                Order = order;
            }
        }

        #endregion
    }

    /// <summary>
    /// Offers a fixed list of words, such as a language's keywords.
    /// </summary>
    public sealed class WordListCompletionProvider : ICompletionProvider
    {
        #region Fields

        private readonly CompletionItem[] _items;

        #endregion

        #region Properties

        public AnalysisThread Thread => AnalysisThread.Main;

        /// <summary>
        /// Whether the words are offered for a name that follows a dot. Off by default: what
        /// follows a dot is a member of something, and a keyword never is.
        /// </summary>
        public bool OfferAfterDot { get; set; }

        #endregion

        #region Methods

        public bool IsTrigger(char typed)
        {
            return false;
        }

        public void GetCompletions(DocumentSnapshot snapshot, int offset, List<CompletionItem> output, CancellationToken cancellation)
        {
            if (!OfferAfterDot)
            {
                string text = snapshot.Text;
                int start = Math.Min(Math.Max(offset, 0), text.Length);

                while (start > 0 && CompletionMatching.IsWordCharacter(text[start - 1])) start--;

                if (start > 0 && text[start - 1] == '.') return;
            }

            output.AddRange(_items);
        }

        #endregion

        #region Constructors

        /// <param name="words">The words to offer.</param>
        /// <param name="kind">What they are.</param>
        /// <param name="priority">Higher lists them above other entries that fit equally well.</param>
        public WordListCompletionProvider(IEnumerable<string> words, CompletionKind kind, int priority = 0)
        {
            if (words == null) throw new ArgumentNullException(nameof(words));

            var items = new List<CompletionItem>();

            foreach (string word in words)
            {
                if (!string.IsNullOrEmpty(word)) items.Add(new CompletionItem(word, kind, null, null, priority));
            }

            _items = items.ToArray();
        }

        /// <param name="items">The entries to offer, as they are.</param>
        public WordListCompletionProvider(IEnumerable<CompletionItem> items)
        {
            if (items == null) throw new ArgumentNullException(nameof(items));

            _items = new List<CompletionItem>(items).ToArray();
        }

        #endregion
    }

    /// <summary>
    /// Offers the names already written in the document.
    /// </summary>
    /// <remarks>
    /// It knows nothing about the language: every run of letters, digits and underscores that
    /// starts with a letter or an underscore counts, wherever it is, comments and strings
    /// included. That is crude and still the most useful single source of completions, since
    /// most of what gets typed in a file is a name the file already contains.
    /// </remarks>
    public sealed class DocumentWordCompletionProvider : ICompletionProvider
    {
        #region Fields

        /// <summary>Text longer than this is not scanned.</summary>
        public const int MaxLength = 2000000;

        /// <summary>The most names offered from one document.</summary>
        public const int MaxWords = 5000;

        private readonly int _minLength;
        private readonly int _priority;

        #endregion

        #region Properties

        public AnalysisThread Thread => AnalysisThread.Background;

        #endregion

        #region Methods

        public bool IsTrigger(char typed)
        {
            return false;
        }

        public void GetCompletions(DocumentSnapshot snapshot, int offset, List<CompletionItem> output, CancellationToken cancellation)
        {
            string text = snapshot.Text;

            if (text.Length > MaxLength) return;

            var seen = new HashSet<string>(StringComparer.Ordinal);
            var at = 0;

            while (at < text.Length)
            {
                if (!CompletionMatching.IsWordCharacter(text[at]))
                {
                    at++;
                    continue;
                }

                int start = at;

                while (at < text.Length && CompletionMatching.IsWordCharacter(text[at])) at++;

                // The name being typed is not a suggestion for itself.
                if (offset >= start && offset <= at) continue;
                if (at - start < _minLength || char.IsDigit(text[start])) continue;

                string word = text.Substring(start, at - start);

                if (!seen.Add(word)) continue;

                output.Add(new CompletionItem(word, CompletionKind.Text, null, null, _priority));

                if (seen.Count >= MaxWords || cancellation.IsCancellationRequested) return;
            }
        }

        #endregion

        #region Constructors

        /// <param name="minLength">Names shorter than this are left out.</param>
        /// <param name="priority">Usually below zero, so that an entry that knows what the
        /// name is wins over this one, which only knows that it was written.</param>
        public DocumentWordCompletionProvider(int minLength = 2, int priority = -10)
        {
            _minLength = Math.Max(1, minLength);
            _priority = priority;
        }

        #endregion
    }
}
