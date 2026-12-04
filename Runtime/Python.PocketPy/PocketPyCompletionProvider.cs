using System.Collections.Generic;
using System.Threading;

namespace Hitbox.Code.Python.PocketPy
{
    /// <summary>
    /// Completes names from what an interactive Python session actually holds: its variables,
    /// and after a dot the members of the thing named before it.
    /// </summary>
    /// <remarks>
    /// This asks the live interpreter, so it only has answers once something has been run in
    /// the session; in an editor showing a file there is no such session and it offers
    /// nothing. What is before the dot is evaluated to find its members, so only a plain
    /// dotted name is ever looked up, never a call or an index. Reading an attribute can
    /// still run a script's own code, as it can in any Python console that completes this way.
    /// </remarks>
    public sealed class PocketPyCompletionProvider : ICompletionProvider
    {
        #region Fields

        // Above the keywords and the names that merely appear in the text: these exist.
        private const int NamePriority = 10;

        // Names kept out of the way until an underscore is typed.
        private const int PrivatePriority = -20;

        private readonly PocketPyReplSession _session;
        private readonly List<string> _names = new List<string>();

        #endregion

        #region Properties

        public AnalysisThread Thread => AnalysisThread.Main;

        #endregion

        #region Methods

        public bool IsTrigger(char typed)
        {
            return typed == '.' && _session.IsIdle;
        }

        public void GetCompletions(DocumentSnapshot snapshot, int offset, List<CompletionItem> output, CancellationToken cancellation)
        {
            if (!_session.IsIdle) return;

            string text = snapshot.Text;
            int start = System.Math.Min(System.Math.Max(offset, 0), text.Length);

            while (start > 0 && CompletionMatching.IsWordCharacter(text[start - 1])) start--;

            string target = null;

            if (start > 0 && text[start - 1] == '.')
            {
                int end = start - 1;
                int begin = end;

                while (begin > 0 && (text[begin - 1] == '.' || CompletionMatching.IsWordCharacter(text[begin - 1]))) begin--;

                // What comes before has to be names all the way: after a closing bracket or
                // a quote the dot belongs to something that would have to be run to know.
                if (begin > 0 && (text[begin - 1] == ')' || text[begin - 1] == ']' || text[begin - 1] == '}' || text[begin - 1] == '"' || text[begin - 1] == '\'')) return;

                target = text.Substring(begin, end - begin);

                if (!PocketPyReplSession.IsDottedName(target)) return;
            }

            _names.Clear();

            if (!_session.TryListNames(target, _names)) return;

            CompletionKind kind = target == null ? CompletionKind.Variable : CompletionKind.Property;

            foreach (string name in _names)
            {
                output.Add(new CompletionItem(name, kind, null, null, name[0] == '_' ? PrivatePriority : NamePriority));
            }

            _names.Clear();
        }

        #endregion

        #region Constructors

        /// <param name="session">The session whose interpreter is asked.</param>
        public PocketPyCompletionProvider(PocketPyReplSession session)
        {
            _session = session ?? throw new System.ArgumentNullException(nameof(session));
        }

        #endregion
    }
}
