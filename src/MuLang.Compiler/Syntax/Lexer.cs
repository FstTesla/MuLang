using MuLang.Compiler.Diagnostics;
using MuLang.Core;
using MuLang.Core.Diagnostics;
using MuLang.Core.Text;
using System.Globalization;
using System.Text;

namespace MuLang.Compiler.Syntax;

internal sealed class Lexer
{
    private readonly SourceText source;
    private readonly IList<SyntaxToken> tokens = [ ];
    private readonly IList<Diagnostic> diagnostics = [ ];
    private int position;

    private Lexer(SourceText source, LanguageProfile profile)
    {
        this.source = source;
        Profile = profile;
    }

    public LanguageProfile Profile { get; }

    public static LexResult Lex(SourceText source)
    {
        return Lex(source, LanguageProfiles.Latest);
    }

    public static LexResult Lex(SourceText source, LanguageProfile profile)
    {
        if (source is null)
        {
            throw new ArgumentNullException(nameof(source));
        }

        if (profile is null)
        {
            throw new ArgumentNullException(nameof(profile));
        }

        Lexer lexer = new (source, profile);
        lexer.LexTokens();

        return new LexResult(
            lexer.tokens.AsReadOnly(),
            DiagnosticCollection.Create(lexer.diagnostics)
        );
    }

    private bool IsAtEnd => position >= source.Length;

    private Rune Current => Peek(0);

    private void LexTokens()
    {
        while (!IsAtEnd)
        {
            if (IsWhitespace(Current))
            {
                ReadWhitespace();
                continue;
            }

            tokens.Add(ReadToken());
        }

        tokens.Add(new SyntaxToken(TokenKind.EndOfFile, new TextSpan(position, 0)));
    }

    private SyntaxToken ReadToken()
    {
        if (IsIdentifierStart(Current))
        {
            return ReadIdentifierOrKeyword();
        }

        if (IsDecimalDigit(Current))
        {
            return ReadNumber();
        }

        if (Current.Value == '"')
        {
            return ReadString();
        }

        int start = position;

        if (TryRead("@{"))
        {
            return CreateToken(TokenKind.OpenObjectBrace, start);
        }

        if (TryRead("$["))
        {
            ReportVersionOneOneFeature(start, "$[");
            return CreateToken(TokenKind.ReadOnlyOpenBracket, start);
        }

        if (TryRead("?.["))
        {
            return CreateToken(TokenKind.OptionalOpenBracket, start);
        }

        if (TryRead("?."))
        {
            return CreateToken(TokenKind.OptionalDot, start);
        }

        if (TryRead("??"))
        {
            return CreateToken(TokenKind.QuestionQuestion, start);
        }

        if (TryRead("==="))
        {
            return CreateToken(TokenKind.EqualEqualEqual, start);
        }

        if (TryRead("!=="))
        {
            return CreateToken(TokenKind.BangEqualEqual, start);
        }

        if (TryRead("=="))
        {
            return CreateToken(TokenKind.EqualEqual, start);
        }

        if (TryRead("!="))
        {
            return CreateToken(TokenKind.BangEqual, start);
        }

        if (TryRead("<="))
        {
            return CreateToken(TokenKind.LessThanOrEqual, start);
        }

        if (TryRead(">="))
        {
            return CreateToken(TokenKind.GreaterThanOrEqual, start);
        }

        if (TryRead("<<"))
        {
            return CreateToken(TokenKind.LeftShift, start);
        }

        if (TryRead(">>"))
        {
            return CreateToken(TokenKind.RightShift, start);
        }

        if (TryRead("&&"))
        {
            return CreateToken(TokenKind.AmpersandAmpersand, start);
        }

        if (TryRead("||"))
        {
            return CreateToken(TokenKind.PipePipe, start);
        }

        TokenKind kind = Current.Value switch
        {
            '(' => TokenKind.OpenParenthesis,
            ')' => TokenKind.CloseParenthesis,
            '{' => TokenKind.OpenBrace,
            '}' => TokenKind.CloseBrace,
            '[' => TokenKind.OpenBracket,
            ']' => TokenKind.CloseBracket,
            ',' => TokenKind.Comma,
            '.' => TokenKind.Dot,
            ':' => TokenKind.Colon,
            ';' => TokenKind.Semicolon,
            '?' => TokenKind.Question,
            '+' => TokenKind.Plus,
            '-' => TokenKind.Minus,
            '*' => TokenKind.Asterisk,
            '/' => TokenKind.Slash,
            '%' => TokenKind.Percent,
            '<' => TokenKind.LessThan,
            '>' => TokenKind.GreaterThan,
            '=' => TokenKind.Equal,
            '!' => TokenKind.Bang,
            '&' => TokenKind.Ampersand,
            '^' => TokenKind.Caret,
            '|' => TokenKind.Pipe,
            '~' => TokenKind.Tilde,
            '$' => TokenKind.Dollar,
            _ => TokenKind.Bad,
        };

        position++;

        if (kind == TokenKind.Dollar)
        {
            ReportVersionOneOneFeature(start, "$");
        }

        if (kind == TokenKind.Bad)
        {
            diagnostics.Add(
                new Diagnostic(
                    DiagnosticCodes.InvalidCharacter,
                    DiagnosticSeverity.Error,
                    DiagnosticCategory.Lexical,
                    new TextSpan(start, 1),
                    $"Invalid character '{source.GetText(new TextSpan(start, 1))}'."
                )
            );
        }

        return CreateToken(kind, start);
    }

    private void ReportVersionOneOneFeature(int start, string text)
    {
        if (Profile.LanguageVersion >= LanguageVersion.Version1_1)
        {
            return;
        }

        diagnostics.Add(
            new Diagnostic(
                DiagnosticCodes.UnsupportedLanguageVersionFeature,
                DiagnosticSeverity.Error,
                DiagnosticCategory.Lexical,
                new TextSpan(start, text.Length),
                $"Syntax '{text}' requires language version 1.1."
            )
        );
    }

    private SyntaxToken ReadIdentifierOrKeyword()
    {
        int start = position;
        position++;

        while (!IsAtEnd && IsIdentifierPart(Current))
        {
            position++;
        }

        TextSpan span = TextSpan.FromBounds(start, position);
        string text = source.GetText(span);

        return new SyntaxToken(GetKeywordKind(text, span), span);
    }

    private SyntaxToken ReadNumber()
    {
        int start = position;

        if (
            Current.Value == '0' &&
            Peek(1).Value is 'b' or 'B' or 'o' or 'O' or 'x' or 'X'
        )
        {
            return ReadPrefixedInteger(start);
        }

        ReadDecimalDigits();

        bool hasFraction = !IsAtEnd && Current.Value == '.' && IsDecimalDigit(Peek(1));
        if (hasFraction)
        {
            position++;
            ReadDecimalDigits();
        }

        bool hasExponent = !IsAtEnd && Current.Value is 'e' or 'E';
        if (hasExponent)
        {
            position++;

            if (!IsAtEnd && Current.Value is '+' or '-')
            {
                position++;
            }

            int exponentStart = position;
            ReadDecimalDigits();

            if (position == exponentStart)
            {
                diagnostics.Add(
                    new Diagnostic(
                        DiagnosticCodes.InvalidNumber,
                        DiagnosticSeverity.Error,
                        DiagnosticCategory.Lexical,
                        TextSpan.FromBounds(start, position),
                        "A float exponent requires at least one decimal digit."
                    )
                );
            }
        }

        return new SyntaxToken(
            hasFraction || hasExponent ? TokenKind.NumberLiteral : TokenKind.IntegerLiteral,
            TextSpan.FromBounds(start, position)
        );
    }

    private SyntaxToken ReadPrefixedInteger(int start)
    {
        int numberBase = Peek(1).Value switch
        {
            'b' or 'B' => 2,
            'o' or 'O' => 8,
            'x' or 'X' => 16,
            _ => throw new InvalidOperationException(),
        };
        position += 2;
        int digitsStart = position;

        while (!IsAtEnd && Rune.IsLetterOrDigit(Current))
        {
            if (
                Profile.LanguageVersion >= LanguageVersion.Version1_1 &&
                (
                    !TryGetHexValue(Current, out int digitValue) ||
                    digitValue >= numberBase
                )
            )
            {
                diagnostics.Add(
                    new Diagnostic(
                        DiagnosticCodes.InvalidNumber,
                        DiagnosticSeverity.Error,
                        DiagnosticCategory.Lexical,
                        new TextSpan(position, 1),
                        $"Digit '{Current}' is not valid in a base-{numberBase} integer literal."
                    )
                );
            }

            position++;
        }

        TextSpan span = TextSpan.FromBounds(start, position);

        if (Profile.LanguageVersion < LanguageVersion.Version1_1)
        {
            diagnostics.Add(
                new Diagnostic(
                    DiagnosticCodes.UnsupportedLanguageVersionFeature,
                    DiagnosticSeverity.Error,
                    DiagnosticCategory.Lexical,
                    span,
                    $"Syntax '{source.GetText(span)}' requires language version 1.1."
                )
            );
        }
        else if (position == digitsStart)
        {
            diagnostics.Add(
                new Diagnostic(
                    DiagnosticCodes.InvalidNumber,
                    DiagnosticSeverity.Error,
                    DiagnosticCategory.Lexical,
                    span,
                    $"A base-{numberBase} integer literal requires at least one digit."
                )
            );
        }

        return new SyntaxToken(TokenKind.IntegerLiteral, span);
    }

    private SyntaxToken ReadString()
    {
        int start = position;
        StringBuilder value = new ();
        position++;
        bool isTerminated = false;

        while (!IsAtEnd)
        {
            if (Current.Value == '"')
            {
                position++;
                isTerminated = true;
                break;
            }

            if (Current.Value is '\r' or '\n')
            {
                break;
            }

            if (Current.Value == '\\')
            {
                ReadEscape(value);
                continue;
            }

            value.Append(Current.ToString());
            position++;
        }

        if (!isTerminated)
        {
            diagnostics.Add(
                new Diagnostic(
                    DiagnosticCodes.UnterminatedString,
                    DiagnosticSeverity.Error,
                    DiagnosticCategory.Lexical,
                    TextSpan.FromBounds(start, position),
                    "String literal is not terminated."
                )
            );
        }

        return new SyntaxToken(
            TokenKind.StringLiteral,
            TextSpan.FromBounds(start, position),
            value.ToString()
        );
    }

    private void ReadEscape(StringBuilder value)
    {
        int start = position;
        position++;

        if (IsAtEnd)
        {
            ReportInvalidEscape(start);
            return;
        }

        string? escapedValue = Current.Value switch
        {
            '"' => "\"",
            '\\' => "\\",
            'n' => "\n",
            'r' => "\r",
            't' => "\t",
            '0' => "\0",
            _ => null,
        };

        if (escapedValue is not null)
        {
            value.Append(escapedValue);
            position++;
            return;
        }

        if (Current.Value == 'u')
        {
            position++;
            ReadUnicodeEscape(value, start, 4);
            return;
        }

        if (Current.Value == 'U')
        {
            position++;
            ReadUnicodeEscape(value, start, 8);
            return;
        }

        position++;
        ReportInvalidEscape(start);
    }

    private void ReadUnicodeEscape(StringBuilder value, int start, int digitCount)
    {
        int scalarValue = 0;

        for (int index = 0; index < digitCount; index++)
        {
            if (IsAtEnd || !TryGetHexValue(Current, out int hexValue))
            {
                ReportInvalidEscape(start);
                return;
            }

            scalarValue = checked(scalarValue * 16 + hexValue);
            position++;
        }

        if (!Rune.IsValid(scalarValue) || scalarValue is >= 0xD800 and <= 0xDFFF)
        {
            ReportInvalidEscape(start);
            return;
        }

        value.Append(new Rune(scalarValue).ToString());
    }

    private void ReportInvalidEscape(int start)
    {
        diagnostics.Add(
            new Diagnostic(
                DiagnosticCodes.InvalidEscapeSequence,
                DiagnosticSeverity.Error,
                DiagnosticCategory.Lexical,
                TextSpan.FromBounds(start, position),
                "Invalid string escape sequence."
            )
        );
    }

    private void ReadWhitespace()
    {
        do
        {
            position++;
        }
        while (!IsAtEnd && IsWhitespace(Current));
    }

    private void ReadDecimalDigits()
    {
        while (!IsAtEnd && IsDecimalDigit(Current))
        {
            position++;
        }
    }

    private bool TryRead(string text)
    {
        if (position + text.Length > source.Length)
        {
            return false;
        }

        for (int index = 0; index < text.Length; index++)
        {
            if (Peek(index).Value != text[index])
            {
                return false;
            }
        }

        position += text.Length;
        return true;
    }

    private Rune Peek(int offset)
    {
        int target = position + offset;

        return target >= 0 && target < source.Length
            ? source.GetRune(target)
            : default;
    }

    private SyntaxToken CreateToken(TokenKind kind, int start)
    {
        return new SyntaxToken(kind, TextSpan.FromBounds(start, position));
    }

    private TokenKind GetKeywordKind(string text, TextSpan span)
    {
        return text switch
        {
            "as" => TokenKind.AsKeyword,
            "bool" => TokenKind.BoolKeyword,
            "break" => TokenKind.BreakKeyword,
            "catch" => GetVersionedKeywordKind(
                TokenKind.CatchKeyword,
                LanguageVersion.Version1_2,
                text,
                span
            ),
            "continue" => TokenKind.ContinueKeyword,
            "else" => TokenKind.ElseKeyword,
            "error" => GetVersionedKeywordKind(
                TokenKind.ErrorKeyword,
                LanguageVersion.Version1_2,
                text,
                span
            ),
            "false" => TokenKind.FalseKeyword,
            "finally" => GetVersionedKeywordKind(
                TokenKind.FinallyKeyword,
                LanguageVersion.Version1_2,
                text,
                span
            ),
            "float" => TokenKind.FloatKeyword,
            "for" => TokenKind.ForKeyword,
            "func" => TokenKind.FuncKeyword,
            "has" => TokenKind.HasKeyword,
            "if" => TokenKind.IfKeyword,
            "infty" => GetVersionedKeywordKind(
                TokenKind.InftyKeyword,
                LanguageVersion.Version1_1,
                text,
                span
            ),
            "int" => TokenKind.IntKeyword,
            "is" => TokenKind.IsKeyword,
            "nan" => GetVersionedKeywordKind(
                TokenKind.NanKeyword,
                LanguageVersion.Version1_1,
                text,
                span
            ),
            "null" => TokenKind.NullKeyword,
            "number" => TokenKind.NumberKeyword,
            "object" => TokenKind.ObjectKeyword,
            "primitive" => GetVersionedKeywordKind(
                TokenKind.PrimitiveKeyword,
                LanguageVersion.Version1_2,
                text,
                span
            ),
            "return" => TokenKind.ReturnKeyword,
            "string" => TokenKind.StringKeyword,
            "throw" => GetVersionedKeywordKind(
                TokenKind.ThrowKeyword,
                LanguageVersion.Version1_2,
                text,
                span
            ),
            "true" => TokenKind.TrueKeyword,
            "try" => GetVersionedKeywordKind(
                TokenKind.TryKeyword,
                LanguageVersion.Version1_2,
                text,
                span
            ),
            "type" => GetVersionedKeywordKind(
                TokenKind.TypeKeyword,
                LanguageVersion.Version1_2,
                text,
                span
            ),
            "unknown" => TokenKind.UnknownKeyword,
            "var" => TokenKind.VarKeyword,
            "void" => TokenKind.VoidKeyword,
            "while" => TokenKind.WhileKeyword,
            _ => TokenKind.Identifier,
        };
    }

    private TokenKind GetVersionedKeywordKind(
        TokenKind keywordKind,
        LanguageVersion introducedVersion,
        string text,
        TextSpan span
    )
    {
        if (Profile.LanguageVersion >= introducedVersion)
        {
            return keywordKind;
        }

        diagnostics.Add(
            new Diagnostic(
                DiagnosticCodes.FutureReservedKeyword,
                DiagnosticSeverity.Warning,
                DiagnosticCategory.Lexical,
                span,
                $"Identifier '{text}' becomes a reserved keyword in language version {GetLanguageVersionText(introducedVersion)}."
            )
        );

        return TokenKind.Identifier;
    }

    private static string GetLanguageVersionText(LanguageVersion version)
    {
        return version switch
        {
            LanguageVersion.Version1 => "1",
            LanguageVersion.Version1_1 => "1.1",
            LanguageVersion.Version1_2 => "1.2",
            LanguageVersion.Version1_3 => "1.3",
            _ => throw new ArgumentOutOfRangeException(nameof(version)),
        };
    }

    private static bool IsWhitespace(Rune rune)
    {
        return rune.Value is ' ' or '\t' or '\r' or '\n';
    }

    private static bool IsIdentifierStart(Rune rune)
    {
        return rune.Value == '_' || Rune.IsLetter(rune);
    }

    private static bool IsIdentifierPart(Rune rune)
    {
        return IsIdentifierStart(rune) || IsDecimalDigit(rune);
    }

    private static bool IsDecimalDigit(Rune rune)
    {
        return Rune.GetUnicodeCategory(rune) == UnicodeCategory.DecimalDigitNumber;
    }

    private static bool TryGetHexValue(Rune rune, out int value)
    {
        value = rune.Value switch
        {
            >= '0' and <= '9' => rune.Value - '0',
            >= 'a' and <= 'f' => rune.Value - 'a' + 10,
            >= 'A' and <= 'F' => rune.Value - 'A' + 10,
            _ => -1,
        };

        return value >= 0;
    }
}
