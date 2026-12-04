# The editor element

`CodeEditorElement` is the editor itself: a UI Toolkit element that works the same in Editor
windows, Inspectors and runtime `UIDocument`s.

From C#:

```csharp
var editor = new CodeEditorElement { Text = source, LanguageId = "python" };

editor.SaveRequested += e => File.WriteAllText(path, e.Text);
root.Add(editor);
```

From UXML:

```xml
<Hitbox.Code.CodeEditorElement language="csharp" show-line-numbers="true" />
```

The element fills the space its parent gives it, so give the parent a size. Several elements may
show one `CodeDocument`; assign the same instance to each element's `Document`.

For a short script in a form, call `FitHeightToLines(min, max)` instead: the element is then as
tall as its text, within those limits, and scrolls beyond them.

Colours are USS custom properties on `.hb-code` (`--hb-code-background`, `--hb-code-text`,
`--hb-code-token-keyword` and so on; see `Runtime/Resources/Hitbox.Code/CodeEditor.uss`).
Override them in your own stylesheet to re-theme the editor. Add the class `hb-code--light`, or
set `LightTheme`, for the built-in light colours.

The font is `--hb-code-font` (a font file or a font asset) and its size `--hb-code-font-size`.
Use a monospaced font. The editor applies the font itself so that it can draw a tab as wide as
`IndentOptions.TabSize`; setting `-unity-font-definition` on the editor has no effect.

Popups, such as the message for an underlined mistake, are added to the root of the panel so
that a small editor does not clip them. They carry the class `hb-code-popup` and are outside
`.hb-code`, so a stylesheet that re-themes the editor should set the same properties on
`.hb-code-popup`.

## Properties and UXML attributes

| Property | UXML attribute | Default | What it does |
|---|---|---|---|
| `Text` | `text` | empty | The text. Line endings are kept as `\n`. |
| `LanguageId` | `language` | none | The language, such as `python` or `csharp`. Unknown or empty shows plain text. |
| `IsReadOnly` | `read-only` | false | Text can be selected and copied but not changed. |
| `ShowLineNumbers` | `show-line-numbers` | true | Shows the gutter. |
| `ShowFolding` | `show-folding` | true | Blocks can be folded (see below). Off unfolds everything. |
| `ShowIndentGuides` | `show-indent-guides` | true | A faint line at each level of indentation; the block the caret is in gets a brighter one. |
| `ShowBreakpoints` | `show-breakpoints` | false | Clicking a line number sets a breakpoint, for a `DebugSession`. |
| `ShowDiagnostics` | `show-diagnostics` | true | Checks the text and underlines mistakes. |
| `AutoComplete` | `auto-complete` | true | Opens the completion list while a name is typed. |
| `AcceptCompletionWithEnter` | `accept-completion-with-enter` | true | Enter puts in the highlighted completion. Tab always does. |
| `LightTheme` | `light-theme` | false | Uses the built-in light colours. |
| `FontSize` | `font-size` | 0 | Font size in pixels. 0 leaves it to `--hb-code-font-size`. |
| `ColorizerMode` | `colorizer` | `Auto` | How colours reach the text: `Auto`, `VertexTint`, `Overlay` or `None`. |

Only from code: `Document` (the text model, which several editors may share), `Source` (where
the text is stored, for languages that want to know), `Selection`, `ScrollOffset`,
`IndentOptions`, `Session` (the language's services for this editor) and `Diagnostics`.

Events: `SaveRequested` (Ctrl+S), `SelectionChanged`, `DiagnosticsChanged` and `FoldsChanged`.
Changes to the text are reported by `Document.Changed`.

## Folding

A block folds away under its first line: click the arrow beside its line number (the arrows show
while the pointer is over the gutter, and always on a folded line), or press Ctrl+Shift+[ with the
caret in it. A folded line ends in a `…`; click it, or press Ctrl+Shift+], to unfold.

The blocks come from the language's `IFoldingProvider`. Python folds by indentation; C# by braces,
with `#region` and `#endregion`, keeping the closing brace on screen. A language without a
provider folds by indentation.

Folding only changes what is shown. Up and Down step over a folded block, and typing on the folded
line keeps it folded. A block opens again when something reaches into it: the caret sent there
(undo, `Select`, a search), a debugger stopping inside it, an edit to its lines, or Backspace at
the start of the line after it, which joins that line to the block's last line and never deletes
the hidden lines. Lines added or removed above a folded block move it along. Replacing the whole
text unfolds everything.

From code: `Fold(line)` folds the innermost block a line starts or lies in, `Unfold(line)`,
`ToggleFold(line)`, `FoldAll()`, `UnfoldAll()`, `IsFolded(line)`, `IsLineHidden(line)`,
`FoldingRanges` (every block that can fold) and `FoldedRanges` (the folded ones). To bring folds
back another time, hand `FoldedRanges` to `RestoreFolds`, which skips any that no longer match a
block. The Code Editor window remembers each file's folds this way, with its caret and scroll
position.

## Indent guides

Each level of indentation has a faint vertical line, so what is inside an `if`, a loop or a
function is easy to see. The block the caret is in gets a brighter line. Blank lines inside a block
keep its lines; blank lines after it do not. The width of one level is the one the text uses most,
or `IndentOptions` when nothing is indented yet. The colours are `--hb-code-indent-guide` and
`--hb-code-indent-guide-active`.

## Keyboard

Ctrl is Cmd on macOS.

| Key | Action |
|---|---|
| Tab, Shift+Tab | Indent or outdent the selected lines; with no selection, Tab inserts an indent. |
| Enter | New line, indented as the language expects. |
| Ctrl+/ | Comment or uncomment the selected lines. |
| Ctrl+Z, Ctrl+Y or Ctrl+Shift+Z | Undo, redo. |
| Ctrl+S | Raises `SaveRequested`. |
| Ctrl+A, Ctrl+C, Ctrl+X, Ctrl+V | Select all, copy, cut, paste. Ctrl+Insert, Shift+Delete and Shift+Insert also work. |
| Arrows, Home, End, Page Up, Page Down | Move the caret. With Shift, extend the selection. |
| Ctrl+Left, Ctrl+Right | Move by a word. Ctrl+Backspace and Ctrl+Delete delete by a word. |
| Ctrl+Home, Ctrl+End | Start or end of the text. |
| Ctrl+Space | Open the completion list. |
| Ctrl+Shift+[, Ctrl+Shift+] | Fold the block the caret is in, unfold the one on its line. |
| Up, Down, Page Up, Page Down, Enter, Tab, Escape | While the completion list is open: move through it, accept, or close it. |

Escape does not undo what was typed and Enter does not leave the editor, unlike a plain text
field.

## How colours reach the text

`ColorizerMode.Auto` picks the fastest way the running version of Unity supports. On Unity
6000.5 and newer that is `VertexTint`, which recolours the text field's own glyphs; earlier
versions use `Overlay`. `Overlay`
makes the field's text invisible and draws coloured text over it; it works everywhere and
lays the text out twice. `None` shows plain text.

---

[Contents](index.md)
