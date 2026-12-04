# Getting started

## Requirements

- Unity 6.0 (6000.0) or newer. Tested on 6000.0.85f2, 6000.3.30f1, 6000.5.8f1 and 6000.6.5f1.
- Desktop keyboard and mouse. See [Limitations](limitations.md).
- Nothing else. Checking and running Python is added when the separate Hitbox Python package
  (`com.hitbox.python`) is in the project; without it Python is still coloured, indented and
  checked for brackets, strings and indentation.

## In the Unity Editor

Select a C# script or a `.py` file in the Project window and press **Open in Code Editor** at
the top of its Inspector, or use `Window > Hitbox > Code Editor`. Edit, then press Ctrl+S
(Cmd+S) to save. See [In the Unity Editor](unity-editor.md).

To edit a string field as code in an Inspector, mark it:

```csharp
[CodeField("python")] public string onInteract;
```

## In your own UI

From C#:

```csharp
using Hitbox.Code;

var editor = new CodeEditorElement { Text = source, LanguageId = "python" };

root.Add(editor);
```

From UXML:

```xml
<ui:UXML xmlns:ui="UnityEngine.UIElements" xmlns:hb="Hitbox.Code">
    <hb:CodeEditorElement language="csharp" />
    <hb:CodeConsoleElement language="python" />
</ui:UXML>
```

This is the same in an Editor window and in a runtime `UIDocument`. The editor fills the space
its parent gives it, so give the parent a size. See [The editor element](editor-element.md).

A script that uses these types from an assembly definition needs a reference to `Hitbox.Code`.

## Samples

Import them from the Package Manager: select Hitbox Code, open **Samples**, and press
**Import**.

- **Runtime Console** is a scene with an editor and a console in a runtime `UIDocument`. With
  Hitbox Python installed it runs the Python in the editor and takes statements at a prompt.
- **Custom Language** adds JSON to the editor in two short files, as a starting point for a
  language of your own.

---

[Contents](index.md)
