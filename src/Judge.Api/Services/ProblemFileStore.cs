using Microsoft.Extensions.Options;

namespace Judge.Api.Services;

/// <summary>
/// Stores the cases in {ProblemsPath}/{code}/input/{code}_{n}.in and {ProblemsPath}/{code}/output/{code}_{n}.out.
/// The code must come from the database, where it has already been validated as a folder name.
/// </summary>
public sealed class ProblemFileStore(IOptions<JudgeOptions> options)
{
    private readonly string _root = options.Value.ProblemsPath;

    public async Task SaveAsync(string code, int number, IFormFile input, IFormFile output, CancellationToken ct)
    {
        await WriteAsync(InputPath(code, number), input, ct);
        await WriteAsync(OutputPath(code, number), output, ct);
    }

    public Task<byte[]> ReadInputAsync(string code, int number, CancellationToken ct) =>
        File.ReadAllBytesAsync(InputPath(code, number), ct);

    public Task<byte[]> ReadOutputAsync(string code, int number, CancellationToken ct) =>
        File.ReadAllBytesAsync(OutputPath(code, number), ct);

    public void Delete(string code, int number)
    {
        DeleteIfExists(InputPath(code, number));
        DeleteIfExists(OutputPath(code, number));
    }

    private string InputPath(string code, int number) => Path.Combine(_root, code, "input", $"{code}_{number}.in");

    private string OutputPath(string code, int number) => Path.Combine(_root, code, "output", $"{code}_{number}.out");

    private static async Task WriteAsync(string path, IFormFile file, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using var stream = File.Create(path);
        await file.CopyToAsync(stream, ct);
    }

    private static void DeleteIfExists(string path)
    {
        if (File.Exists(path))
            File.Delete(path);
    }
}
