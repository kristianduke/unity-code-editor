# Limitations

- **Input.** The editor is built for a desktop keyboard and mouse. On-screen keyboards on
  mobile devices and keyboard input in WebGL players are not supported. The package's
  assemblies still compile for every build target.
- **Size of text.** The editor is meant for scripts. It is developed against files of several
  thousand lines and has not been tuned for files far larger than that.
- **Fonts.** Use a monospaced font. Columns, the underlines and the completion list are
  placed by character width.
- **C#.** C# is coloured from the text alone. In the Unity Editor a script is checked by the
  bundled compiler as it is typed: its syntax by default, and every compile error with
  **Know the whole project** on. Warnings appear only after a save. Completion of members after
  a dot needs **Know the whole project**; otherwise it offers keywords and the names already
  in the file. C# in a runtime panel or a script field is checked only for unbalanced
  brackets and unfinished strings and comments.
- **Python.** The interpreter reports one mistake at a time, and only its line. Completion
  after a dot is available at a console prompt, from the live session; in a file it offers
  keywords, built-in names and the names already in the file.
- **Running code.** A script runs on the main thread and the UI does not redraw until it has
  finished. What ends a script that does not stop is the interpreter's time limit, or in the
  Unity Editor the Cancel button on the progress bar.
- **Undo.** The editor has its own undo history, separate from Unity's Edit > Undo, and it
  does not survive a script recompile.

---

[Contents](index.md)
