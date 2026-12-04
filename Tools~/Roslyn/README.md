# Hitbox.Code.Roslyn.dll

`Editor/CSharp.Roslyn/Plugins/Hitbox.Code.Roslyn.dll` is built from this folder. It is the
.NET Compiler Platform (Roslyn) 4.10.0 and its dependencies, merged into one assembly with the
small facade in `Facade/`. Only the facade's types (`Hitbox.Code.Roslyn.*`) are public; Roslyn
and the `System.*` libraries it needs are internal to the DLL.

That is what keeps it from clashing with anything else in a project. Another package, or the
Unity Editor itself, may load its own Roslyn, `System.Collections.Immutable` or
`System.Reflection.Metadata`, of the same or another version; nothing in this DLL has a public
name that could collide with theirs. It references only `netstandard`.

The DLL is marked for the Editor only and is never part of a player build.

## Rebuilding

Needs the .NET SDK 6 or newer and access to nuget.org.

```
dotnet msbuild Build.proj
```

`Build.proj` is an MSBuild project rather than a script, so the package ships no executable
files. ILRepack is a .NET Framework program, so the merge runs on Windows (or under Mono). To
build somewhere other than the package, add `-p:OutputDll=<path>`.

- `Facade/` is the facade's source. Its public surface uses only plain types.
- `Facade/packages.lock.json` and `Merge/packages.lock.json` pin every package, by version and
  content hash. The build restores in locked mode, so a package that differs from the one
  recorded fails the build.
- `Merge/` exists only to restore ILRepack 2.0.34, the tool that merges the assemblies. It is
  not redistributed.
- `Hitbox.Code.Roslyn.dll.sha256` records the hash of the last build.

To move to another Roslyn version, change the version in `Facade/Hitbox.Code.Roslyn.csproj`
and `RoslynInfo.RoslynVersion`, delete `Facade/packages.lock.json`, run
`dotnet restore Facade/Hitbox.Code.Roslyn.csproj` once to record a new lock file, then build.
Keep `Third-Party Notices.txt` in step with what the DLL contains.
