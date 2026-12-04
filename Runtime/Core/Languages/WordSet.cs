using System;
using System.Collections.Generic;

namespace Hitbox.Code
{
    /// <summary>
    /// A fixed set of words that can be searched with a slice of a line, without first copying the
    /// slice into a string.
    /// </summary>
    /// <remarks>
    /// A tokenizer asks "is this a keyword?" for every identifier on every keystroke. Doing that
    /// through <see cref="HashSet{T}"/> of strings would allocate a string per identifier; this
    /// hashes the characters in place instead.
    /// </remarks>
    public sealed class WordSet
    {
        #region Fields

        private readonly Dictionary<int, string[]> _buckets = new Dictionary<int, string[]>();

        #endregion

        #region Properties

        /// <summary>Number of distinct words in the set.</summary>
        public int Count { get; }

        /// <summary>Every word in the set, in no particular order.</summary>
        public IEnumerable<string> Words
        {
            get
            {
                foreach (string[] bucket in _buckets.Values)
                {
                    foreach (string word in bucket) yield return word;
                }
            }
        }

        #endregion

        #region Methods

        /// <summary>True when <paramref name="word"/> is in the set. Case matters.</summary>
        public bool Contains(ReadOnlySpan<char> word)
        {
            if (!_buckets.TryGetValue(Hash(word), out string[] bucket)) return false;

            for (var i = 0; i < bucket.Length; i++)
            {
                if (word.SequenceEqual(bucket[i].AsSpan())) return true;
            }

            return false;
        }

        private static int Hash(ReadOnlySpan<char> word)
        {
            unchecked
            {
                var hash = 2166136261;

                for (var i = 0; i < word.Length; i++)
                {
                    hash = (hash ^ word[i]) * 16777619;
                }

                return (int)hash;
            }
        }

        #endregion

        #region Constructors

        public WordSet(params string[] words)
        {
            var count = 0;

            foreach (string word in words)
            {
                if (string.IsNullOrEmpty(word)) continue;

                int hash = Hash(word.AsSpan());

                if (!_buckets.TryGetValue(hash, out string[] bucket))
                {
                    _buckets[hash] = new[] { word };
                    count++;
                    continue;
                }

                if (Array.IndexOf(bucket, word) >= 0) continue;

                Array.Resize(ref bucket, bucket.Length + 1);
                bucket[^1] = word;
                _buckets[hash] = bucket;
                count++;
            }

            Count = count;
        }

        #endregion
    }
}
