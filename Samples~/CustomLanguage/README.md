# Custom Language sample

Adds JSON to the code editor in two short files, using only the package's public interfaces.

- `JsonTokenizer.cs` splits a line into coloured tokens. This is the one thing a language must
  provide.
- `JsonLanguage.cs` names the language, claims the `.json` extension, hands the editor its
  services and registers itself.

To try it, select `Example.json` in the Project window and press **Open in Code Editor** at the
top of the Inspector. Remove a closing bracket or a quote to see the mistake underlined.

To start a language of your own, copy the two files, rename the types, and change the id,
the extension and the tokenizer.
