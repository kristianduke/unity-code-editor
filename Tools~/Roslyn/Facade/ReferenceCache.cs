using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection.PortableExecutable;
using Microsoft.CodeAnalysis;

namespace Hitbox.Code.Roslyn
{
    /// <summary>
    /// The referenced assemblies, read once and shared by every session.
    /// </summary>
    /// <remarks>
    /// A project references a few hundred assemblies, most of them the same for every script,
    /// and reading one costs time and memory. Each is read whole into memory and the file is
    /// closed at once: Unity rewrites the assemblies it compiles, and a file kept open here
    /// would stop it. An entry is read again when its file's time or size has changed.
    /// </remarks>
    internal static class ReferenceCache
    {
        #region Fields

        private static readonly object Gate = new object();
        private static readonly Dictionary<string, Entry> Entries = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);

        #endregion

        #region Methods

        public static MetadataReference Get(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;

            string fullPath;
            DateTime stamp;
            long length;

            try
            {
                fullPath = Path.GetFullPath(path);

                var info = new FileInfo(fullPath);

                if (!info.Exists) return null;

                stamp = info.LastWriteTimeUtc;
                length = info.Length;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is ArgumentException || exception is NotSupportedException)
            {
                return null;
            }

            lock (Gate)
            {
                if (Entries.TryGetValue(fullPath, out Entry entry) && entry.Stamp == stamp && entry.Length == length) return entry.Reference;
            }

            MetadataReference reference;

            try
            {
                using (FileStream stream = File.OpenRead(fullPath))
                {
                    ModuleMetadata module = ModuleMetadata.CreateFromStream(stream, PEStreamOptions.PrefetchEntireImage);

                    reference = AssemblyMetadata.Create(module).GetReference(filePath: fullPath);
                }
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is BadImageFormatException)
            {
                return null;
            }

            lock (Gate) Entries[fullPath] = new Entry(stamp, length, reference);

            return reference;
        }

        public static void Clear()
        {
            lock (Gate) Entries.Clear();
        }

        #endregion

        #region Types

        private readonly struct Entry
        {
            public readonly DateTime Stamp;
            public readonly long Length;
            public readonly MetadataReference Reference;

            public Entry(DateTime stamp, long length, MetadataReference reference)
            {
                Stamp = stamp;
                Length = length;
                Reference = reference;
            }
        }

        #endregion
    }
}
