namespace NEvo.Transactions;

/// <summary>The caller decided on a version that is not the present one. No host tries again: the caller has to look.</summary>
public sealed class OutdatedVersionException(string? message = null) : ConcurrencyConflictException(message);
