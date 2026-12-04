using System;

namespace Hitbox.Code.Python
{
    /// <summary>
    /// Reads line numbers out of the traceback text a Python interpreter prints.
    /// </summary>
    /// <remarks>
    /// An embedded interpreter typically hands an error over as text only, and the place it
    /// happened is in that text in the form <c>File "name", line 12</c>, once for each call on
    /// the stack. The last such line that names the script itself is where to put the mark.
    /// </remarks>
    public static class PythonTraceback
    {
        #region Fields

        private const string FileMarker = "File \"";
        private const string LineMarker = ", line ";

        #endregion

        #region Methods

        /// <summary>
        /// The line a traceback points at.
        /// </summary>
        /// <param name="traceback">The traceback text. May be null.</param>
        /// <param name="fileName">
        /// The name the script was run under. When given, the innermost frame in that file is
        /// used, so an error raised inside an imported module is still marked at the call that
        /// led to it. When null, or when no frame names the file, the innermost frame of all
        /// is used.
        /// </param>
        /// <returns>The line counted from zero, or -1 when the text names none.</returns>
        public static int FindLine(string traceback, string fileName = null)
        {
            if (string.IsNullOrEmpty(traceback)) return -1;

            int inFile = -1, inAny = -1;
            var at = 0;

            while ((at = traceback.IndexOf(FileMarker, at, StringComparison.Ordinal)) >= 0)
            {
                int nameStart = at + FileMarker.Length;
                int nameEnd = traceback.IndexOf('"', nameStart);

                if (nameEnd < 0) break;

                at = nameEnd + 1;

                if (string.CompareOrdinal(traceback, at, LineMarker, 0, LineMarker.Length) != 0) continue;

                int digits = at + LineMarker.Length;
                int end = digits;
                var line = 0;

                while (end < traceback.Length && traceback[end] >= '0' && traceback[end] <= '9' && end - digits < 9)
                {
                    line = line * 10 + (traceback[end] - '0');
                    end++;
                }

                if (end == digits || line < 1) continue;

                inAny = line - 1;

                bool sameFile = fileName != null
                    && nameEnd - nameStart == fileName.Length
                    && string.CompareOrdinal(traceback, nameStart, fileName, 0, fileName.Length) == 0;

                if (sameFile) inFile = line - 1;

                at = end;
            }

            return inFile >= 0 ? inFile : inAny;
        }

        #endregion
    }
}
