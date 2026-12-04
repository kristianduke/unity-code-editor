# Runtime Console sample

A code editor and an interactive console in a runtime `UIDocument`.

Open `RuntimeConsole.unity` and press Play.

- `RuntimeConsole.uxml` places a `CodeEditorElement` and a `CodeConsoleElement` like any
  other element.
- `RuntimeConsoleSample.cs` wires the buttons: the language tabs, Run and the theme.

With the Hitbox Python package installed, **Run** executes the Python in the editor and the
prompt under it takes statements one at a time. Without that package the sample still shows
the editor, with colouring, checks and completion, and says that running is unavailable.

The elements work with desktop keyboard and mouse input.
