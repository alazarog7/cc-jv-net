namespace Judge.Api.Data;

public sealed class Problem
{
    public required string Code { get; init; }
    public required string Name { get; set; }

    /// <summary>Number of the next case. It only grows: deleted numbers are not reused.</summary>
    public int NextIoNumber { get; set; } = 1;
}
