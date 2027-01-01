using System.Text.Json.Serialization;

namespace Judge.Api.Contracts;

public sealed record CreateProblemRequest(string? Code, string? Name);

public sealed record UpdateProblemRequest(string? Name);

public sealed record ProblemResponse(string Code, string Name);

public sealed record IoResponse(int Number);

public sealed record EvaluationResponse(
    [property: JsonPropertyName("pass")] bool Pass,
    [property: JsonPropertyName("Attempts")] IReadOnlyList<AttemptResponse> Attempts);

public sealed record AttemptResponse(int Number, bool Pass, string Observation);
