using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Hitbox.Code
{
    /// <summary>
    /// The list of completions shown at the caret.
    /// </summary>
    /// <remarks>
    /// It never has more rows than fit on screen at once: the list can be thousands of
    /// entries long, and the rows are re-used for whichever stretch of it is in view. It also
    /// never takes the keyboard focus. The editor keeps the focus and tells the list what the
    /// arrow keys did.
    /// </remarks>
    internal sealed class CompletionPopup : CodePopup
    {
        #region Fields

        public const string ListClassName = "hb-code-completion";
        public const string RowClassName = "hb-code-completion__row";
        public const string RowSelectedClassName = "hb-code-completion__row--selected";
        public const string KindClassName = "hb-code-completion__kind";
        public const string LabelClassName = "hb-code-completion__label";
        public const string DetailClassName = "hb-code-completion__detail";

        public const int MaxRows = 9;

        private static readonly string[] KindLetters = { "a", "k", "v", "f", "T", "m", "p", "s" };

        private static readonly string[] KindClassNames =
        {
            "hb-code-completion__kind--text",
            "hb-code-completion__kind--keyword",
            "hb-code-completion__kind--variable",
            "hb-code-completion__kind--function",
            "hb-code-completion__kind--type",
            "hb-code-completion__kind--module",
            "hb-code-completion__kind--property",
            "hb-code-completion__kind--snippet"
        };

        private readonly Row[] _rows = new Row[MaxRows];

        private IReadOnlyList<CompletionItem> _items = Array.Empty<CompletionItem>();
        private int _first;
        private int _selected;

        #endregion

        #region Events

        /// <summary>Raised with an entry's index when it is clicked.</summary>
        public event Action<int> Chosen;

        #endregion

        #region Properties

        /// <summary>The index of the highlighted entry.</summary>
        public int Selected => _selected;

        /// <summary>The index of the entry in the top row.</summary>
        public int First => _first;

        #endregion

        #region Methods

        /// <summary>Shows a new list, with its first entry highlighted.</summary>
        public void SetItems(IReadOnlyList<CompletionItem> items)
        {
            _items = items ?? Array.Empty<CompletionItem>();
            _first = 0;
            _selected = 0;

            Refresh();
        }

        /// <summary>Highlights an entry and brings it into view.</summary>
        public void Select(int index)
        {
            if (_items.Count == 0) return;

            _selected = Mathf.Clamp(index, 0, _items.Count - 1);

            if (_selected < _first) _first = _selected;
            else if (_selected >= _first + MaxRows) _first = _selected - MaxRows + 1;

            Refresh();
        }

        /// <summary>Gives the list the editor's font, which a stylesheet cannot do for it.</summary>
        public void SetFont(StyleFontDefinition font, StyleLength size)
        {
            style.unityFontDefinition = font;

            foreach (Row row in _rows)
            {
                row.Kind.style.fontSize = size;
                row.Label.style.fontSize = size;
                row.Detail.style.fontSize = size;
            }
        }

        private void Refresh()
        {
            _first = Mathf.Clamp(_first, 0, Math.Max(0, _items.Count - MaxRows));

            for (var i = 0; i < MaxRows; i++)
            {
                Row row = _rows[i];
                int index = _first + i;

                if (index >= _items.Count)
                {
                    row.Root.style.display = DisplayStyle.None;
                    continue;
                }

                CompletionItem item = _items[index];
                int kind = Mathf.Clamp((int)item.Kind, 0, KindLetters.Length - 1);

                row.Root.style.display = DisplayStyle.Flex;
                row.Root.EnableInClassList(RowSelectedClassName, index == _selected);

                if (row.KindIndex != kind)
                {
                    if (row.KindIndex >= 0) row.Kind.RemoveFromClassList(KindClassNames[row.KindIndex]);

                    row.Kind.AddToClassList(KindClassNames[kind]);
                    row.Kind.text = KindLetters[kind];
                    row.KindIndex = kind;
                }

                row.Label.text = item.Label;
                row.Detail.text = item.Detail ?? string.Empty;
            }
        }

        private void OnRowPointerDown(PointerDownEvent evt, int rowIndex)
        {
            if (evt.button != 0) return;

            // The click must not take the keyboard focus from the text.
            evt.StopPropagation();
            focusController?.IgnoreEvent(evt);

            int index = _first + rowIndex;

            if (index < _items.Count) Chosen?.Invoke(index);
        }

        private void OnWheel(WheelEvent evt)
        {
            if (_items.Count > MaxRows)
            {
                _first += evt.delta.y > 0f ? 1 : -1;

                Refresh();
            }

            evt.StopPropagation();
        }

        #endregion

        #region Constructors

        public CompletionPopup()
        {
            AddToClassList(ListClassName);

            // Unlike the message box it is built on, this one is clicked.
            pickingMode = PickingMode.Position;
            focusable = false;

            for (var i = 0; i < MaxRows; i++)
            {
                int rowIndex = i;

                var root = new VisualElement { focusable = false };
                var kind = new Label { enableRichText = false, pickingMode = PickingMode.Ignore };
                var label = new Label { enableRichText = false, pickingMode = PickingMode.Ignore };
                var detail = new Label { enableRichText = false, pickingMode = PickingMode.Ignore };

                root.AddToClassList(RowClassName);
                kind.AddToClassList(KindClassName);
                label.AddToClassList(LabelClassName);
                detail.AddToClassList(DetailClassName);

                root.Add(kind);
                root.Add(label);
                root.Add(detail);
                root.RegisterCallback<PointerDownEvent>(evt => OnRowPointerDown(evt, rowIndex));

                Add(root);

                _rows[i] = new Row(root, kind, label, detail);
            }

            RegisterCallback<WheelEvent>(OnWheel);
        }

        #endregion

        #region Types

        private sealed class Row
        {
            public readonly VisualElement Root;
            public readonly Label Kind;
            public readonly Label Label;
            public readonly Label Detail;

            public int KindIndex = -1;

            public Row(VisualElement root, Label kind, Label label, Label detail)
            {
                Root = root;
                Kind = kind;
                Label = label;
                Detail = detail;
            }
        }

        #endregion
    }
}
