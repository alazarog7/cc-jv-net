using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Judge.Tests;

/// <summary>The real API in memory, with its own temporary database and folders.</summary>
public sealed class JudgeApp : WebApplicationFactory<Program>
{
    public string Root { get; } = Directory.CreateTempSubdirectory("judge-tests-").FullName;
    public string ProblemsPath => Path.Combine(Root, "problems");
    public string RunsPath => Path.Combine(Root, "runs");
    public string DatabasePath => Path.Combine(Root, "judge.db");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Judge:ProblemsPath", ProblemsPath);
        builder.UseSetting("Judge:SandboxPath", RunsPath);
        builder.UseSetting("Judge:DatabasePath", DatabasePath);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing || !Directory.Exists(Root))
            return;
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(Root, recursive: true);
    }

    public static MultipartFormDataContent IoForm(
        string input, string output, string inputName = "a.txt", string outputName = "b.txt") => new()
    {
        { new ByteArrayContent(Encoding.UTF8.GetBytes(input)), "input", inputName },
        { new ByteArrayContent(Encoding.UTF8.GetBytes(output)), "output", outputName },
    };

    public static MultipartFormDataContent SourceForm(string code, string source, string fileName = "solution.cs") => new()
    {
        { new StringContent(code), "code" },
        { new ByteArrayContent(Encoding.UTF8.GetBytes(source)), "file", fileName },
    };

    /// <summary>Creates a problem with a unique code and the given cases.</summary>
    public async Task<string> CreateProblemAsync(params (string Input, string Output)[] cases)
    {
        var client = CreateClient();
        var code = Guid.NewGuid().ToString("N");
        (await client.PostAsJsonAsync("/api/problem", new { code, name = "Test" })).EnsureSuccessStatusCode();
        foreach (var (input, output) in cases)
            (await client.PostAsync($"/api/problem/{code}/io", IoForm(input, output))).EnsureSuccessStatusCode();
        return code;
    }

    public async Task<JsonElement> EvaluateAsync(string code, string source)
    {
        var response = await CreateClient().PostAsync("/api/problem/evaluate", SourceForm(code, source));
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);
        return JsonDocument.Parse(body).RootElement;
    }

    /// <summary>Evaluates against a single case and returns its attempt.</summary>
    public async Task<(bool Pass, string Observation)> RunAsync(string source, string input = "", string output = "")
    {
        var result = await EvaluateAsync(await CreateProblemAsync((input, output)), source);
        var attempt = Assert.Single(result.GetProperty("Attempts").EnumerateArray());
        Assert.Equal(result.GetProperty("pass").GetBoolean(), attempt.GetProperty("pass").GetBoolean());
        return (attempt.GetProperty("pass").GetBoolean(), attempt.GetProperty("observation").GetString()!);
    }
}
