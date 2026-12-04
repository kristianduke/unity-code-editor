# Hitbox Code

A code editor element for UI Toolkit that works in Editor windows, Inspectors and runtime
`UIDocument`s: syntax colouring, line numbers, checking as you type, auto-indent, completion
and an interactive console. Python and C# are included, and other languages are added through
a small set of interfaces.

## Requirements

- Unity 6.0 (6000.0) or newer. Tested on 6000.0.85f2, 6000.3.30f1, 6000.5.8f1 and 6000.6.5f1.
- Desktop keyboard and mouse. Touch keyboards and WebGL input are not supported yet.

Checking and running Python needs the separate Hitbox Python package (`com.hitbox.python`).
Without it Python is still coloured, indented and checked for brackets, strings and
indentation.

## Installing

In the Package Manager, choose **+ > Install package from git URL** and enter:

```
https://github.com/kristianduke/unity-code-editor.git
```

or add it to `Packages/manifest.json`, with a tag to pin a version:

```json
"com.hitbox.code": "https://github.com/kristianduke/unity-code-editor.git#v0.1.0"
```

## Quick start

In the Unity Editor, select a script or a `.py` file and press **Open in Code Editor** at the
top of its Inspector, or use `Window > Hitbox > Code Editor`.

In your own UI, in an Editor window or a runtime `UIDocument` alike:

```csharp
var editor = new CodeEditorElement { Text = source, LanguageId = "python" };

root.Add(editor);
```

```xml
<Hitbox.Code.CodeEditorElement language="csharp" />
<Hitbox.Code.CodeConsoleElement language="python" />
```

To edit a string field as code in an Inspector:

```csharp
[CodeField("python")] public string onInteract;
```

## Documentation

The pages are in the package's `Documentation~` folder, starting at `index.md`:

- Getting started
- The editor element: properties, UXML attributes, keys, colours and fonts
- Diagnostics
- Completion
- Console
- In the Unity Editor: the Code Editor window, script fields, settings
- Python
- Adding a language
- Limitations

Two samples can be imported from the Package Manager: **Runtime Console**, an editor and a
console in a runtime `UIDocument`, and **Custom Language**, which adds JSON in two short files.

## Licence

MIT; see `LICENSE.md`. Bundled third-party components (the JetBrains Mono font, and the .NET
Compiler Platform with the .NET libraries it needs) keep their own licences, reproduced in full in
`Third-Party Notices.txt`.
