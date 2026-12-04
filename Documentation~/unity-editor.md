# In the Unity Editor

**Code Editor window.** `Window > Hitbox > Code Editor` edits any text asset in a language the
package knows. Select a script or a `.py` file first, or use the **Open in Code Editor** button
that the package adds to the header of such an asset's Inspector. Each file gets its own window.
Ctrl+S (Cmd+S) saves the file; saving a script makes Unity recompile as usual.

What you have typed is not lost to a recompile, to entering Play mode, or to closing the
window. Unsaved text, the caret and the scroll position are kept per file in
`UserSettings/Hitbox.Code/` and come back when the file is shown again; only the undo history
does not survive a recompile. If another program changes a file that has unsaved edits here,
the window says so and offers **Keep my edits** or **Reload from disk**; with no unsaved edits
it simply shows the new text.

A file is written back in the encoding and with the line endings it was read with.

**C# compiler messages.** After a save, the errors and warnings Unity's compiler reports for a
script are underlined in it, with the same messages as the Console.

**C# as you type.** Between saves, a script is checked by a C# compiler bundled with the
package (the .NET Compiler Platform, the same version Unity compiles with), using the
language version and scripting symbols of the script's own assembly. Mistakes in syntax are
underlined as you type, with the compiler's own messages and codes.

Under `Project Settings > Hitbox Code`, **Know the whole project** goes further: the
compiler reads the rest of the script's assembly and everything it references, so every
compile error (an unknown name, a wrong type, a missing argument) is underlined as you type,
and after a dot the completion list offers the members of the type before it, such as
`transform.` offering `Rotate`. The first check after a script is opened then takes a few
seconds, and each open script holds its assembly in memory, so it is off by default.
Warnings are always left to the compile after a save, where they follow your project's
settings. **Check scripts as you type** turns all of this off, leaving the checks for
brackets, strings and comments.

The bundled compiler runs only in the Unity Editor and is never part of a player build. It
is packed into one file whose contents are hidden from every other assembly, so it does not
clash with other packages that bring their own copy of the compiler or its libraries.

**Running code and the console.** For a language that can run code, the editor's bar has a
**Run** button (F5 in the Code Editor window) and a **Console** switch. Run executes the text
as it is in the editor, saved or not, and shows what it prints in the console under the
editor; an error puts the caret on the line it happened on. The console is also a prompt:
type a statement and press Enter. Enter starts a new line instead while a block or a bracket
is still open, Shift+Enter always starts a new line, Ctrl+Enter always runs, Up and Down
bring back earlier inputs (they are remembered between Editor sessions), Escape empties the
input and Ctrl+L empties the output. Drag the line above the console to resize it.

**Python.** With the Hitbox Python package (`com.hitbox.python`) installed, Python files get
all of the above with nothing to set up: the interpreter's own compiler checks the text as
you type, Run executes the file, and the console is an interactive Python prompt. Without
that package Python is still coloured, indented and checked for brackets, strings and
indentation; there is just nothing to run it with. See [Python](python.md).

**Script fields.** Mark a serialized string to edit it as code in the Inspector:

```csharp
[CodeField("python")] public string onInteract;
[CodeField("csharp", MinLines = 2, MaxLines = 8)] public string condition;
```

**Editing scripts in the Inspector.** Off by default, so that Unity's own script Inspector is
left alone. `Project Settings > Hitbox Code > Edit scripts in the Inspector` turns it on by
adding the scripting define symbol `HITBOX_CODE_SCRIPT_INSPECTOR` to the current platform's
Player settings, which recompiles scripts and, being a project setting, reaches everyone who
shares the project. Turn it off in the same place to remove the symbol and get Unity's
Inspector back.

**Settings.** `Project Settings > Hitbox Code` sets the colours, font size, colouring method
and the height of editors shown in Inspectors. Apart from the switch above these are per user
and are not stored with the project.

**In your own tools.** `CodeEditorHost` is the editor with its toolbar and conflict banner;
give it an `AssetFileSource` (or any `ICodeDocumentSource`) and add it to a window.
`CodeEditorHost.CreateForInspector` sizes one for an Inspector. `CodeEditorWindow.Open(path,
line)` opens the window from code. `FileDocumentSource` reads and writes any file on disk and
also works in a player.

---

[Contents](index.md)
