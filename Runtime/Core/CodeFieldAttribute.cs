using System;
using UnityEngine;

namespace Hitbox.Code
{
    /// <summary>
    /// Shows a serialized string field as a small code editor in the Inspector.
    /// </summary>
    /// <example>
    /// <code>
    /// [CodeField("python")] public string onInteract;
    /// </code>
    /// </example>
    /// <remarks>
    /// The attribute itself does nothing in a player; it only tells the Inspector how to draw
    /// the field. The box grows with the text between <see cref="MinLines"/> and
    /// <see cref="MaxLines"/> and scrolls beyond that.
    /// </remarks>
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class CodeFieldAttribute : PropertyAttribute
    {
        #region Properties

        /// <summary>The id of the language the text is written in, or null for plain text.</summary>
        public string LanguageId { get; }

        /// <summary>The fewest lines the box is ever tall enough for.</summary>
        public int MinLines { get; set; } = 4;

        /// <summary>The most lines the box shows before it scrolls.</summary>
        public int MaxLines { get; set; } = 16;

        /// <summary>Whether the text is checked for mistakes as it is typed.</summary>
        public bool ShowDiagnostics { get; set; } = true;

        #endregion

        #region Constructors

        /// <param name="languageId">The id a language was registered under, such as
        /// <c>"python"</c> or <c>"csharp"</c>.</param>
        public CodeFieldAttribute(string languageId = null)
        {
            LanguageId = languageId;
        }

        #endregion
    }
}
