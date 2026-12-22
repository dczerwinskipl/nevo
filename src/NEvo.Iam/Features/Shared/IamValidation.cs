using System.ComponentModel.DataAnnotations;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;

namespace NEvo.Iam.Features;

/// <summary>Write validation shared by the slices: every failure is a <see cref="ValidationException"/> (reason <c>validation</c>).</summary>
internal static class IamValidation
{
    private static readonly string[] SubjectKinds = ["user", "service", "system"];

    public static ValidationException Invalid(string message) => new(message);

    public static ValidationException? Subject(SubjectRef? subject)
    {
        if (subject is null || !SubjectKinds.Contains(subject.Kind, StringComparer.Ordinal))
            return Invalid("A subject kind must be 'user', 'service' or 'system'.");
        return string.IsNullOrEmpty(subject.Id) || subject.Id.Length > 400 ? Invalid("A subject id must be 1–400 characters.") : null;
    }

    /// <summary>Each dimension is either a non-empty set of values or explicitly unrestricted, never both.</summary>
    public static Either<Exception, IReadOnlyDictionary<string, ScopeConstraint>> Scope(ScopeDto? scope, string what)
    {
        var result = new Dictionary<string, ScopeConstraint>(StringComparer.Ordinal);
        foreach (var (dimension, value) in scope?.Dimensions ?? new Dictionary<string, ScopeValueDto>())
        {
            if (string.IsNullOrWhiteSpace(dimension) || value is null)
                return Invalid($"The {what} has an empty dimension.");
            if (value.Unrestricted)
            {
                if (value.Values is { Count: > 0 })
                    return Invalid($"Dimension '{dimension}' of the {what} is both unrestricted and restricted to values.");
                result[dimension] = new ScopeConstraint.Unrestricted();
                continue;
            }

            if (value.Values is not { Count: > 0 } values || values.Any(v => v is null))
                return Invalid($"Dimension '{dimension}' of the {what} needs at least one value, or unrestricted.");
            result[dimension] = new ScopeConstraint.Values(values.ToHashSet(StringComparer.Ordinal));
        }

        return result;
    }

    /// <summary>A rejecting normalization diagnostic as a validation failure.</summary>
    public static ValidationException? Rejected(NormalizationResult result, params GrantDiagnosticKind[] kinds)
        => result.Diagnostics.FirstOrDefault(d => kinds.Contains(d.Kind)) is { } diagnostic ? Invalid(diagnostic.Message) : null;
}
