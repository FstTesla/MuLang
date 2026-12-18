namespace MuLang.IR.Serialization;

internal sealed class MuIrParseException : Exception
{
    public MuIrParseException(MuIrDiagnostic diagnostic)
    {
        Diagnostic = diagnostic;
    }

    public MuIrDiagnostic Diagnostic { get; }
}
