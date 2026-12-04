using System;
using System.Collections.Generic;
using System.IO;
using Hitbox.Code.Editor;
using NUnit.Framework;
using UnityEngine;

namespace Hitbox.Code.Tests
{
    /// <summary>
    /// The rules that keep an open file safe: what counts as unsaved, what happens when the
    /// file changes underneath, and what survives the buffer being dropped and picked up
    /// again, which is what a script recompile does to it.
    /// </summary>
    public sealed class CodeBufferTests
    {
        #region Fields

        private readonly List<CodeBuffer> _acquired = new List<CodeBuffer>();

        private string _folder;
        private string _path;

        #endregion

        #region Methods

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "HitboxCodeTests-" + Guid.NewGuid().ToString("N"));
            _path = Path.Combine(_folder, "script.py");

            Directory.CreateDirectory(_folder);
            File.WriteAllText(_path, "one\ntwo\n");
        }

        [TearDown]
        public void TearDown()
        {
            foreach (CodeBuffer buffer in _acquired) buffer.Release();

            _acquired.Clear();

            CodeSessionStore.instance.Remove(Path.GetFullPath(_path));

            if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
        }

        [Test]
        public void Acquire_LoadsTheFile_AndPicksTheLanguageFromItsExtension()
        {
            CodeBuffer buffer = Acquire();

            Assert.AreEqual("one\ntwo\n", buffer.Document.GetText());
            Assert.AreEqual("python", buffer.Document.LanguageId);
            Assert.IsFalse(buffer.IsDirty);
            Assert.AreEqual(CodeBufferConflict.None, buffer.Conflict);
        }

        [Test]
        public void Acquire_Twice_GivesTheSameBuffer()
        {
            CodeBuffer first = Acquire();
            CodeBuffer second = Acquire();

            Assert.AreSame(first, second);

            Type(first, "x");

            Assert.IsTrue(second.IsDirty);
        }

        [Test]
        public void Editing_MakesItDirty_AndSavingWritesTheFile()
        {
            CodeBuffer buffer = Acquire();
            var changes = 0;
            var saves = 0;

            buffer.StateChanged += _ => changes++;
            buffer.Saved += _ => saves++;

            Type(buffer, "zero\n");

            Assert.IsTrue(buffer.IsDirty);
            Assert.AreEqual(1, changes);
            Assert.AreEqual("one\ntwo\n", File.ReadAllText(_path));

            Assert.IsTrue(buffer.Save());

            Assert.IsFalse(buffer.IsDirty);
            Assert.AreEqual(2, changes);
            Assert.AreEqual(1, saves);
            Assert.AreEqual("zero\none\ntwo\n", File.ReadAllText(_path));

            // Its own write is not a change made elsewhere.
            buffer.CheckSource();

            Assert.AreEqual(CodeBufferConflict.None, buffer.Conflict);
            Assert.IsFalse(buffer.IsDirty);
        }

        [Test]
        public void Revert_ThrowsTheEditsAway()
        {
            CodeBuffer buffer = Acquire();
            var reloads = 0;

            buffer.Reloaded += _ => reloads++;

            Type(buffer, "zero\n");
            buffer.Revert();

            Assert.IsFalse(buffer.IsDirty);
            Assert.AreEqual(1, reloads);
            Assert.AreEqual("one\ntwo\n", buffer.Document.GetText());
        }

        [Test]
        public void ChangeMadeElsewhere_WithNoEditsHere_IsLoadedQuietly()
        {
            CodeBuffer buffer = Acquire();
            var reloads = 0;

            buffer.Reloaded += _ => reloads++;

            WriteElsewhere("three\n");
            buffer.CheckSource();

            Assert.AreEqual("three\n", buffer.Document.GetText());
            Assert.AreEqual(1, reloads);
            Assert.IsFalse(buffer.IsDirty);
            Assert.AreEqual(CodeBufferConflict.None, buffer.Conflict);
        }

        [Test]
        public void ChangeMadeElsewhere_WithEditsHere_IsAConflict_AndNothingIsTouched()
        {
            CodeBuffer buffer = Acquire();

            Type(buffer, "mine\n");
            WriteElsewhere("theirs\n");
            buffer.CheckSource();

            Assert.AreEqual(CodeBufferConflict.ChangedOutside, buffer.Conflict);
            Assert.IsTrue(buffer.IsDirty);
            Assert.AreEqual("mine\none\ntwo\n", buffer.Document.GetText());
            Assert.AreEqual("theirs\n", File.ReadAllText(_path));
        }

        [Test]
        public void Conflict_KeepEdits_LetsTheNextSaveOverwrite()
        {
            CodeBuffer buffer = Acquire();

            Type(buffer, "mine\n");
            WriteElsewhere("theirs\n");
            buffer.CheckSource();
            buffer.KeepEdits();

            Assert.AreEqual(CodeBufferConflict.None, buffer.Conflict);
            Assert.IsTrue(buffer.IsDirty);

            // Looking again does not bring the conflict back.
            buffer.CheckSource();

            Assert.AreEqual(CodeBufferConflict.None, buffer.Conflict);
            Assert.IsTrue(buffer.Save());
            Assert.AreEqual("mine\none\ntwo\n", File.ReadAllText(_path));
        }

        [Test]
        public void Conflict_Revert_TakesWhatIsOnDisk()
        {
            CodeBuffer buffer = Acquire();

            Type(buffer, "mine\n");
            WriteElsewhere("theirs\n");
            buffer.CheckSource();
            buffer.Revert();

            Assert.AreEqual(CodeBufferConflict.None, buffer.Conflict);
            Assert.IsFalse(buffer.IsDirty);
            Assert.AreEqual("theirs\n", buffer.Document.GetText());
        }

        [Test]
        public void DeletedFile_IsReportedMissing_AndSavingPutsItBack()
        {
            CodeBuffer buffer = Acquire();

            File.Delete(_path);
            buffer.CheckSource();

            Assert.AreEqual(CodeBufferConflict.Missing, buffer.Conflict);
            Assert.AreEqual("one\ntwo\n", buffer.Document.GetText());

            Assert.IsTrue(buffer.Save());
            Assert.AreEqual(CodeBufferConflict.None, buffer.Conflict);
            Assert.AreEqual("one\ntwo\n", File.ReadAllText(_path));
        }

        [Test]
        public void UnsavedEdits_OutliveTheBuffer()
        {
            CodeBuffer first = Acquire();

            Type(first, "unsaved\n");
            ReleaseAll();

            CodeBuffer second = Acquire();

            Assert.AreNotSame(first, second);
            Assert.IsTrue(second.IsDirty);
            Assert.AreEqual(CodeBufferConflict.None, second.Conflict);
            Assert.AreEqual("unsaved\none\ntwo\n", second.Document.GetText());
            Assert.AreEqual("one\ntwo\n", File.ReadAllText(_path));

            // Reverting still reaches the file, and nothing unsaved is left behind after.
            second.Revert();
            ReleaseAll();

            CodeBuffer third = Acquire();

            Assert.IsFalse(third.IsDirty);
            Assert.AreEqual("one\ntwo\n", third.Document.GetText());
        }

        [Test]
        public void UnsavedEdits_ComingBackToAChangedFile_AreAConflict()
        {
            Type(Acquire(), "unsaved\n");
            ReleaseAll();
            WriteElsewhere("theirs\n");

            CodeBuffer buffer = Acquire();

            Assert.IsTrue(buffer.IsDirty);
            Assert.AreEqual(CodeBufferConflict.ChangedOutside, buffer.Conflict);
            Assert.AreEqual("unsaved\none\ntwo\n", buffer.Document.GetText());
        }

        [Test]
        public void SavedText_IsNotKeptAsUnsaved()
        {
            CodeBuffer buffer = Acquire();

            Type(buffer, "saved\n");

            Assert.IsTrue(buffer.Save());

            ReleaseAll();

            CodeSessionState state = CodeSessionStore.instance.Find(Path.GetFullPath(_path));

            Assert.IsTrue(state == null || (!state.Dirty && state.Text == null));
            Assert.IsFalse(Acquire().IsDirty);
        }

        [Test]
        public void View_IsRemembered()
        {
            CodeBuffer buffer = Acquire();

            buffer.StoreView(new CodeSelection(2, 5), new Vector2(3f, 40f));
            ReleaseAll();

            Assert.IsTrue(Acquire().TryGetView(out CodeSelection selection, out Vector2 scroll));
            Assert.AreEqual(new CodeSelection(2, 5), selection);
            Assert.AreEqual(new Vector2(3f, 40f), scroll);
        }

        [Test]
        public void ReadOnlySource_IsNeverWritten()
        {
            var buffer = CodeBuffer.Acquire(new FileDocumentSource(_path, true));

            _acquired.Add(buffer);

            Type(buffer, "x");

            Assert.IsTrue(buffer.IsReadOnly);
            Assert.IsFalse(buffer.Save());
            Assert.IsTrue(buffer.IsDirty);
            Assert.AreEqual("one\ntwo\n", File.ReadAllText(_path));
        }

        private CodeBuffer Acquire()
        {
            CodeBuffer buffer = CodeBuffer.Acquire(new FileDocumentSource(_path));

            _acquired.Add(buffer);

            return buffer;
        }

        private void ReleaseAll()
        {
            foreach (CodeBuffer buffer in _acquired) buffer.Release();

            _acquired.Clear();
        }

        private void WriteElsewhere(string text)
        {
            File.WriteAllText(_path, text);

            // Well clear of the time the buffer last saw, whatever the clock's resolution.
            File.SetLastWriteTimeUtc(_path, DateTime.UtcNow.AddSeconds(5));
        }

        private static void Type(CodeBuffer buffer, string text)
        {
            buffer.Document.Apply(new TextChange(0, 0, text));
        }

        #endregion
    }
}
