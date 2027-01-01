using Judge.Api;
using Judge.Api.Data;
using Judge.Api.Endpoints;
using Judge.Api.Sandbox;
using Judge.Api.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOptions<JudgeOptions>()
    .BindConfiguration("Judge")
    .PostConfigure(options => options.ResolvePaths(builder.Environment.ContentRootPath));
builder.Services.AddDbContext<JudgeDbContext>((services, db) => db.UseSqlite(new SqliteConnectionStringBuilder
{
    DataSource = services.GetRequiredService<IOptions<JudgeOptions>>().Value.DatabasePath,
}.ToString()));
builder.Services.AddSingleton<ProblemFileStore>();
builder.Services.AddSingleton<CSharpCompiler>();
builder.Services.AddSingleton<AppContainerRunner>();
builder.Services.AddSingleton<OutputComparer>();
builder.Services.AddSingleton<EvaluationService>();
builder.Services.AddProblemDetails();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
    scope.ServiceProvider.GetRequiredService<JudgeDbContext>().Database.Migrate();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.MapProblemEndpoints();
app.MapEvaluateEndpoint();

app.Run();
