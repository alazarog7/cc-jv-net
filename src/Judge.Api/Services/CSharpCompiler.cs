using System.Globalization;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace Judge.Api.Services;

/// <summary><see cref="Files"/> is null if compilation failed; <see cref="Errors"/> explains why.</summary>
public sealed record CompilationResult(IReadOnlyDictionary<string, byte[]>? Files, string Errors);

/// <summary>
/// Compiles in memory with Roslyn. "dotnet build" is not used because MSBuild could run
/// code from the submission (#:package, #:property directives) outside the sandbox.
/// </summary>
public sealed class CSharpCompiler
{
    public const string AssemblyFile = "Solution.dll";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Latest);

    // The global usings that ImplicitUsings adds to a console project, and UTF-8 input/output:
    // when running without a console, .NET would use the Windows ANSI encoding.
    private static readonly SyntaxTree Prelude = CSharpSyntaxTree.ParseText("""
        global using System;
        global using System.Collections.Generic;
        global using System.IO;
        global using System.Linq;
        global using System.Net.Http;
        global using System.Threading;
        global using System.Threading.Tasks;

        file static class JudgePrelude
        {
            [global::System.Runtime.CompilerServices.ModuleInitializer]
            internal static void UseUtf8()
            {
                global::System.Console.InputEncoding = new global::System.Text.UTF8Encoding(false);
                global::System.Console.OutputEncoding = new global::System.Text.UTF8Encoding(false);
            }
        }
        """, ParseOptions, "Prelude.cs");

    private static readonly byte[] RuntimeConfig = Encoding.UTF8.GetBytes($$"""
        {
          "runtimeOptions": {
            "tfm": "net{{Environment.Version.Major}}.0",
            "framework": { "name": "Microsoft.NETCore.App", "version": "{{Environment.Version.Major}}.0.0" }
          }
        }
        """);

    private static readonly Lazy<MetadataReference[]> References = new(LoadReferences);

    public CompilationResult Compile(byte[] source, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Timeout);
        try
        {
            var text = SourceText.From(source, source.Length, Encoding.UTF8);
            var tree = CSharpSyntaxTree.ParseText(text, ParseOptions, "Solution.cs", timeout.Token);
            var compilation = CSharpCompilation.Create("Solution", [Prelude, tree], References.Value,
                new CSharpCompilationOptions(OutputKind.ConsoleApplication,
                    optimizationLevel: OptimizationLevel.Release, allowUnsafe: true));

            using var dll = new MemoryStream();
            var result = compilation.Emit(dll, cancellationToken: timeout.Token);
            if (!result.Success)
            {
                var errors = result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error);
                // Diagnostic.ToString() would use the language of the machine.
                return new CompilationResult(null, string.Join('\n', errors.Select(d =>
                    CSharpDiagnosticFormatter.Instance.Format(d, CultureInfo.InvariantCulture))));
            }

            return new CompilationResult(new Dictionary<string, byte[]>
            {
                [AssemblyFile] = dll.ToArray(),
                ["Solution.runtimeconfig.json"] = RuntimeConfig,
            }, "");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new CompilationResult(null, "Compilation exceeded the time limit.");
        }
    }

    private static MetadataReference[] LoadReferences() =>
        [.. Directory.EnumerateFiles(RuntimeEnvironment.GetRuntimeDirectory(), "*.dll")
            .Where(IsManaged)
            .Select(path => MetadataReference.CreateFromFile(path))];

    private static bool IsManaged(string path)
    {
        using var pe = new PEReader(File.OpenRead(path));
        return pe.HasMetadata;
    }
}
