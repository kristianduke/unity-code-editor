using System;
using System.IO;
using System.Text;
using NUnit.Framework;

namespace Hitbox.Code.Tests
{
    /// <summary>
    /// A file read and written back must come out byte for byte as it went in, apart from the
    /// edit: same encoding, same byte order mark, same line endings.
    /// </summary>
    public sealed class FileDocumentSourceTests
    {
        #region Fields

        private string _folder;

        #endregion

        #region Methods

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "HitboxCodeTests-" + Guid.NewGuid().ToString("N"));

            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown()
        {
            if (!Directory.Exists(_folder)) return;

            foreach (string file in Directory.GetFiles(_folder, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);

            Directory.Delete(_folder, true);
        }

        [Test]
        public void Utf8_WithoutAMark_ComesBackUnchanged()
        {
            AssertRoundTrip(new UTF8Encoding(false).GetBytes("a = 1\nb = é中\n"));
        }

        [Test]
        public void Utf8_WithAMark_KeepsTheMark()
        {
            AssertRoundTrip(WithMark(new UTF8Encoding(true), "class A\r\n{\r\n}\r\n"));
        }

        [Test]
        public void Utf16_LittleEndian_ComesBackUnchanged()
        {
            AssertRoundTrip(WithMark(new UnicodeEncoding(false, true), "one\r\ntwo é\r\n"));
        }

        [Test]
        public void Utf16_BigEndian_ComesBackUnchanged()
        {
            AssertRoundTrip(WithMark(new UnicodeEncoding(true, true), "one\ntwo\n"));
        }

        [Test]
        public void BytesThatAreNotUtf8_SurviveASave()
        {
            // 0xE9 alone is not valid UTF-8; in Windows-1252 and Latin-1 it is an e-acute.
            AssertRoundTrip(new byte[] { (byte)'c', (byte)'a', (byte)'f', 0xE9, (byte)'\n', 0x80, 0xFF, (byte)'\n' });
        }

        [Test]
        public void OldMacLineEndings_AreKept()
        {
            AssertRoundTrip(Encoding.ASCII.GetBytes("one\rtwo\rthree\r"));
        }

        [Test]
        public void AnEmptyFile_StaysEmpty()
        {
            AssertRoundTrip(Array.Empty<byte>());
        }

        [Test]
        public void Read_ReportsTheLineEndingInUse()
        {
            Assert.AreEqual("\r\n", Read("a\r\nb\r\nc\n").LineEnding);
            Assert.AreEqual("\n", Read("a\nb\nc\r\n").LineEnding);
            Assert.AreEqual("\r", Read("a\rb\rc\n").LineEnding);
            Assert.AreEqual("\n", Read("no line break").LineEnding);
        }

        [Test]
        public void Write_UsesTheFilesLineEndingForNewLines()
        {
            string path = Create("a.cs", Encoding.ASCII.GetBytes("one\r\ntwo\r\n"));
            var source = new FileDocumentSource(path);

            Assert.IsTrue(source.TryRead(out string text, out _));

            // The editor works in line feeds; the document hands back text with those only.
            var document = new CodeDocument(text);

            document.Apply(new TextChange(document.Length, 0, "three\n"));

            Assert.IsTrue(source.TryWrite(document.GetText(), out _));
            Assert.AreEqual("one\r\ntwo\r\nthree\r\n", File.ReadAllText(path));
        }

        [Test]
        public void Write_ToAFileThatDoesNotExist_CreatesItAsUtf8WithLineFeeds()
        {
            string path = Path.Combine(_folder, "sub", "new.py");
            var source = new FileDocumentSource(path);

            Assert.IsFalse(source.TryRead(out _, out _));
            Assert.IsNull(source.GetContentHash());

            Assert.IsTrue(source.TryWrite("x = 'é'\n", out string hash));

            CollectionAssert.AreEqual(new UTF8Encoding(false).GetBytes("x = 'é'\n"), File.ReadAllBytes(path));
            Assert.AreEqual(hash, source.GetContentHash());
        }

        [Test]
        public void ReadOnly_ByRequest_RefusesToWrite()
        {
            string path = Create("a.txt", Encoding.ASCII.GetBytes("keep"));
            var source = new FileDocumentSource(path, true);

            Assert.IsTrue(source.IsReadOnly);
            Assert.IsFalse(source.TryWrite("lost", out string hash));
            Assert.IsNull(hash);
            Assert.AreEqual("keep", File.ReadAllText(path));
        }

        [Test]
        public void ReadOnly_ByFileAttribute_RefusesToWrite()
        {
            string path = Create("a.txt", Encoding.ASCII.GetBytes("keep"));

            File.SetAttributes(path, FileAttributes.ReadOnly);

            var source = new FileDocumentSource(path);

            Assert.IsTrue(source.IsReadOnly);
            Assert.IsFalse(source.TryWrite("lost", out _));
            Assert.AreEqual("keep", File.ReadAllText(path));
        }

        [Test]
        public void Hash_IsTheSameForTheSameBytes_AndFollowsAChangeMadeElsewhere()
        {
            string path = Create("a.txt", Encoding.ASCII.GetBytes("one"));
            var source = new FileDocumentSource(path);

            Assert.IsTrue(source.TryRead(out _, out string first));
            Assert.AreEqual(first, source.GetContentHash());
            Assert.AreEqual(first, new FileDocumentSource(path).GetContentHash());

            // Same length, so only the content and the time tell them apart.
            File.WriteAllBytes(path, Encoding.ASCII.GetBytes("two"));
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(5));

            string second = source.GetContentHash();

            Assert.AreNotEqual(first, second);

            File.Delete(path);

            Assert.IsNull(source.GetContentHash());
        }

        [Test]
        public void Names_ComeFromThePath()
        {
            var source = new FileDocumentSource(Path.Combine(_folder, "Player.cs"));

            Assert.AreEqual("Player.cs", source.DisplayName);
            Assert.AreEqual(".cs", source.Extension);
            Assert.AreEqual(Path.GetFullPath(Path.Combine(_folder, "Player.cs")), source.PersistentKey);
            Assert.Throws<ArgumentException>(() => new FileDocumentSource(string.Empty));
        }

        // Reads the file, passes the text through a document as the editor would, writes it
        // back unedited, and expects the very same bytes.
        private void AssertRoundTrip(byte[] original)
        {
            string path = Create("round.txt", original);
            var source = new FileDocumentSource(path);

            Assert.IsTrue(source.TryRead(out string text, out string readHash));

            var document = new CodeDocument(text);

            Assert.IsTrue(source.TryWrite(document.GetText(), out string writeHash));

            CollectionAssert.AreEqual(original, File.ReadAllBytes(path));
            Assert.AreEqual(readHash, writeHash);
        }

        private FileDocumentSource Read(string content)
        {
            var source = new FileDocumentSource(Create(Guid.NewGuid().ToString("N") + ".txt", Encoding.ASCII.GetBytes(content)));

            Assert.IsTrue(source.TryRead(out _, out _));

            return source;
        }

        private string Create(string name, byte[] bytes)
        {
            string path = Path.Combine(_folder, name);

            File.WriteAllBytes(path, bytes);

            return path;
        }

        private static byte[] WithMark(Encoding encoding, string text)
        {
            byte[] mark = encoding.GetPreamble();
            byte[] body = encoding.GetBytes(text);
            var bytes = new byte[mark.Length + body.Length];

            Buffer.BlockCopy(mark, 0, bytes, 0, mark.Length);
            Buffer.BlockCopy(body, 0, bytes, mark.Length, body.Length);

            return bytes;
        }

        #endregion
    }
}
