namespace NEvo.Ddd;

/// <summary>A business "no" as a value. The code is stable: callers and clients may rely on it.</summary>
public sealed record Refusal(string Code, string Message);
