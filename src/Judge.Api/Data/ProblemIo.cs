namespace Judge.Api.Data;

/// <summary>A test case. Its content is on disk: {code}_{number}.in and .out.</summary>
public sealed class ProblemIo
{
    public required string ProblemCode { get; init; }
    public required int Number { get; init; }
}
