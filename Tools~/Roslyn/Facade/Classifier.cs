using System;
using System.Collections.Generic;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Hitbox.Code.Roslyn
{
    /// <summary>
    /// Colours tokens from the syntax tree, and names from what they refer to when a semantic
    /// model is at hand.
    /// </summary>
    /// <remarks>
    /// Roslyn's own classifier lives in its Workspaces layer, which brings far more with it
    /// than a code editor needs; this covers the same ground for colouring.
    /// </remarks>
    internal static class Classifier
    {
        #region Methods

        public static void Classify(SyntaxTree tree, SemanticModel model, int start, int length, List<RoslynSpan> output, CancellationToken cancellation)
        {
            SyntaxNode root = tree.GetRoot(cancellation);
            int end = root.FullSpan.End;
            int from = Math.Min(Math.Max(start, 0), end);
            int to = Math.Min(Math.Max(from + Math.Max(length, 0), from), end);
            TextSpan span = TextSpan.FromBounds(from, to);

            foreach (SyntaxToken token in root.DescendantTokens(span))
            {
                if (cancellation.IsCancellationRequested) return;

                AddTrivia(token.LeadingTrivia, span, output);

                if (token.Span.Length > 0 && token.Span.IntersectsWith(span))
                {
                    int kind = ClassifyToken(token, model, cancellation);

                    if (kind != 0) output.Add(new RoslynSpan { Start = token.Span.Start, Length = token.Span.Length, Kind = kind });
                }

                AddTrivia(token.TrailingTrivia, span, output);
            }
        }

        private static void AddTrivia(SyntaxTriviaList list, TextSpan span, List<RoslynSpan> output)
        {
            foreach (SyntaxTrivia trivia in list)
            {
                if (trivia.Span.Length == 0 || !trivia.Span.IntersectsWith(span)) continue;

                int kind;

                switch (trivia.Kind())
                {
                    case SyntaxKind.SingleLineCommentTrivia:
                    case SyntaxKind.MultiLineCommentTrivia:
                    case SyntaxKind.SingleLineDocumentationCommentTrivia:
                    case SyntaxKind.MultiLineDocumentationCommentTrivia:
                        kind = RoslynSpanKind.Comment;
                        break;

                    case SyntaxKind.DisabledTextTrivia:
                        kind = RoslynSpanKind.ExcludedCode;
                        break;

                    default:
                        if (!trivia.IsDirective) continue;

                        kind = RoslynSpanKind.Preprocessor;
                        break;
                }

                output.Add(new RoslynSpan { Start = trivia.Span.Start, Length = trivia.Span.Length, Kind = kind });
            }
        }

        private static int ClassifyToken(SyntaxToken token, SemanticModel model, CancellationToken cancellation)
        {
            SyntaxKind kind = token.Kind();

            if (SyntaxFacts.IsKeywordKind(kind)) return RoslynSpanKind.Keyword;

            switch (kind)
            {
                case SyntaxKind.IdentifierToken:
                    return ClassifyIdentifier(token, model, cancellation);

                case SyntaxKind.NumericLiteralToken:
                    return RoslynSpanKind.Number;

                case SyntaxKind.StringLiteralToken:
                case SyntaxKind.CharacterLiteralToken:
                case SyntaxKind.InterpolatedStringStartToken:
                case SyntaxKind.InterpolatedVerbatimStringStartToken:
                case SyntaxKind.InterpolatedStringTextToken:
                case SyntaxKind.InterpolatedStringEndToken:
                case SyntaxKind.SingleLineRawStringLiteralToken:
                case SyntaxKind.MultiLineRawStringLiteralToken:
                case SyntaxKind.InterpolatedSingleLineRawStringStartToken:
                case SyntaxKind.InterpolatedMultiLineRawStringStartToken:
                case SyntaxKind.InterpolatedRawStringEndToken:
                case SyntaxKind.Utf8StringLiteralToken:
                case SyntaxKind.Utf8SingleLineRawStringLiteralToken:
                case SyntaxKind.Utf8MultiLineRawStringLiteralToken:
                    return RoslynSpanKind.String;

                case SyntaxKind.OpenBraceToken:
                case SyntaxKind.CloseBraceToken:
                case SyntaxKind.OpenParenToken:
                case SyntaxKind.CloseParenToken:
                case SyntaxKind.OpenBracketToken:
                case SyntaxKind.CloseBracketToken:
                case SyntaxKind.SemicolonToken:
                case SyntaxKind.CommaToken:
                case SyntaxKind.DotToken:
                    return RoslynSpanKind.Punctuation;
            }

            return SyntaxFacts.IsPunctuation(kind) ? RoslynSpanKind.Operator : 0;
        }

        private static int ClassifyIdentifier(SyntaxToken token, SemanticModel model, CancellationToken cancellation)
        {
            SyntaxNode parent = token.Parent;

            if (model != null && parent != null)
            {
                ISymbol symbol;

                if (parent is SimpleNameSyntax)
                {
                    SymbolInfo info = model.GetSymbolInfo(parent, cancellation);

                    symbol = info.Symbol ?? (info.CandidateSymbols.Length > 0 ? info.CandidateSymbols[0] : null);
                }
                else
                {
                    symbol = model.GetDeclaredSymbol(parent, cancellation);
                }

                int fromSymbol = FromSymbol(symbol);

                if (fromSymbol != 0) return fromSymbol;
            }

            return FromSyntax(token, parent);
        }

        private static int FromSymbol(ISymbol symbol)
        {
            if (symbol is IAliasSymbol alias) symbol = alias.Target;

            switch (symbol)
            {
                case null:
                    return 0;

                case ITypeSymbol _:
                    return RoslynSpanKind.Type;

                case INamespaceSymbol _:
                    return RoslynSpanKind.Namespace;

                case IMethodSymbol method:
                    // A constructor's name is its type's name.
                    return method.MethodKind == MethodKind.Constructor || method.MethodKind == MethodKind.StaticConstructor || method.MethodKind == MethodKind.Destructor
                        ? RoslynSpanKind.Type
                        : RoslynSpanKind.Method;

                case IPropertySymbol _:
                case IEventSymbol _:
                    return RoslynSpanKind.Property;

                case IFieldSymbol field:
                    return field.IsConst || field.ContainingType?.TypeKind == TypeKind.Enum ? RoslynSpanKind.Constant : RoslynSpanKind.Field;

                case ILocalSymbol _:
                case IParameterSymbol _:
                case IRangeVariableSymbol _:
                    return RoslynSpanKind.Variable;

                default:
                    return RoslynSpanKind.Identifier;
            }
        }

        // Without a semantic model: what the name is, judged by where it stands.
        private static int FromSyntax(SyntaxToken token, SyntaxNode parent)
        {
            switch (parent)
            {
                case BaseTypeDeclarationSyntax _:
                case DelegateDeclarationSyntax _:
                case TypeParameterSyntax _:
                case ConstructorDeclarationSyntax _:
                case DestructorDeclarationSyntax _:
                    return RoslynSpanKind.Type;

                case MethodDeclarationSyntax _:
                case LocalFunctionStatementSyntax _:
                    return RoslynSpanKind.Method;

                case PropertyDeclarationSyntax _:
                case EventDeclarationSyntax _:
                    return RoslynSpanKind.Property;

                case EnumMemberDeclarationSyntax _:
                    return RoslynSpanKind.Constant;

                case ParameterSyntax _:
                    return RoslynSpanKind.Variable;

                case VariableDeclaratorSyntax declarator:
                    switch (declarator.Parent?.Parent)
                    {
                        case FieldDeclarationSyntax field:
                            return field.Modifiers.Any(SyntaxKind.ConstKeyword) ? RoslynSpanKind.Constant : RoslynSpanKind.Field;

                        case EventFieldDeclarationSyntax _:
                            return RoslynSpanKind.Property;

                        default:
                            return RoslynSpanKind.Variable;
                    }

                case SimpleNameSyntax name:
                    return FromName(name);

                default:
                    return RoslynSpanKind.Identifier;
            }
        }

        private static int FromName(SimpleNameSyntax name)
        {
            if (SyntaxFacts.IsInNamespaceOrTypeContext(name))
            {
                for (SyntaxNode node = name.Parent; node != null; node = node.Parent)
                {
                    if (node is UsingDirectiveSyntax || node is BaseNamespaceDeclarationSyntax) return RoslynSpanKind.Namespace;
                    if (!(node is NameSyntax)) break;
                }

                return RoslynSpanKind.Type;
            }

            ExpressionSyntax called = name;

            if (name.Parent is MemberAccessExpressionSyntax access && access.Name == name) called = access;

            if (called.Parent is InvocationExpressionSyntax invocation && invocation.Expression == called) return RoslynSpanKind.Method;

            return name is GenericNameSyntax ? RoslynSpanKind.Type : RoslynSpanKind.Identifier;
        }

        #endregion
    }
}
