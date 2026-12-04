# Console

`CodeConsoleElement` is the console on its own, for Editor and runtime panels alike: an output
pane and, for a language with an interactive session, a prompt.

```csharp
var console = new CodeConsoleElement { LanguageId = "python" };
root.Add(console);

console.Write(OutputStream.Out, "Ready.");        // it is an IExecutionSink
console.Submitted += (input, result) => { /* save console.History, react to errors */ };
```

In UXML it is `<Hitbox.Code.CodeConsoleElement language="python" />`. The session comes from
the language (any `IReplSession` it offers) and lasts while the console is in a panel; assign
`Session` to supply and own one yourself. `ShowInput = false` leaves only the output pane, for
showing what an `IScriptExecutor` prints. `MaxLines` bounds how much output is kept. The
console takes its colours from the same USS properties as the editor.

Input runs on the main thread, and the panel does not redraw until it has finished. What
stops input that never finishes is up to the session.

## Properties and UXML attributes

| Property | UXML attribute | Default | What it does |
|---|---|---|---|
| `LanguageId` | `language` | none | The language of the prompt. Its interactive session, if it has one, runs the input. |
| `ShowInput` | `show-input` | true | Shows the prompt. Off leaves an output pane. |
| `LightTheme` | `light-theme` | false | Uses the built-in light colours. |
| `FontSize` | `font-size` | 0 | Font size in pixels. 0 leaves it to `--hb-code-font-size`. |
| `MaxLines` | `max-lines` | 2000 | How many lines of output are kept. |
| `MaxInputLines` | `max-input-lines` | 12 | How tall the prompt may grow before it scrolls. |

Only from code: `Session`, `Input` (the prompt's own `CodeEditorElement`), `History`,
`MaxHistory`, and the methods `Write`, `Report`, `Submit`, `ClearOutput`, `ResetSession`,
`SetHistory`, `GetTranscript` and `FocusInput`.

## Keyboard

| Key | Action |
|---|---|
| Enter | Runs the input. Starts a new line instead while a block or a bracket is still open. |
| Shift+Enter | Always starts a new line. |
| Ctrl+Enter | Always runs the input. |
| Up, Down | On the first or last line of the input: earlier and later inputs. |
| Tab | Puts in the highlighted completion. |
| Escape | Closes the completion list, or empties the input. |
| Ctrl+L | Empties the output. |

---

[Contents](index.md)
