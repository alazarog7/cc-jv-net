using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Judge.Tests;

public sealed class ProblemTests(JudgeApp app) : IClassFixture<JudgeApp>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly HttpClient _client = app.CreateClient();

    private Task<HttpResponseMessage> Create(string? code, string? name) =>
        _client.PostAsJsonAsync("/api/problem", new { code, name }, Ct);

    [Fact]
    public async Task Creates_and_renames_a_problem()
    {
        Assert.Equal(HttpStatusCode.Created, (await Create("rename", "Viejo")).StatusCode);

        var response = await _client.PutAsJsonAsync("/api/problem/rename", new { name = "Nuevo" }, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("rename", body.GetProperty("code").GetString());
        Assert.Equal("Nuevo", body.GetProperty("name").GetString());
    }

    [Fact]
    public async Task Duplicate_code_is_a_conflict_ignoring_case()
    {
        Assert.Equal(HttpStatusCode.Created, (await Create("dup", "A")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Create("DUP", "B")).StatusCode);
    }

    [Theory]
    [InlineData("..", "x")]
    [InlineData("a/b", "x")]
    [InlineData(@"a\b", "x")]
    [InlineData("a\n", "x")]
    [InlineData("nul", "x")]
    [InlineData("COM1", "x")]
    [InlineData("", "x")]
    [InlineData(null, "x")]
    [InlineData("valido", " ")]
    [InlineData("valido", null)]
    public async Task Rejects_invalid_data(string? code, string? name) =>
        Assert.Equal(HttpStatusCode.BadRequest, (await Create(code, name)).StatusCode);

    [Fact]
    public async Task Unknown_problem_is_not_found()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await _client.PutAsJsonAsync("/api/problem/nope", new { name = "x" }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.PostAsync("/api/problem/nope/io", JudgeApp.IoForm("", ""), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.DeleteAsync("/api/problem/nope/io/1", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.PostAsync("/api/problem/evaluate", JudgeApp.SourceForm("nope", ""), Ct)).StatusCode);
    }

    [Fact]
    public async Task Io_files_are_stored_deleted_and_numbers_never_reused()
    {
        await Create("789", "Archivos");
        string Input(int n) => Path.Combine(app.ProblemsPath, "789", "input", $"789_{n}.in");
        string Output(int n) => Path.Combine(app.ProblemsPath, "789", "output", $"789_{n}.out");
        async Task<int> Add()
        {
            var response = await _client.PostAsync("/api/problem/789/io", JudgeApp.IoForm("1\r\nñ", "2\n"), Ct);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("number").GetInt32();
        }

        Assert.Equal(1, await Add());
        Assert.Equal(2, await Add());
        Assert.Equal("1\r\nñ"u8.ToArray(), await File.ReadAllBytesAsync(Input(2), Ct));
        Assert.Equal("2\n"u8.ToArray(), await File.ReadAllBytesAsync(Output(2), Ct));

        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync("/api/problem/789/io/2", Ct)).StatusCode);
        Assert.False(File.Exists(Input(2)));
        Assert.False(File.Exists(Output(2)));
        Assert.True(File.Exists(Input(1)));
        Assert.Equal(HttpStatusCode.NotFound, (await _client.DeleteAsync("/api/problem/789/io/2", Ct)).StatusCode);

        Assert.Equal(3, await Add());
    }

    [Fact]
    public async Task Simultaneous_uploads_get_different_numbers()
    {
        var code = await app.CreateProblemAsync();
        var responses = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(_ => _client.PostAsync($"/api/problem/{code}/io", JudgeApp.IoForm("a", "b"), Ct)));
        var numbers = await Task.WhenAll(responses.Select(async r =>
            (await r.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("number").GetInt32()));
        Assert.Equal(Enumerable.Range(1, 8), numbers.Order());
    }

    [Fact]
    public async Task Rejects_wrong_or_missing_files()
    {
        var code = await app.CreateProblemAsync(("", ""));
        var io = $"/api/problem/{code}/io";
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsync(io, JudgeApp.IoForm("", "", inputName: "a.in"), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsync(io, JudgeApp.IoForm("", "", outputName: "b.exe"), Ct)).StatusCode);
        var onlyInput = new MultipartFormDataContent { { new ByteArrayContent([]), "input", "a.txt" } };
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsync(io, onlyInput, Ct)).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest,
            (await _client.PostAsync("/api/problem/evaluate", JudgeApp.SourceForm(code, "", "a.txt"), Ct)).StatusCode);
    }

    [Fact]
    public async Task Evaluating_without_cases_is_a_conflict()
    {
        var code = await app.CreateProblemAsync();
        Assert.Equal(HttpStatusCode.Conflict,
            (await _client.PostAsync("/api/problem/evaluate", JudgeApp.SourceForm(code, "return;"), Ct)).StatusCode);
    }
}
