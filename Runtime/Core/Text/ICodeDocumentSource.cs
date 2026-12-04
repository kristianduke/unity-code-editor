namespace Hitbox.Code
{
    /// <summary>
    /// Where a document's text comes from and goes back to: a file, an asset, a serialized string
    /// field, or a plain string in memory.
    /// </summary>
    /// <remarks>
    /// This is the link between an editor and whatever it edits. The editor element never touches a
    /// file or the asset database itself, which is what lets it run in a player, and what lets a new
    /// kind of storage be added without changing it.
    /// <para>
    /// A source owns the details that the document deliberately forgets: the line-ending style, the
    /// byte-order mark and the encoding the text had when it was read.
    /// </para>
    /// </remarks>
    public interface ICodeDocumentSource
    {
        /// <summary>Name to show in a title or tab, such as a file name.</summary>
        string DisplayName { get; }

        /// <summary>
        /// File extension with its dot, such as <c>".py"</c>, used to pick a language. Null or empty
        /// when the source has none.
        /// </summary>
        string Extension { get; }

        /// <summary>
        /// A key that stays the same across sessions and domain reloads, such as an asset GUID.
        /// Unsaved edits, the caret and the scroll position are stored against it. Null when the
        /// source has nothing stable to offer, in which case that state is not kept.
        /// </summary>
        string PersistentKey { get; }

        /// <summary>True when the text may be shown but not written back.</summary>
        bool IsReadOnly { get; }

        /// <summary>
        /// Reads the stored text.
        /// </summary>
        /// <param name="text">The text, in whatever line-ending style it is stored with.</param>
        /// <param name="contentHash">
        /// A hash of what is stored, for later comparison through <see cref="GetContentHash"/>.
        /// </param>
        /// <returns>False when the text could not be read.</returns>
        bool TryRead(out string text, out string contentHash);

        /// <summary>
        /// Writes text back, restoring the line endings and encoding the source was read with.
        /// </summary>
        /// <param name="text">The text to store, with <c>'\n'</c> line endings.</param>
        /// <param name="contentHash">The hash of what is now stored.</param>
        /// <returns>False when the text could not be written.</returns>
        bool TryWrite(string text, out string contentHash);

        /// <summary>
        /// The hash of what is stored right now. When it differs from the hash returned by the last
        /// read or write, something else has changed the text in the meantime.
        /// </summary>
        string GetContentHash();
    }
}
