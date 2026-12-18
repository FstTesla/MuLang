using MuLang.Core.Diagnostics;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace MuLang.IR.Serialization;

internal sealed class MuIrLexer
{
    private readonly string text;
    private readonly MuIrReaderOptions options;
    private int offset;
    private int line = 1;
    private int column = 1;

    public MuIrLexer(string text, MuIrReaderOptions options)
    {
        this.text = text;
        this.options = options;
    }

    public Token Next()
    {
        SkipTrivia();

        if (offset == text.Length)
        {
            return new Token(TokenKind.End, "", offset, 0, line, column);
        }

        int start = offset;
        int startLine = line;
        int startColumn = column;
        char value = text[offset];

        if (value == '"')
        {
            return ReadString(start, startLine, startColumn);
        }

        if (value is '{' or '}' or '[' or ']' or ',' or ':')
        {
            Advance(value);
            return new Token(
                TokenKind.Punctuation,
                value.ToString(),
                start,
                1,
                startLine,
                startColumn
            );
        }

        while (
            offset < text.Length &&
            !char.IsWhiteSpace(text[offset]) &&
            text[offset] is not ('{' or '}' or '[' or ']' or ',' or ':' or '"' or '#')
        )
        {
            Advance(text[offset]);

            if (offset - start > options.MaximumTokenLength)
            {
                Throw(
                    MuIrDiagnosticCodes.LimitExceeded,
                    start,
                    offset - start,
                    startLine,
                    startColumn,
                    "A token exceeds the configured length limit."
                );
            }
        }

        if (offset == start)
        {
            Advance(value);
            Throw(
                MuIrDiagnosticCodes.InvalidToken,
                start,
                1,
                startLine,
                startColumn,
                $"Character '{value}' is not valid in MuIR."
            );
        }

        return new Token(
            TokenKind.Atom,
            text[start..offset],
            start,
            offset - start,
            startLine,
            startColumn
        );
    }

    private Token ReadString(int start, int startLine, int startColumn)
    {
        StringBuilder builder = new ();
        Advance('"');

        while (offset < text.Length)
        {
            char value = text[offset];

            if (value == '"')
            {
                Advance(value);
                return new Token(
                    TokenKind.String,
                    builder.ToString(),
                    start,
                    offset - start,
                    startLine,
                    startColumn
                );
            }

            if (value is '\r' or '\n')
            {
                Throw(
                    MuIrDiagnosticCodes.UnterminatedString,
                    start,
                    offset - start,
                    startLine,
                    startColumn,
                    "A string literal cannot contain a raw line break."
                );
            }

            if (value == '\\')
            {
                ReadEscape(builder, start, startLine, startColumn);
            }
            else if (char.IsHighSurrogate(value))
            {
                if (
                    offset + 1 >= text.Length ||
                    !char.IsLowSurrogate(text[offset + 1])
                )
                {
                    ThrowInvalidScalar(start, startLine, startColumn);
                }

                builder.Append(value);
                Advance(value);
                builder.Append(text[offset]);
                Advance(text[offset]);
            }
            else if (char.IsLowSurrogate(value))
            {
                ThrowInvalidScalar(start, startLine, startColumn);
            }
            else
            {
                builder.Append(value);
                Advance(value);
            }

            if (builder.Length > options.MaximumStringLength)
            {
                Throw(
                    MuIrDiagnosticCodes.LimitExceeded,
                    start,
                    offset - start,
                    startLine,
                    startColumn,
                    "A string exceeds the configured length limit."
                );
            }
        }

        Throw(
            MuIrDiagnosticCodes.UnterminatedString,
            start,
            offset - start,
            startLine,
            startColumn,
            "The string literal is unterminated."
        );
        throw new UnreachableException();
    }

    private void ReadEscape(
        StringBuilder builder,
        int start,
        int startLine,
        int startColumn
    )
    {
        Advance('\\');

        if (offset == text.Length)
        {
            ThrowInvalidEscape(start, startLine, startColumn);
        }

        char value = text[offset];
        Advance(value);

        switch (value)
        {
            case '"':
                builder.Append('"');
                break;

            case '\\':
                builder.Append('\\');
                break;

            case 'n':
                builder.Append('\n');
                break;

            case 'r':
                builder.Append('\r');
                break;

            case 't':
                builder.Append('\t');
                break;

            case 'u':
                ReadUnicodeEscape(builder, start, startLine, startColumn);
                break;

            default:
                ThrowInvalidEscape(start, startLine, startColumn);
                break;
        }
    }

    private void ReadUnicodeEscape(
        StringBuilder builder,
        int start,
        int startLine,
        int startColumn
    )
    {
        if (offset == text.Length || text[offset] != '{')
        {
            ThrowInvalidEscape(start, startLine, startColumn);
        }

        Advance('{');
        int digitsStart = offset;
        int scalar = -1;

        while (
            offset < text.Length &&
            Uri.IsHexDigit(text[offset]) &&
            offset - digitsStart < 6
        )
        {
            Advance(text[offset]);
        }

        if (
            offset == digitsStart ||
            offset == text.Length ||
            text[offset] != '}' ||
            !int.TryParse(
                text.AsSpan(digitsStart, offset - digitsStart),
                NumberStyles.AllowHexSpecifier,
                CultureInfo.InvariantCulture,
                out scalar
            ) ||
            !Rune.IsValid(scalar)
        )
        {
            ThrowInvalidEscape(start, startLine, startColumn);
        }

        Advance('}');
        builder.Append(new Rune(scalar).ToString());
    }

    private void SkipTrivia()
    {
        while (offset < text.Length)
        {
            if (char.IsWhiteSpace(text[offset]))
            {
                Advance(text[offset]);
                continue;
            }

            if (text[offset] != '#')
            {
                return;
            }

            while (offset < text.Length && text[offset] is not ('\r' or '\n'))
            {
                Advance(text[offset]);
            }
        }
    }

    private void Advance(char value)
    {
        offset++;

        if (value == '\n')
        {
            line++;
            column = 1;
        }
        else
        {
            column++;
        }
    }

    private static void ThrowInvalidScalar(
        int start,
        int line,
        int column
    )
    {
        Throw(
            MuIrDiagnosticCodes.InvalidEscape,
            start,
            1,
            line,
            column,
            "The string contains an invalid Unicode scalar."
        );
    }

    private static void ThrowInvalidEscape(
        int start,
        int line,
        int column
    )
    {
        Throw(
            MuIrDiagnosticCodes.InvalidEscape,
            start,
            1,
            line,
            column,
            "The string contains an invalid escape sequence."
        );
    }

    [DoesNotReturn]
    private static void Throw(
        string code,
        int offset,
        int length,
        int line,
        int column,
        string message
    )
    {
        throw new MuIrParseException(
            new MuIrDiagnostic(
                code,
                DiagnosticSeverity.Error,
                offset,
                length,
                line,
                column,
                message
            )
        );
    }

    internal readonly record struct Token(
        TokenKind Kind,
        string Value,
        int Offset,
        int Length,
        int Line,
        int Column
    );

    internal enum TokenKind
    {
        Atom,
        String,
        Punctuation,
        End,
    }
}
