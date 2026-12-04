using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Compilation;

namespace Hitbox.Code.CSharp.Roslyn.Editor
{
    /// <summary>
    /// What Unity compiles a script with: its assembly's language version, defined symbols,
    /// references and other source files.
    /// </summary>
    internal sealed class RoslynProject
    {
        #region Fields

        // The language version Unity's compiler uses when the options do not say.
        private const string DefaultLanguageVersion = "9.0";

        private static Assembly[] _assemblies;

        #endregion

        #region Properties

        /// <summary>Name of the assembly, such as <c>Assembly-CSharp</c>.</summary>
        public string AssemblyName { get; private set; }

        /// <summary>Such as <c>"9.0"</c>.</summary>
        public string LanguageVersion { get; private set; }

        public string[] Defines { get; private set; }

        /// <summary>Full paths of every referenced assembly, framework included. Empty for a script in no assembly.</summary>
        public string[] References { get; private set; }

        /// <summary>Full paths of the assembly's other source files.</summary>
        public string[] OtherSources { get; private set; }

        public bool AllowUnsafe { get; private set; }

        /// <summary>False for a script Unity does not compile, which can be parsed but not built.</summary>
        public bool CanBuild => References.Length > 0;

        #endregion

        #region Methods

        /// <summary>
        /// The project the script at <paramref name="assetPath"/> belongs to. For a script in no
        /// assembly, such as one in a folder Unity ignores, only the language version and the
        /// Editor's defined symbols. Main thread only.
        /// </summary>
        public static RoslynProject Find(string assetPath)
        {
            string path = Normalize(assetPath);

            if (!string.IsNullOrEmpty(path))
            {
                // The list is the same until scripts are recompiled, which reloads the domain.
                _assemblies ??= CompilationPipeline.GetAssemblies(AssembliesType.Editor);

                foreach (Assembly assembly in _assemblies)
                {
                    if (Array.IndexOf(assembly.sourceFiles, path) >= 0) return FromAssembly(assembly, path);
                }
            }

            return new RoslynProject
            {
                AssemblyName = "Script",
                LanguageVersion = DefaultLanguageVersion,
                Defines = EditorUserBuildSettings.activeScriptCompilationDefines ?? Array.Empty<string>(),
                References = Array.Empty<string>(),
                OtherSources = Array.Empty<string>()
            };
        }

        private static RoslynProject FromAssembly(Assembly assembly, string path)
        {
            var references = new List<string>(assembly.allReferences.Length);

            foreach (string reference in assembly.allReferences) references.Add(Path.GetFullPath(reference));

            var others = new List<string>(assembly.sourceFiles.Length);

            foreach (string source in assembly.sourceFiles)
            {
                if (source != path) others.Add(Path.GetFullPath(source));
            }

            string version = assembly.compilerOptions.LanguageVersion;

            return new RoslynProject
            {
                AssemblyName = assembly.name,
                LanguageVersion = string.IsNullOrEmpty(version) ? DefaultLanguageVersion : version,
                Defines = assembly.defines ?? Array.Empty<string>(),
                References = references.ToArray(),
                OtherSources = others.ToArray(),
                AllowUnsafe = assembly.compilerOptions.AllowUnsafeCode
            };
        }

        private static string Normalize(string assetPath)
        {
            return string.IsNullOrEmpty(assetPath) ? null : assetPath.Replace('\\', '/');
        }

        #endregion
    }
}
