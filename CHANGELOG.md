# Changelog

All notable changes to this package are documented here.
The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/).

## [0.1.0] - unreleased

### Added

- Supports Unity 6.0 (6000.0) and newer. Before 6000.3, where a text field cannot say where an
  arbitrary character is drawn, marks are placed on the monospaced grid.
- Text model: `CodeDocument` with line index, undo and redo, and thread-safe `DocumentSnapshot`.
- Language registry and the service interfaces a language can implement (tokenizer, diagnostics,
  indentation, completion, execution, interactive session).
- Incremental token cache (`LineTokenStore`) that re-tokenizes only the lines an edit affects.
- Python and C# tokenizers and indentation rules that need no interpreter or compiler.
- Python console input check (`PythonInputScanner`) that decides whether a statement is complete.
- `CodeEditorElement`: an editable, syntax-coloured code view for Editor and runtime panels, with
  line numbers, current-line highlight, auto-indent, block indent and outdent, line-comment
  toggle, its own undo and redo, and dark and light colour sets driven by USS custom properties.
- Line windowing: the element keeps only the lines near the screen in its text field, so editing
  stays quick in files of many thousands of lines.
- Debugging, independent of any language: `IDebugSession`, `IDebuggableExecutor`, `DebugFrame`,
  `DebugVariable`, `DebugOptions`. `CodeEditorElement` gains breakpoints in the gutter
  (`ShowBreakpoints`, `ToggleBreakpoint`, `BreakpointsChanged`) that follow their lines through
  edits, an execution-line highlight (`ExecutionLine`, `ExecutionPaused`), `RevealLine`, and
  `DebugSession` to follow a session (and drive it, unless `DriveDebugSession` is off).
- Hitbox Python: `PocketPyExecutor` is also an `IDebuggableExecutor`, and
  `PocketPyDebugSession.FromTask` shows a game's own `PythonTask` in the editor.
- Folding: arrows in the gutter, Ctrl+Shift+[ and Ctrl+Shift+], and a `…` that unfolds. Blocks
  come from a language's `IFoldingProvider`: `IndentationFoldingProvider` (Python, and the
  default) and `BracketFoldingProvider` (C#, with `#region`). Folded lines are left out of the text
  field, so the caret steps over them; folds move with edits above them and open when an edit,
  the caret or a debugger reaches inside. `ShowFolding`, `Fold`, `Unfold`, `ToggleFold`,
  `FoldAll`, `UnfoldAll`, `FoldingRanges`, `FoldedRanges`, `RestoreFolds` and `FoldsChanged`.
  The Code Editor window remembers each file's folds.
- Indent guides (`ShowIndentGuides`): a line at each level of indentation, brighter for the block
  the caret is in, coloured by `--hb-code-indent-guide` and `--hb-code-indent-guide-active`.
- Thin, rounded scroll bars in the editor's colours (`--hb-code-scrollbar-thumb` and its hover and
  active variants) for the editor, the console and the completion list.
- Two ways of colouring text, chosen with `CodeEditorElement.ColorizerMode`: recolouring glyphs
  as they are meshed (Unity 6000.5 and newer) and a rich-text overlay that works everywhere.
- JetBrains Mono (no ligatures) as the default code font, replaceable with the
  `--hb-code-font` USS property. Hard tabs are drawn as wide as `IndentOptions.TabSize` says.
- Diagnostics: `AnalysisScheduler` runs a language's `IDiagnosticProvider`s after typing pauses,
  on a worker thread where the provider allows it, drops answers about text that has since
  changed, and moves existing diagnostics along with edits. The editor underlines what they
  report, colours the line number, and shows the message when the pointer rests on an underline.
- `LexicalDiagnosticProvider`: unbalanced brackets, unclosed strings and comments, and stray
  characters for any language with a tokenizer. Python adds its indentation rules; C# reads
  conditional-compilation blocks without miscounting braces.
- `TokenKind.UnterminatedString`, coloured as a string unless a theme says otherwise.
- `FileDocumentSource`: a document stored in a file, written back in the encoding, with the
  byte order mark and with the line endings it was read with. Works in players.
- `CodeEditorElement.FitHeightToLines`, `FontSize` and `ScrollOffset`.
- Code Editor window (`Window > Hitbox > Code Editor`) for scripts and other text assets, and an
  **Open in Code Editor** button in the Inspector header of assets it can open.
- Unsaved text, caret, scroll position and folds are kept per file across script recompiles, Play
  mode and Editor restarts, in `UserSettings/Hitbox.Code/`.
- A warning with **Keep my edits** and **Reload from disk** when a file with unsaved edits is
  changed by another program; a file without unsaved edits reloads by itself.
- `CodeEditorHost`, `CodeBuffer` and `AssetFileSource` for building the same editing surface
  into other Editor tools.
- `[CodeField]` attribute: edit a serialized string as code in the Inspector.
- C#: errors and warnings from Unity's compiler are underlined in the script after a save.
- C#: optional in-Inspector script editing, switched on in Project Settings through the
  scripting define symbol `HITBOX_CODE_SCRIPT_INSPECTOR`. Unity's script Inspector is untouched
  unless it is on.
- Project Settings page (`Project > Hitbox Code`): colours, font size, colouring method,
  Inspector height, header button.
- `CodeConsoleElement`: an interactive console for Editor and runtime panels, with multi-line
  input, input history, output kept to a line limit, and the editor's colours.
- A **Run** button and a resizable console under the editor for languages that can run code;
  console input history is remembered between Editor sessions.
- Python with the Hitbox Python package installed (`Hitbox.Code.Python.PocketPy`): syntax
  checking by the interpreter's compiler as you type, running a script, and an interactive
  session, each in a VM of its own. Editor panels run code with the trusted profile and
  runtime panels with the restricted one, changeable through `PocketPyServices.OptionsFactory`.
- A progress bar with Cancel for a Python script that keeps running in the Editor.
- `PythonTraceback.FindLine` for reading the line out of a Python traceback.
- Completion: a list at the caret while a name is typed or on Ctrl+Space, driven by the
  keyboard or the mouse, in Editor and runtime panels. Entries come from the language's
  `ICompletionProvider`s; `WordListCompletionProvider` and `DocumentWordCompletionProvider`
  are built in, and Python and C# use them for keywords, built-in names and the names in the
  document.
- Python console completion from the live session (`PocketPyCompletionProvider`): its
  variables, and the members of a dotted name.
- C# checked as you type in the Unity Editor by a bundled .NET Compiler Platform 4.10
  (`Hitbox.Code.CSharp.Roslyn.Editor`), using the script's own assembly's language version and
  symbols. With **Know the whole project** on, every compile error is underlined as you type
  and members are completed after a dot. The compiler is packed into one Editor-only file whose
  contents are internal, so it cannot clash with other copies; `Tools~/Roslyn` rebuilds it.
- `ICodeServiceCollection.Remove`, for a service provider that replaces what a language
  contributed.
- The same coded message from two sources on the same line, such as a compiler error reported
  both as you type and after a save, is shown once.
- Samples: **Runtime Console** (an editor and a console in a runtime `UIDocument`) and
  **Custom Language** (JSON in two short files).
- Documentation pages in `Documentation~`.
