using Judge.Api.Contracts;
using Judge.Api.Sandbox;

namespace Judge.Api.Services;

public sealed class EvaluationService(
    CSharpCompiler compiler, AppContainerRunner runner, OutputComparer comparer, ProblemFileStore store)
{
    private const int MaxObservationLength = 10_000;

    public async Task<EvaluationResponse> EvaluateAsync(
        string problemCode, IReadOnlyList<int> cases, byte[] source, CancellationToken ct)
    {
        var compilation = compiler.Compile(source, ct);

        var attempts = new List<AttemptResponse>(cases.Count);
        foreach (var number in cases)
        {
            var failure = compilation.Files is null
                ? "Compilation error:\n" + compilation.Errors
                : await RunCaseAsync(problemCode, number, compilation.Files, ct);
            attempts.Add(new AttemptResponse(number, failure is null, Truncate(failure ?? "")));
        }
        return new EvaluationResponse(attempts.TrueForAll(a => a.Pass), attempts);
    }

    /// <summary>Returns null if the case passes or, if not, the reason for the failure.</summary>
    private async Task<string?> RunCaseAsync(
        string problemCode, int number, IReadOnlyDictionary<string, byte[]> program, CancellationToken ct)
    {
        var input = await store.ReadInputAsync(problemCode, number, ct);
        var expected = await store.ReadOutputAsync(problemCode, number, ct);

        // With the BOM that Notepad adds, int.Parse would fail on the first line.
        var run = await runner.RunAsync(program, CSharpCompiler.AssemblyFile, OutputComparer.WithoutBom(input), ct);
        return run switch
        {
            { Status: RunStatus.TimeLimit } => "Time limit exceeded",
            { Status: RunStatus.OutputLimit } => "Output limit exceeded",
            { ExitCode: not 0 } when IsOutOfMemory(run.Stderr) => "Memory limit exceeded\n" + run.Stderr,
            { ExitCode: not 0 } => $"Runtime error (exit code {run.ExitCode}):\n{run.Stderr}",
            _ => await comparer.DiffAsync(expected, run.Stdout, ct),
        };
    }

    private static bool IsOutOfMemory(string stderr) =>
        stderr.Contains("System.OutOfMemoryException") || stderr.StartsWith("Out of memory");

    private static string Truncate(string text) =>
        text.Length <= MaxObservationLength ? text : text[..MaxObservationLength] + "\n... (truncated)";
}
