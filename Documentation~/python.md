# Python

The Python support that needs an interpreter lives in the `Hitbox.Code.Python.PocketPy`
assembly, which is compiled only when `com.hitbox.python` is in the project. It adds three
services to the Python language, so every editor and console showing Python gets them:

- `PocketPyDiagnostics` compiles the text, without running it, after typing pauses, and
  underlines the line the compiler stops at. The interpreter reports one mistake at a time and
  only its line; the bracket, string and indentation checks that mark the exact place still
  run first, and the compiler is not asked while they have something to report.
- `PocketPyExecutor` runs a script in a VM created for that run and destroyed after it.
- `PocketPyReplSession` is an interactive session with a VM of its own. Neither touches the
  VM your game uses.
- `PocketPyCompletionProvider` completes from what a console's session actually holds: its
  variables, and after a dot the members of what is named before it (`math.` lists `sqrt`).
  Only a plain dotted name is looked up, never a call. It has nothing to offer in an editor
  showing a file, where no session has run anything.

**What a script may do.** Code run from a panel of the Unity Editor gets the trusted profile,
like the project's own scripts. Code run from a runtime panel (in a player, or in Play mode)
gets Hitbox Python's restricted profile with its time and memory limits. To decide otherwise:

```csharp
PocketPyServices.OptionsFactory = context =>
{
    PythonVMOptions options = PythonVMOptions.Sandboxed(PythonPermission.Log);
    options.Limits.CallBudgetMs = 2000;
    return options;
};
```

The restricted profile is hardening, not a security boundary; see the Hitbox Python
documentation for what it does and does not promise before running scripts from strangers.

**Scripts that do not stop.** A script runs on the main thread. In the Unity Editor a script
that has run for most of a second gets a progress bar with a Cancel button. In a player, the
VM's `CallBudgetMs` is what ends it, or your own `PocketPyServices.Tick`, which is called a
few times a second while a script runs and stops it by returning true.

The interpreter destroys every VM when scripts are recompiled and when Play mode starts or
stops, so a console's variables do not survive those; the console says so the next time it is
used.

---

[Contents](index.md)
