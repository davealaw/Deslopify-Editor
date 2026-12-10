namespace Deslopify.Core.Packs;

/// <summary>Thrown when a rule pack fails schema validation or post-deserialization checks.</summary>
public sealed class PackValidationException : Exception
{
    public PackValidationException(string source, IReadOnlyList<string> errors)
        : base($"Rule pack '{source}' is invalid:\n  - {string.Join("\n  - ", errors)}")
    {
        Source = source;
        Errors = errors;
    }

    public new string Source { get; }

    public IReadOnlyList<string> Errors { get; }
}
