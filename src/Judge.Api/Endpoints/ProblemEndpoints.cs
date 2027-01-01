using System.Text.RegularExpressions;
using Judge.Api.Contracts;
using Judge.Api.Data;
using Judge.Api.Services;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Judge.Api.Endpoints;

public static partial class ProblemEndpoints
{
    private const int MaxNameLength = 200;
    private const int SqliteConstraint = 19;

    // The code is used as a folder name: separators, dots and Windows device names are excluded.
    [GeneratedRegex(@"\A(?!(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])\z)[A-Za-z0-9_-]{1,50}\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ValidCode { get; }

    public static void MapProblemEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/problem");
        group.MapPost("/", CreateAsync);
        group.MapPut("/{code}", UpdateAsync);
        // API without cookies or HTML forms: no antiforgery token needed.
        group.MapPost("/{code}/io", AddIoAsync).DisableAntiforgery();
        group.MapDelete("/{code}/io/{increment:int}", DeleteIoAsync);
    }

    private static async Task<Results<Created<ProblemResponse>, ProblemHttpResult>> CreateAsync(
        CreateProblemRequest request, JudgeDbContext db, CancellationToken ct)
    {
        if (request.Code is null || !ValidCode.IsMatch(request.Code))
            return BadRequest("The code must be 1 to 50 letters, digits, '-' or '_', and must not be a reserved Windows name.");
        if (!IsValidName(request.Name))
            return InvalidName();

        var problem = new Problem { Code = request.Code, Name = request.Name!.Trim() };
        db.Problems.Add(problem);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is SqliteException { SqliteErrorCode: SqliteConstraint })
        {
            return Error(StatusCodes.Status409Conflict, $"Problem '{request.Code}' already exists.");
        }
        return TypedResults.Created($"/api/problem/{problem.Code}", new ProblemResponse(problem.Code, problem.Name));
    }

    private static async Task<Results<Ok<ProblemResponse>, ProblemHttpResult>> UpdateAsync(
        string code, UpdateProblemRequest request, JudgeDbContext db, CancellationToken ct)
    {
        if (!IsValidName(request.Name))
            return InvalidName();
        if (await db.Problems.FirstOrDefaultAsync(p => p.Code == code, ct) is not { } problem)
            return ProblemNotFound(code);

        problem.Name = request.Name!.Trim();
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(new ProblemResponse(problem.Code, problem.Name));
    }

    private static async Task<Results<Created<IoResponse>, ProblemHttpResult>> AddIoAsync(
        string code, IFormFile? input, IFormFile? output, JudgeDbContext db, ProblemFileStore store, CancellationToken ct)
    {
        if (!HasExtension(input, ".txt") || !HasExtension(output, ".txt"))
            return BadRequest("Two .txt files are required in the 'input' and 'output' fields.");

        // SQLite locks writes from the start of the transaction: two uploads cannot get the same number.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (await db.Problems.FirstOrDefaultAsync(p => p.Code == code, ct) is not { } problem)
            return ProblemNotFound(code);

        var number = problem.NextIoNumber++;
        db.ProblemIos.Add(new ProblemIo { ProblemCode = problem.Code, Number = number });
        await db.SaveChangesAsync(ct);
        try
        {
            await store.SaveAsync(problem.Code, number, input!, output!, ct);
            await transaction.CommitAsync(ct);
        }
        catch
        {
            store.Delete(problem.Code, number);
            throw;
        }
        return TypedResults.Created($"/api/problem/{problem.Code}/io/{number}", new IoResponse(number));
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> DeleteIoAsync(
        string code, int increment, JudgeDbContext db, ProblemFileStore store, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (await db.ProblemIos.FirstOrDefaultAsync(i => i.ProblemCode == code && i.Number == increment, ct) is not { } io)
            return Error(StatusCodes.Status404NotFound, $"Case {increment} of problem '{code}' does not exist.");

        db.ProblemIos.Remove(io);
        await db.SaveChangesAsync(ct);
        // If the deletion fails, the transaction is rolled back and the request can be retried.
        store.Delete(io.ProblemCode, io.Number);
        await transaction.CommitAsync(CancellationToken.None);
        return TypedResults.NoContent();
    }

    internal static bool HasExtension(IFormFile? file, string extension) =>
        file is not null && Path.GetExtension(file.FileName).Equals(extension, StringComparison.OrdinalIgnoreCase);

    internal static ProblemHttpResult BadRequest(string detail) => Error(StatusCodes.Status400BadRequest, detail);

    internal static ProblemHttpResult ProblemNotFound(string code) =>
        Error(StatusCodes.Status404NotFound, $"Problem '{code}' does not exist.");

    internal static ProblemHttpResult Error(int status, string detail) =>
        TypedResults.Problem(detail, statusCode: status);

    private static bool IsValidName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.Trim().Length <= MaxNameLength;

    private static ProblemHttpResult InvalidName() =>
        BadRequest($"The name is required and can have up to {MaxNameLength} characters.");
}
