# Adding a language

Implement `ICodeLanguage` and `ILineTokenizer`, then register the language once:

```csharp
CodeLanguageRegistry.Register(new MyLanguage());
```

Every other service (diagnostics, indentation, completion, execution) is optional and is added
from `ICodeLanguage.Contribute`.

For diagnostics, the quickest start is the built-in lexical checks, which need only the
tokenizer:

```csharp
public void Contribute(CodeSessionContext context, ICodeServiceCollection services)
{
    services.Add<ILineTokenizer>(MyTokenizer.Instance);
    services.Add<IDiagnosticProvider>(new LexicalDiagnosticProvider(MyTokenizer.Instance, Configuration));
}
```

Subclass `LexicalDiagnosticProvider` to add rules of your own, or implement
`IDiagnosticProvider` directly for anything that parses. A provider is ordinary synchronous
code: it says whether it may run on a worker thread and how long to wait after an edit, and
the editor does the scheduling. Add a new provider instance for each session.

## The services a language can offer

Each is added from `Contribute` with `services.Add<T>(...)`. Only the first is required.

| Service | What the editor does with it |
|---|---|
| `ILineTokenizer` | Colours the text, one line at a time. |
| `IDiagnosticProvider` | Underlines what it reports. Several may be added; all are run. |
| `IDiagnosticPublisher` | The same, for results that arrive by themselves, such as a compiler's. |
| `IIndentationService` | Decides the indent of a new line. |
| `IFoldingProvider` | Says which blocks can fold. `IndentationFoldingProvider` and `BracketFoldingProvider` are built in; without one, indentation is used. |
| `ICompletionProvider` | Offers entries for the completion list. Several may be added. |
| `IScriptExecutor` | Runs a whole script. Enables **Run** in the Code Editor window. |
| `IReplSession` | Runs statements one at a time. Gives the console its prompt. |

A service that is `IDisposable` is disposed with the editor's session.

## Extending a language from another assembly

`CodeLanguageRegistry.AddServiceProvider(languageId, provider)` adds services to a language
that is registered elsewhere. That is how the Python interpreter support joins the Python
language only when the interpreter's package is installed, and it is the way to add, say, your
own completion entries to C# or Python without changing them.

## A worked example

The **Custom Language** sample (Package Manager, Hitbox Code, Samples) adds JSON in two short
files and is meant to be copied.

---

[Contents](index.md)
