using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Upwork.Parsing;

/// <summary>
/// Thrown internally by the upwork parsers when the page structure does not match the expected
/// shape. Kept module-local so neither source names the other. Callers translate it into a
/// <see cref="MostaqlK.Core.DomainError"/> via the PARSE error domain.
/// </summary>
public sealed class UpworkParseException : Exception
{
    public FailureCode Code { get; }

    public UpworkParseException(FailureCode code, DiagnosticMessage message)
        : base(message.Primitive.Value)
    {
        Code = code;
    }

    public UpworkParseException(FailureCode code, DiagnosticMessage message, Exception innerException)
        : base(message.Primitive.Value, innerException)
    {
        Code = code;
    }

    public UpworkParseException() : base()
    {
    }

    public UpworkParseException(string? message) : base(message)
    {
    }

    public UpworkParseException(string? message, Exception? innerException) : base(message, innerException)
    {
    }
}
