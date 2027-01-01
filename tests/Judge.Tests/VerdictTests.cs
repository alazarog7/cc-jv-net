namespace Judge.Tests;

public sealed class VerdictTests(JudgeApp app) : IClassFixture<JudgeApp>
{
    private const string Double = "Console.WriteLine(int.Parse(Console.ReadLine()!) * 2);";

    [Fact]
    public async Task Reports_each_case_with_a_git_diff_for_the_wrong_one()
    {
        var code = await app.CreateProblemAsync(("2", "4"), ("3", "7"));

        var result = await app.EvaluateAsync(code, Double);

        Assert.Equal(["pass", "Attempts"], result.EnumerateObject().Select(p => p.Name));
        Assert.False(result.GetProperty("pass").GetBoolean());
        var attempts = result.GetProperty("Attempts").EnumerateArray().ToArray();
        Assert.Equal(["number", "pass", "observation"], attempts[0].EnumerateObject().Select(p => p.Name));
        Assert.Equal([1, 2], attempts.Select(a => a.GetProperty("number").GetInt32()));
        Assert.Equal([true, false], attempts.Select(a => a.GetProperty("pass").GetBoolean()));
        Assert.Equal("", attempts[0].GetProperty("observation").GetString());
        var diff = attempts[1].GetProperty("observation").GetString();
        Assert.StartsWith("diff --git", diff);
        Assert.Contains("\n-7\n+6\n", diff);
        Assert.Empty(Directory.EnumerateFileSystemEntries(app.RunsPath));
    }

    [Fact]
    public async Task Classic_program_with_main_passes() =>
        Assert.Equal((true, ""), await app.RunAsync(
            "class P { static void Main() { System.Console.Write(System.Console.In.ReadToEnd().Length); } }", "abc", "3"));

    [Fact]
    public async Task Ignores_line_endings_trailing_whitespace_and_bom() =>
        Assert.Equal((true, ""), await app.RunAsync(
            "Console.Write(int.Parse(Console.ReadLine()!) + \"  \\nfin\\n\\n\");", "\uFEFF5\r\n", "\uFEFF5\r\nfin"));

    [Fact]
    public async Task Leading_whitespace_matters() =>
        Assert.False((await app.RunAsync("Console.Write(\" 5\");", output: "5")).Pass);

    [Fact]
    public async Task Handles_utf8_and_invariant_numbers() =>
        Assert.Equal((true, ""), await app.RunAsync(
            "Console.WriteLine(Console.ReadLine()!.Length + \" ñandú €\" + 1.5);", "ñandú", "5 ñandú €1.5"));

    [Fact]
    public async Task Compilation_error_fails_every_case()
    {
        var code = await app.CreateProblemAsync(("", ""), ("", ""));
        var result = await app.EvaluateAsync(code, "int x = \"a\";");
        Assert.False(result.GetProperty("pass").GetBoolean());
        Assert.All(result.GetProperty("Attempts").EnumerateArray(),
            a => Assert.Contains("error CS0029: Cannot implicitly convert type", a.GetProperty("observation").GetString()));
        Assert.Equal(2, result.GetProperty("Attempts").GetArrayLength());
    }

    [Fact]
    public async Task Build_directives_are_rejected() =>
        Assert.StartsWith("Compilation error", (await app.RunAsync("#:package Newtonsoft.Json@13.0.3\nreturn;")).Observation);

    [Fact]
    public async Task Exception_is_a_runtime_error()
    {
        var (pass, observation) = await app.RunAsync("throw new InvalidOperationException(\"boom\");");
        Assert.False(pass);
        Assert.StartsWith("Runtime error", observation);
        Assert.Contains("boom", observation);
    }

    [Fact]
    public async Task Unread_input_does_not_fail() =>
        Assert.Equal((true, ""), await app.RunAsync("Console.Write(1);", new string('x', 1_000_000), "1"));

    [Fact]
    public async Task Long_observation_is_truncated()
    {
        var (_, observation) = await app.RunAsync("for (var i = 0; i < 9000; i++) Console.WriteLine(i);");
        Assert.EndsWith("(truncated)", observation);
        Assert.InRange(observation.Length, 10_000, 10_050);
    }
}
