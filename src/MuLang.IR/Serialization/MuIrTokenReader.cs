using MuLang.Core.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using static MuLang.IR.Serialization.MuIrLexer;

namespace MuLang.IR.Serialization;

internal sealed class MuIrTokenReader
{
    private readonly MuIrLexer lexer;
    private readonly List<MuIrToken> tokens = [ ];
    private readonly List<MuIrRange> structuralRanges = [ ];
    private readonly Stack<Token> delimiters = new ();

    public MuIrTokenReader(string text, MuIrReaderOptions options)
    {
        Options = options;
        lexer = new MuIrLexer(text, options);
        Current = lexer.Next();
    }

    public MuIrReaderOptions Options { get; }
    public Token Current { get; private set; }
    public Token Previous { get; private set; }
    public IReadOnlyList<MuIrToken> Tokens => tokens;
    public IReadOnlyList<MuIrRange> StructuralRanges => structuralRanges;

    public int ReadNonNegativeInteger()
    {
        string value = ReadAtom();

        if (!int.TryParse(
                value,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out int result
            ))
        {
            Fail(
                value.Length > 0 && value.All(static character => char.IsAsciiDigit(character))
                    ? MuIrDiagnosticCodes.NumericOverflow
                    : MuIrDiagnosticCodes.InvalidNumber,
                $"'{value}' is not a non-negative 32-bit integer."
            );
        }

        return result;
    }

    public string ReadChoice(string first, string second)
    {
        string value = ReadAtom();

        if (value != first && value != second)
        {
            Fail(
                MuIrDiagnosticCodes.UnexpectedToken,
                $"Expected '{first}' or '{second}', but found '{value}'."
            );
        }

        return value;
    }

    public string ReadAtom()
    {
        if (Current.Kind != TokenKind.Atom)
        {
            Fail(
                MuIrDiagnosticCodes.UnexpectedToken,
                $"Expected a token, but found '{Current.Value}'."
            );
        }

        string value = Current.Value;
        Advance();
        return value;
    }

    public string ReadString()
    {
        if (Current.Kind != TokenKind.String)
        {
            Fail(
                MuIrDiagnosticCodes.UnexpectedToken,
                $"Expected a string, but found '{Current.Value}'."
            );
        }

        string value = Current.Value;
        Advance();
        return value;
    }

    public void Expect(
        string value,
        string code = MuIrDiagnosticCodes.UnexpectedToken
    )
    {
        if (!Is(value))
        {
            Fail(code, $"Expected '{value}', but found '{Current.Value}'.");
        }

        Advance();
    }

    public bool Is(string value) =>
        Current.Kind is TokenKind.Atom or TokenKind.Punctuation &&
        Current.Value == value;

    public void Advance()
    {
        Previous = Current;
        tokens.Add(new MuIrToken(Current.Value, new MuIrRange(Current.Offset, Current.Length), Current.Kind == TokenKind.String));

        if (Current.Kind == TokenKind.Punctuation)
        {
            if (Current.Value is "{" or "[")
            {
                delimiters.Push(Current);
            }
            else if (Current.Value is "}" or "]" && delimiters.Count > 0)
            {
                Token start = delimiters.Pop();
                structuralRanges.Add(new MuIrRange(start.Offset, Current.Offset + Current.Length - start.Offset));
            }
        }

        Current = lexer.Next();
    }

    [DoesNotReturn]
    public void Fail(string code, string message)
    {
        throw new MuIrParseException(
            new MuIrDiagnostic(
                code,
                DiagnosticSeverity.Error,
                Current.Offset,
                Current.Length,
                Current.Line,
                Current.Column,
                message
            )
        );
    }
}
