using Judge.Api.Contracts;
using Judge.Api.Data;
using Judge.Api.Services;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Judge.Api.Endpoints;

public static class EvaluateEndpoint
{
    private const int MaxSourceBytes = 1024 * 1024;

    public static void MapEvaluateEndpoint(this IEndpointRouteBuilder app) =>
        app.MapPost("/api/problem/evaluate", EvaluateAsync).DisableAntiforgery();

    private static async Task<Results<Ok<EvaluationResponse>, ProblemHttpResult>> EvaluateAsync(
        [FromForm] string? code, IFormFile? file, JudgeDbContext db, EvaluationService evaluation, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(code))
            return ProblemEndpoints.BadRequest("The problem code is missing from the 'code' field.");
        if (!ProblemEndpoints.HasExtension(file, ".cs"))
            return ProblemEndpoints.BadRequest("A .cs file is required in the 'file' field.");
        if (file!.Length > MaxSourceBytes)
            return ProblemEndpoints.BadRequest("The .cs file cannot exceed 1 MB.");

        if (await db.Problems.AsNoTracking().FirstOrDefaultAsync(p => p.Code == code, ct) is not { } problem)
            return ProblemEndpoints.ProblemNotFound(code);
        var cases = await db.ProblemIos
            .Where(i => i.ProblemCode == problem.Code).OrderBy(i => i.Number).Select(i => i.Number).ToListAsync(ct);
        if (cases.Count == 0)
            return ProblemEndpoints.Error(StatusCodes.Status409Conflict, $"Problem '{problem.Code}' has no test cases.");

        using var source = new MemoryStream();
        await file.CopyToAsync(source, ct);
        return TypedResults.Ok(await evaluation.EvaluateAsync(problem.Code, cases, source.ToArray(), ct));
    }
}
