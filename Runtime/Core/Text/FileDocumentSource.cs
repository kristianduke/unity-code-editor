using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace Hitbox.Code
{
    /// <summary>
    /// A document stored in a file on disk.
    /// </summary>
    /// <remarks>
    /// The file comes back the way it was found. Its encoding, its byte-order mark and its
    /// line endings are noted when it is read and put back when it is written, so opening a
    /// file and saving it changes nothing but what was edited, and a version-control diff
    /// shows only that. A file that mixes line endings is the one exception: it is written
    /// with whichever kind it had most of.
    /// <para>
    /// Nothing here needs the Editor, so it works in a player too, for files the game is
    /// allowed to write. Inside the Editor use the asset source instead, which also tells the
    /// asset database about the change.
    /// </para>
    /// </remarks>
    public class FileDocumentSource : ICodeDocumentSource
    {
        #region Fields

        private const string LineFeed = "\n";
        private const string CarriageReturnLineFeed = "\r\n";
        private const string CarriageReturn = "\r";

        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

        private readonly bool _readOnly;

        private Encoding _encoding = new UTF8Encoding(false);
        private bool _byteOrderMark;
        private string _lineEnding = LineFeed;

        // The last hash worked out, and the file's size and time when it was, so that asking
        // whether the file has changed does not mean reading it every time.
        private readonly string _path;

        private string _cachedHash;
        private string _cachedPath;
        private long _cachedLength = -1;
        private DateTime _cachedWriteTime;

        #endregion

        #region Properties

        /// <summary>
        /// The file's full path. A subclass may override it for a file that can move while it
        /// is open, as an asset can; everything here asks for the path afresh each time.
        /// </summary>
        public virtual string Path => _path;

        public virtual string DisplayName => System.IO.Path.GetFileName(Path);

        public virtual string Extension => System.IO.Path.GetExtension(Path);

        /// <summary>The full path, which is as lasting a name as a bare file has.</summary>
        public virtual string PersistentKey => Path;

        public virtual bool IsReadOnly
        {
            get
            {
                if (_readOnly) return true;

                try
                {
                    return File.Exists(Path) && (File.GetAttributes(Path) & FileAttributes.ReadOnly) != 0;
                }
                catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
                {
                    return true;
                }
            }
        }

        /// <summary>
        /// The line ending the file is written with: the one it was read with, or a line feed
        /// for a file that has yet to be read.
        /// </summary>
        public string LineEnding => _lineEnding;

        #endregion

        #region Methods

        public virtual bool TryRead(out string text, out string contentHash)
        {
            text = null;
            contentHash = null;

            byte[] bytes;

            try
            {
                if (!File.Exists(Path)) return false;

                bytes = File.ReadAllBytes(Path);
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                return false;
            }

            text = Decode(bytes);
            _lineEnding = DetectLineEnding(text);
            contentHash = Remember(bytes);

            return true;
        }

        public virtual bool TryWrite(string text, out string contentHash)
        {
            contentHash = null;

            if (IsReadOnly) return false;

            string stored = (text ?? string.Empty).Replace(CarriageReturnLineFeed, LineFeed).Replace(CarriageReturn, LineFeed);

            if (_lineEnding != LineFeed) stored = stored.Replace(LineFeed, _lineEnding);

            byte[] body = _encoding.GetBytes(stored);
            byte[] mark = _byteOrderMark ? _encoding.GetPreamble() : Array.Empty<byte>();
            var bytes = new byte[mark.Length + body.Length];

            Buffer.BlockCopy(mark, 0, bytes, 0, mark.Length);
            Buffer.BlockCopy(body, 0, bytes, mark.Length, body.Length);

            try
            {
                string directory = System.IO.Path.GetDirectoryName(Path);

                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

                File.WriteAllBytes(Path, bytes);
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                return false;
            }

            contentHash = Remember(bytes);

            return true;
        }

        public virtual string GetContentHash()
        {
            try
            {
                string path = Path;
                var info = new FileInfo(path);

                if (!info.Exists) return null;

                bool unchanged = _cachedHash != null && path == _cachedPath && info.Length == _cachedLength && info.LastWriteTimeUtc == _cachedWriteTime;

                return unchanged ? _cachedHash : Remember(File.ReadAllBytes(path));
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                return null;
            }
        }

        private string Remember(byte[] bytes)
        {
            _cachedHash = Hash128.Compute(bytes).ToString();

            try
            {
                _cachedPath = Path;

                var info = new FileInfo(_cachedPath);

                _cachedLength = info.Length;
                _cachedWriteTime = info.LastWriteTimeUtc;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                _cachedLength = -1;
            }

            return _cachedHash;
        }

        private string Decode(byte[] bytes)
        {
            _byteOrderMark = true;

            if (StartsWith(bytes, 0xEF, 0xBB, 0xBF))
            {
                _encoding = new UTF8Encoding(true);
                return _encoding.GetString(bytes, 3, bytes.Length - 3);
            }

            if (StartsWith(bytes, 0xFF, 0xFE))
            {
                _encoding = new UnicodeEncoding(false, true);
                return _encoding.GetString(bytes, 2, bytes.Length - 2);
            }

            if (StartsWith(bytes, 0xFE, 0xFF))
            {
                _encoding = new UnicodeEncoding(true, true);
                return _encoding.GetString(bytes, 2, bytes.Length - 2);
            }

            _byteOrderMark = false;

            try
            {
                string text = StrictUtf8.GetString(bytes);

                _encoding = new UTF8Encoding(false);
                return text;
            }
            catch (DecoderFallbackException)
            {
                // Not UTF-8. Latin-1 maps every byte to one character and back, so whatever
                // the file really is, the bytes that are not edited survive a save unchanged.
                _encoding = Encoding.GetEncoding("iso-8859-1");
                return _encoding.GetString(bytes);
            }
        }

        private static bool StartsWith(byte[] bytes, params byte[] prefix)
        {
            if (bytes.Length < prefix.Length) return false;

            for (var i = 0; i < prefix.Length; i++)
            {
                if (bytes[i] != prefix[i]) return false;
            }

            return true;
        }

        private static string DetectLineEnding(string text)
        {
            int windows = 0, unix = 0, classic = 0;

            for (var i = 0; i < text.Length; i++)
            {
                if (text[i] == '\n')
                {
                    unix++;
                }
                else if (text[i] == '\r')
                {
                    if (i + 1 < text.Length && text[i + 1] == '\n')
                    {
                        windows++;
                        i++;
                    }
                    else
                    {
                        classic++;
                    }
                }
            }

            if (windows > unix && windows >= classic) return CarriageReturnLineFeed;
            if (classic > unix && classic > windows) return CarriageReturn;

            return LineFeed;
        }

        #endregion

        #region Constructors

        /// <param name="path">The file. It need not exist yet; writing creates it.</param>
        /// <param name="readOnly">True to refuse writes whatever the file itself allows.</param>
        public FileDocumentSource(string path, bool readOnly = false)
        {
            if (string.IsNullOrEmpty(path)) throw new ArgumentException("A file source needs a path.", nameof(path));

            _path = System.IO.Path.GetFullPath(path);
            _readOnly = readOnly;
        }

        #endregion
    }
}
