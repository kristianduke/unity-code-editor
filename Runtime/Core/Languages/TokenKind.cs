using System;
using System.Collections.Generic;

namespace Hitbox.Code
{
    /// <summary>
    /// What a piece of source text is, for the purpose of colouring it.
    /// </summary>
    /// <remarks>
    /// The built-in kinds cover what most languages need. A language that wants a colour of its own
    /// (a regular expression literal, say) calls <see cref="Register"/> and names the built-in kind
    /// to fall back on, so a theme that has never heard of the new kind still draws it sensibly.
    /// <para>
    /// A kind is a small number rather than an enum member so the palette can be a flat array
    /// indexed by <see cref="Id"/>, which is what the per-glyph colouring loop reads.
    /// </para>
    /// </remarks>
    public readonly struct TokenKind : IEquatable<TokenKind>
    {
        #region Fields

        /// <summary>Position of this kind in the palette.</summary>
        public readonly ushort Id;

        /// <summary>Anything with no colour of its own, including whitespace.</summary>
        public static readonly TokenKind Text = new TokenKind(0);

        public static readonly TokenKind Keyword = new TokenKind(1);

        public static readonly TokenKind Identifier = new TokenKind(2);

        /// <summary>The name of a class, struct or similar.</summary>
        public static readonly TokenKind Type = new TokenKind(3);

        /// <summary>The name of a function or method, where it is declared or called.</summary>
        public static readonly TokenKind Function = new TokenKind(4);

        public static readonly TokenKind String = new TokenKind(5);

        public static readonly TokenKind Number = new TokenKind(6);

        public static readonly TokenKind Comment = new TokenKind(7);

        public static readonly TokenKind Operator = new TokenKind(8);

        /// <summary>Brackets, commas and other separators.</summary>
        public static readonly TokenKind Punctuation = new TokenKind(9);

        /// <summary>A preprocessor directive such as <c>#if</c>.</summary>
        public static readonly TokenKind Preprocessor = new TokenKind(10);

        /// <summary>A decorator or attribute.</summary>
        public static readonly TokenKind Decorator = new TokenKind(11);

        /// <summary>A name the language defines without reserving it, such as <c>print</c>.</summary>
        public static readonly TokenKind Builtin = new TokenKind(12);

        /// <summary>Text the tokenizer could not make sense of.</summary>
        public static readonly TokenKind Error = new TokenKind(13);

        /// <summary>
        /// A string or character literal that reaches the end of its line without being closed,
        /// in a language where that is a mistake. Coloured as a <see cref="String"/> unless the
        /// theme says otherwise, and reported by <see cref="LexicalDiagnosticProvider"/>.
        /// </summary>
        public static readonly TokenKind UnterminatedString = Register("UnterminatedString", String);

        #endregion

        #region Properties

        /// <summary>How many kinds exist right now, built-in and registered.</summary>
        public static int Count => TokenKindTable.Count;

        /// <summary>The name the kind was registered under, as used in themes.</summary>
        public string Name => TokenKindTable.GetName(Id);

        /// <summary>
        /// The built-in kind whose colour is used when a theme has none for this one. A built-in
        /// kind is its own fallback.
        /// </summary>
        public TokenKind Fallback => new TokenKind(TokenKindTable.GetFallback(Id));

        #endregion

        #region Methods

        /// <summary>
        /// Adds a kind, or returns the existing one when the name is already taken.
        /// </summary>
        /// <param name="name">Name used in themes. Compared without regard to case.</param>
        /// <param name="fallback">Kind to borrow a colour from when a theme lacks this one.</param>
        /// <remarks>
        /// Safe to call again with the same name, which is what happens when play mode is entered
        /// without a domain reload and a language registers itself a second time.
        /// </remarks>
        public static TokenKind Register(string name, TokenKind fallback)
        {
            return new TokenKind(TokenKindTable.Register(name, fallback.Id));
        }

        /// <summary>Looks a kind up by the name it was registered under.</summary>
        public static bool TryFind(string name, out TokenKind kind)
        {
            bool found = TokenKindTable.TryFind(name, out ushort id);

            kind = new TokenKind(id);
            return found;
        }

        public bool Equals(TokenKind other)
        {
            return Id == other.Id;
        }

        public override bool Equals(object obj)
        {
            return obj is TokenKind other && Equals(other);
        }

        public override int GetHashCode()
        {
            return Id;
        }

        public override string ToString()
        {
            return Name;
        }

        public static bool operator ==(TokenKind left, TokenKind right)
        {
            return left.Id == right.Id;
        }

        public static bool operator !=(TokenKind left, TokenKind right)
        {
            return left.Id != right.Id;
        }

        #endregion

        #region Constructors

        internal TokenKind(ushort id)
        {
            Id = id;
        }

        #endregion
    }

    /// <summary>
    /// The names and fallbacks behind <see cref="TokenKind"/>.
    /// </summary>
    /// <remarks>
    /// Kept apart from the struct so that its static fields are fully built before anything asks
    /// for a name, whatever order the runtime chooses to initialise the two types in. Locked
    /// because a tokenizer on a worker thread may read a name while a language registers a kind.
    /// </remarks>
    internal static class TokenKindTable
    {
        #region Fields

        private static readonly object Gate = new object();
        private static readonly List<string> Names = new List<string>();
        private static readonly List<ushort> Fallbacks = new List<ushort>();
        private static readonly Dictionary<string, ushort> ByName = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase);

        #endregion

        #region Properties

        public static int Count
        {
            get
            {
                lock (Gate) return Names.Count;
            }
        }

        #endregion

        #region Methods

        public static string GetName(ushort id)
        {
            lock (Gate) return id < Names.Count ? Names[id] : "Unknown";
        }

        public static ushort GetFallback(ushort id)
        {
            lock (Gate) return id < Fallbacks.Count ? Fallbacks[id] : (ushort)0;
        }

        public static bool TryFind(string name, out ushort id)
        {
            id = 0;

            if (string.IsNullOrEmpty(name)) return false;

            lock (Gate) return ByName.TryGetValue(name, out id);
        }

        public static ushort Register(string name, ushort fallback)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("A token kind needs a name.", nameof(name));

            lock (Gate)
            {
                if (ByName.TryGetValue(name, out ushort existing)) return existing;
                if (Names.Count >= ushort.MaxValue) throw new InvalidOperationException("Too many token kinds.");

                // Fallbacks always land on a built-in kind, so a theme only has to cover those.
                while (fallback >= BuiltInNames.Length) fallback = Fallbacks[fallback];

                var id = (ushort)Names.Count;

                Names.Add(name);
                Fallbacks.Add(fallback);
                ByName.Add(name, id);

                return id;
            }
        }

        #endregion

        #region Constructors

        // Order matters: it must match the ids of the static fields on TokenKind.
        private static readonly string[] BuiltInNames =
        {
            "Text", "Keyword", "Identifier", "Type", "Function", "String", "Number", "Comment",
            "Operator", "Punctuation", "Preprocessor", "Decorator", "Builtin", "Error"
        };

        static TokenKindTable()
        {
            for (ushort i = 0; i < BuiltInNames.Length; i++)
            {
                Names.Add(BuiltInNames[i]);
                Fallbacks.Add(i);
                ByName.Add(BuiltInNames[i], i);
            }
        }

        #endregion
    }
}
