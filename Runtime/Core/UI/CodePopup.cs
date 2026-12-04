using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace Hitbox.Code
{
    /// <summary>
    /// A small box that floats beside something in the editor, such as the message for an
    /// underlined mistake.
    /// </summary>
    /// <remarks>
    /// The box is added to the root of the panel, not to the editor, so that a short editor (a
    /// one-line field in an Inspector, say) does not clip it. That puts it outside the editor's
    /// part of the tree, so it carries the editor's stylesheet itself and copies the editor's
    /// light or dark class. It works the same in an Editor panel and a runtime one.
    /// </remarks>
    internal class CodePopup : VisualElement
    {
        #region Fields

        public const string UssClassName = "hb-code-popup";
        public const string MessageClassName = "hb-code-popup__message";

        private const string StyleSheetPath = "Hitbox.Code/CodeEditor";
        private const float Gap = 2f;
        private const float Margin = 4f;

        private VisualElement _root;
        private Rect _anchor;

        #endregion

        #region Properties

        /// <summary>True while the box is on screen.</summary>
        public bool IsShown => parent != null;

        #endregion

        #region Methods

        /// <summary>
        /// Shows the box just under <paramref name="anchor"/>, or just over it when there is
        /// no room underneath.
        /// </summary>
        /// <param name="owner">The editor the box belongs to.</param>
        /// <param name="anchor">What the box is about, in panel coordinates.</param>
        public void Show(VisualElement owner, Rect anchor)
        {
            VisualElement root = owner?.panel?.visualTree;

            if (root == null) return;

            if (parent != root)
            {
                RemoveFromHierarchy();
                root.Add(this);
            }

            _root = root;
            _anchor = anchor;

            EnableInClassList(CodeEditorElement.LightClassName, owner.ClassListContains(CodeEditorElement.LightClassName));
            Place();
        }

        public void Hide()
        {
            RemoveFromHierarchy();
            _root = null;
        }

        // The box's own size is only known once it has been laid out, so it is placed twice:
        // straight away with the size it had last time, and again when the layout reports in.
        private void Place()
        {
            if (_root == null) return;

            Vector2 under = _root.WorldToLocal(new Vector2(_anchor.xMin, _anchor.yMax));
            Vector2 over = _root.WorldToLocal(new Vector2(_anchor.xMin, _anchor.yMin));

            float width = float.IsNaN(layout.width) ? 0f : layout.width;
            float height = float.IsNaN(layout.height) ? 0f : layout.height;
            float rootWidth = _root.layout.width;
            float rootHeight = _root.layout.height;

            float left = under.x;
            float top = under.y + Gap;

            if (!float.IsNaN(rootWidth) && rootWidth > 0f)
            {
                left = Math.Max(Margin, Math.Min(left, rootWidth - width - Margin));
            }

            if (!float.IsNaN(rootHeight) && rootHeight > 0f && top + height > rootHeight - Margin && over.y - Gap - height >= Margin)
            {
                top = over.y - Gap - height;
            }

            style.left = left;
            style.top = top;
        }

        private void OnGeometryChanged(GeometryChangedEvent evt)
        {
            // Only a change of size can move the box; its position changing is our own doing.
            if (Math.Abs(evt.oldRect.width - evt.newRect.width) < 0.5f && Math.Abs(evt.oldRect.height - evt.newRect.height) < 0.5f) return;

            Place();
        }

        #endregion

        #region Constructors

        public CodePopup()
        {
            AddToClassList(UssClassName);

            // It is there to be read, never to be clicked, and must not take the pointer from
            // the text underneath it.
            pickingMode = PickingMode.Ignore;

            StyleSheet sheet = Resources.Load<StyleSheet>(StyleSheetPath);

            if (sheet != null) styleSheets.Add(sheet);

            RegisterCallback<GeometryChangedEvent>(OnGeometryChanged);
        }

        #endregion
    }
}
