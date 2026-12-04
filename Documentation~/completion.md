# Completion

While a name is typed the editor lists what it could be: the language's keywords and built-in
names, and every name already in the document. Up and Down move through the list, Enter or
Tab puts the highlighted entry in, Escape closes it, and Ctrl+Space opens it at any time.
Matching ignores capitals and also finds letters in order, so `gcomp` finds `GetComponent`.
Nothing is offered inside comments and strings.

`AutoComplete = false` (`auto-complete="false"` in UXML) leaves only Ctrl+Space.
`AcceptCompletionWithEnter = false` leaves Enter alone, for places where Enter means something
else; the console's prompt is set up that way, so there Tab completes and Enter runs.

A language adds its own entries by offering an `ICompletionProvider` from
`ICodeLanguage.Contribute`. A provider returns everything that could go at the caret and the
editor does the matching. It says whether it may run on a worker thread, and which characters
(a dot, usually) should open the list by themselves. `WordListCompletionProvider` and
`DocumentWordCompletionProvider` are the two built-in ones:

```csharp
services.Add<ICompletionProvider>(new WordListCompletionProvider(myKeywords, CompletionKind.Keyword));
services.Add<ICompletionProvider>(new DocumentWordCompletionProvider());
```

---

[Contents](index.md)
