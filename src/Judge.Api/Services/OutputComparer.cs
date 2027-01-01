using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace Judge.Api.Services;

public sealed class OutputComparer
{
    private static readonly TimeSpan GitTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Returns null if the outputs match or, if not, the git diff between them.</summary>
    public async Task<string?> DiffAsync(byte[] expected, byte[] obtained, CancellationToken ct)
    {
        var expectedText = Normalize(expected);
        var obtainedText = Normalize(obtained);
        return expectedText == obtainedText ? null : await GitDiffAsync(expectedText, obtainedText, ct);
    }

    /// <summary>
    /// Ignores BOM, CRLF/LF, trailing whitespace on lines and trailing empty lines.
    /// Uses Latin1 because it preserves every byte as is, whatever the actual encoding.
    /// </summary>
    private static string Normalize(byte[] content)
    {
        var lines = Encoding.Latin1.GetString(WithoutBom(content).Span).Split('\n').Select(l => l.TrimEnd(' ', '\t', '\r'));
        var text = string.Join('\n', lines).TrimEnd('\n');
        return text.Length == 0 ? "" : text + "\n";
    }

    public static ReadOnlyMemory<byte> WithoutBom(byte[] content) =>
        content.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? content.AsMemory(3) : content;

    private static async Task<string> GitDiffAsync(string expected, string obtained, CancellationToken ct)
    {
        var directory = Directory.CreateTempSubdirectory("judge-diff-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "expected"), expected, Encoding.Latin1, ct);
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "obtained"), obtained, Encoding.Latin1, ct);

            var start = new ProcessStartInfo("git")
            {
                WorkingDirectory = directory.FullName,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                CreateNoWindow = true,
            };
            start.Environment["LC_ALL"] = "C"; // git errors in English, whatever the language of the machine
            foreach (var argument in (string[])["-c", "core.autocrlf=false", "diff", "--no-index", "--no-color",
                         "--no-ext-diff", "--no-textconv", "--text", "--", "expected", "obtained"])
                start.ArgumentList.Add(argument);

            using var git = Process.Start(start)!;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(GitTimeout);
            try
            {
                var stdout = git.StandardOutput.ReadToEndAsync(timeout.Token);
                var stderr = git.StandardError.ReadToEndAsync(timeout.Token);
                await git.WaitForExitAsync(timeout.Token);

                // 1 = there are differences; any other code is a git error.
                return git.ExitCode == 1
                    ? await stdout
                    : $"Wrong output (git diff failed: {(await stderr).Trim()})";
            }
            catch (OperationCanceledException)
            {
                git.Kill(entireProcessTree: true);
                await git.WaitForExitAsync(CancellationToken.None);
                ct.ThrowIfCancellationRequested();
                return "Wrong output (git diff exceeded the time limit)";
            }
        }
        catch (Win32Exception e)
        {
            return $"Wrong output (could not run git: Windows error {e.NativeErrorCode})";
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
