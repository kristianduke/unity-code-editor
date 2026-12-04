using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Hitbox.Code
{
    // Indent guides: a faint vertical line at each level of indentation, so that what belongs
    // to an if, a loop or a function can be seen at a glance. The guide of the block the caret
    // is in is drawn brighter.
    public sealed partial class CodeEditorElement
    {
        #region Fields

        private readonly IndentGuides _indentGuides = new IndentGuides();
        private readonly IndentGuideLayer _guideLayer;
        private readonly List<float> _guideRunTops = new List<float>();
        private readonly List<bool> _guideRunActive = new List<bool>();

        private bool _showIndentGuides = true;
        private bool _indentGuidesDirty = true;

        #endregion

        #region Properties

        /// <summary>Whether a faint line is drawn at each level of indentation.</summary>
        [UxmlAttribute("show-indent-guides")]
        public bool ShowIndentGuides
        {
            get => _showIndentGuides;
            set
            {
                if (_showIndentGuides == value) return;

                _showIndentGuides = value;
                _indentGuidesDirty = true;
                _decorDirty = true;
            }
        }

        internal IndentGuideLayer GuideLayer => _guideLayer;

        #endregion

        #region Methods

        private void InvalidateIndentGuides()
        {
            _indentGuidesDirty = true;
            _decorDirty = true;
        }

        private void UpdateIndentGuides()
        {
            _guideLayer.Begin();

            if (_bound && _showIndentGuides && _lineHeight > 0f)
            {
                if (_indentGuidesDirty)
                {
                    _indentGuidesDirty = false;

                    int fallback = _indentOptions.UseTabs ? _indentOptions.TabSize : _indentOptions.IndentSize;

                    _indentGuides.Rebuild(_document, _indentOptions.TabSize, fallback);
                }

                AddIndentGuides();
            }

            _guideLayer.End();
        }

        // Walks the rows on screen and turns each run of rows indented past a guide's column
        // into one line.
        private void AddIndentGuides()
        {
            int step = _indentGuides.Step;
            float left = _textOffset.x + _text.resolvedStyle.paddingLeft;
            int caretLine = _document.GetPosition(_selection.Caret).Line;
            bool hasActive = _indentGuides.TryGetActiveBlock(caretLine, out int activeColumn, out int activeFirst, out int activeLast);

            GetVisibleRows(out int firstRow, out int lastRow);

            _guideRunTops.Clear();
            _guideRunActive.Clear();

            var bottom = 0f;

            for (int row = firstRow; row <= lastRow; row++)
            {
                int line = _folds.RowToLine(row);
                float top = GetLineTop(line);
                int count = _indentGuides.GetGuideCount(line);

                for (int k = count; k < _guideRunTops.Count; k++) CloseGuideRun(k, left, step, bottom);

                for (var k = 0; k < count; k++)
                {
                    if (k == _guideRunTops.Count)
                    {
                        _guideRunTops.Add(float.NaN);
                        _guideRunActive.Add(false);
                    }

                    if (!float.IsNaN(_guideRunTops[k])) continue;

                    _guideRunTops[k] = top;
                    _guideRunActive[k] = hasActive && k * step == activeColumn && line >= activeFirst && line <= activeLast;
                }

                bottom = top + _lineHeight;
            }

            for (var k = 0; k < _guideRunTops.Count; k++) CloseGuideRun(k, left, step, bottom);
        }

        private void CloseGuideRun(int index, float left, int step, float bottom)
        {
            float top = _guideRunTops[index];

            if (float.IsNaN(top)) return;

            _guideRunTops[index] = float.NaN;

            float x = Mathf.Round(left + index * step * _charWidth);

            _guideLayer.Add(new IndentGuideLayer.Guide(x, top, bottom, _guideRunActive[index]));
        }

        #endregion
    }
}
