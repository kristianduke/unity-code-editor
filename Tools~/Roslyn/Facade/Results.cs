namespace Hitbox.Code.Roslyn
{
    /// <summary>Versions of what is inside the DLL.</summary>
    public static class RoslynInfo
    {
        /// <summary>The version of Roslyn merged into the DLL.</summary>
        public const string RoslynVersion = "4.10.0";

        /// <summary>The version of this facade. Changes when its public surface changes.</summary>
        public const string FacadeVersion = "0.1.0";
    }

    /// <summary>How serious a <see cref="RoslynDiagnostic"/> is. The same numbers as Roslyn's own.</summary>
    public static class RoslynSeverity
    {
        public const int Hidden = 0;
        public const int Info = 1;
        public const int Warning = 2;
        public const int Error = 3;
    }

    /// <summary>One message from the compiler, placed in the text.</summary>
    public struct RoslynDiagnostic
    {
        /// <summary>Offset of the first character marked.</summary>
        public int Start;

        /// <summary>Number of characters marked. May be zero, as for a missing semicolon.</summary>
        public int Length;

        /// <summary>One of the <see cref="RoslynSeverity"/> values.</summary>
        public int Severity;

        /// <summary>The compiler's code for the message, such as <c>CS0103</c>.</summary>
        public string Id;

        public string Message;
    }

    /// <summary>What a <see cref="RoslynSpan"/> is, for colouring.</summary>
    public static class RoslynSpanKind
    {
        public const int Keyword = 1;
        public const int Identifier = 2;
        public const int Type = 3;
        public const int Method = 4;
        public const int String = 5;
        public const int Number = 6;
        public const int Comment = 7;
        public const int Operator = 8;
        public const int Punctuation = 9;
        public const int Preprocessor = 10;

        /// <summary>Code switched off by <c>#if</c>.</summary>
        public const int ExcludedCode = 11;

        public const int Namespace = 12;

        /// <summary>A property or an event.</summary>
        public const int Property = 13;

        public const int Field = 14;

        /// <summary>A local variable or a parameter.</summary>
        public const int Variable = 15;

        /// <summary>A member of an enum, or a constant.</summary>
        public const int Constant = 16;
    }

    /// <summary>A coloured piece of the text.</summary>
    public struct RoslynSpan
    {
        public int Start;
        public int Length;

        /// <summary>One of the <see cref="RoslynSpanKind"/> values.</summary>
        public int Kind;
    }

    /// <summary>What a <see cref="RoslynCompletion"/> names.</summary>
    public static class RoslynCompletionKind
    {
        /// <summary>A local variable or a parameter.</summary>
        public const int Variable = 1;

        public const int Method = 2;
        public const int Type = 3;
        public const int Namespace = 4;

        /// <summary>A property or an event.</summary>
        public const int Property = 5;

        public const int Field = 6;

        /// <summary>A member of an enum, or a constant.</summary>
        public const int Constant = 7;
    }

    /// <summary>A name that could be written at a position.</summary>
    public struct RoslynCompletion
    {
        public string Label;

        /// <summary>One of the <see cref="RoslynCompletionKind"/> values.</summary>
        public int Kind;

        /// <summary>A short description, such as a method's signature.</summary>
        public string Detail;
    }
}
