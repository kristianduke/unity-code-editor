using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Hitbox.Code.Roslyn
{
    /// <summary>
    /// Lists the names that could be written at a position, from the semantic model.
    /// </summary>
    /// <remarks>
    /// After a dot, the members of what is before it: a namespace's namespaces and types, a
    /// type name's static members, or an expression's instance members, extension methods
    /// included. Anywhere else, everything in scope. Accessibility is the compiler's own, so
    /// private members are offered only where they can be used.
    /// </remarks>
    internal static class Completer
    {
        #region Fields

        private const int MaxResults = 20000;

        private static readonly SymbolDisplayFormat DetailFormat = SymbolDisplayFormat.CSharpShortErrorMessageFormat;

        #endregion

        #region Methods

        public static bool Complete(SyntaxTree tree, SemanticModel model, int offset, List<RoslynCompletion> output, CancellationToken cancellation)
        {
            SourceText text = tree.GetText(cancellation);
            int caret = Math.Min(Math.Max(offset, 0), text.Length);
            int start = caret;

            while (start > 0 && IsWordCharacter(text[start - 1])) start--;

            SyntaxNode root = tree.GetRoot(cancellation);

            if (IsInCommentOrString(root, start)) return false;

            ImmutableArray<ISymbol> symbols;
            var instanceOnly = false;

            if (start > 0 && text[start - 1] == '.')
            {
                ExpressionSyntax target = FindTarget(root.FindToken(start - 1));

                if (target == null) return false;

                SymbolInfo info = model.GetSymbolInfo(target, cancellation);
                ISymbol symbol = info.Symbol ?? (info.CandidateSymbols.Length == 1 ? info.CandidateSymbols[0] : null);

                if (symbol is IAliasSymbol alias) symbol = alias.Target;

                if (symbol is INamespaceSymbol ns)
                {
                    symbols = model.LookupNamespacesAndTypes(start, ns);
                }
                else if (symbol is INamedTypeSymbol named)
                {
                    symbols = model.LookupStaticMembers(start, named);
                }
                else
                {
                    ITypeSymbol type = model.GetTypeInfo(target, cancellation).Type;

                    if (type == null || type.TypeKind == TypeKind.Error) return false;

                    symbols = model.LookupSymbols(start, type, includeReducedExtensionMethods: true);
                    instanceOnly = true;
                }
            }
            else
            {
                symbols = model.LookupSymbols(start);
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);

            foreach (ISymbol symbol in symbols)
            {
                if (cancellation.IsCancellationRequested) return false;
                if (!symbol.CanBeReferencedByName || string.IsNullOrEmpty(symbol.Name)) continue;

                // Through an instance: no static members, and no nested types.
                if (instanceOnly && (symbol is ITypeSymbol || (symbol.IsStatic && !IsExtension(symbol)))) continue;

                // Overloads are one entry.
                if (!seen.Add(symbol.Name)) continue;

                output.Add(new RoslynCompletion { Label = symbol.Name, Kind = KindOf(symbol), Detail = symbol.ToDisplayString(DetailFormat) });

                if (output.Count >= MaxResults) break;
            }

            return true;
        }

        private static ExpressionSyntax FindTarget(SyntaxToken dot)
        {
            if (!dot.IsKind(SyntaxKind.DotToken)) return null;

            switch (dot.Parent)
            {
                case MemberAccessExpressionSyntax access:
                    return access.Expression;

                case QualifiedNameSyntax qualified:
                    return qualified.Left;

                case MemberBindingExpressionSyntax binding:
                    for (SyntaxNode node = binding.Parent; node != null; node = node.Parent)
                    {
                        if (node is ConditionalAccessExpressionSyntax conditional && conditional.WhenNotNull.Span.Contains(binding.Span)) return conditional.Expression;
                    }

                    return null;

                default:
                    return null;
            }
        }

        private static bool IsInCommentOrString(SyntaxNode root, int position)
        {
            if (position <= 0) return false;

            int probe = position - 1;
            SyntaxTrivia trivia = root.FindTrivia(probe);

            if (trivia.Span.Start <= probe && probe < trivia.Span.End)
            {
                switch (trivia.Kind())
                {
                    case SyntaxKind.SingleLineCommentTrivia:
                    case SyntaxKind.MultiLineCommentTrivia:
                    case SyntaxKind.SingleLineDocumentationCommentTrivia:
                    case SyntaxKind.MultiLineDocumentationCommentTrivia:
                    case SyntaxKind.DisabledTextTrivia:
                        return true;
                }
            }

            SyntaxToken token = root.FindToken(probe);

            if (token.Span.Start < position && position < token.Span.End)
            {
                switch (token.Kind())
                {
                    case SyntaxKind.StringLiteralToken:
                    case SyntaxKind.CharacterLiteralToken:
                    case SyntaxKind.InterpolatedStringTextToken:
                    case SyntaxKind.SingleLineRawStringLiteralToken:
                    case SyntaxKind.MultiLineRawStringLiteralToken:
                    case SyntaxKind.Utf8StringLiteralToken:
                        return true;
                }
            }

            return false;
        }

        private static bool IsExtension(ISymbol symbol)
        {
            return symbol is IMethodSymbol method && (method.MethodKind == MethodKind.ReducedExtension || method.IsExtensionMethod);
        }

        private static int KindOf(ISymbol symbol)
        {
            if (symbol is IAliasSymbol alias) symbol = alias.Target;

            switch (symbol)
            {
                case ITypeSymbol _:
                    return RoslynCompletionKind.Type;

                case INamespaceSymbol _:
                    return RoslynCompletionKind.Namespace;

                case IMethodSymbol _:
                    return RoslynCompletionKind.Method;

                case IPropertySymbol _:
                case IEventSymbol _:
                    return RoslynCompletionKind.Property;

                case IFieldSymbol field:
                    return field.IsConst || field.ContainingType?.TypeKind == TypeKind.Enum ? RoslynCompletionKind.Constant : RoslynCompletionKind.Field;

                default:
                    return RoslynCompletionKind.Variable;
            }
        }

        private static bool IsWordCharacter(char character)
        {
            return character == '_' || char.IsLetterOrDigit(character);
        }

        #endregion
    }
}
