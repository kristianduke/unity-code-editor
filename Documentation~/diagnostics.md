# Diagnostics

The editor checks the text a moment after typing stops, underlines what the language's
diagnostic providers report, colours the line number, and shows the message when the pointer
rests on an underline. Python and C# report unbalanced brackets, unclosed strings and comments,
and stray characters without needing an interpreter or a compiler; Python also checks
indentation.

```csharp
editor.DiagnosticsChanged += e => status.text = e.Diagnostics.Count + " problems";
```

Set `ShowDiagnostics` to false (`show-diagnostics="false"` in UXML) for text that is not meant
to be a whole program. The underline colours are `--hb-code-error`, `--hb-code-warning`,
`--hb-code-info` and `--hb-code-hint`.

To check a document that no editor is showing, create an `AnalysisScheduler` for it and call
`Update` regularly, or `Flush` to wait for the answer.

---

[Contents](index.md)
