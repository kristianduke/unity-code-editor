using System.Runtime.CompilerServices;

// The language assemblies (Hitbox.Code.Python, Hitbox.Code.CSharp) are deliberately absent: they are
// the worked example of adding a language, so they may only use what a third party could use.
[assembly: InternalsVisibleTo("Hitbox.Code.Editor")]
[assembly: InternalsVisibleTo("Hitbox.Code.Tests.Editor")]
