namespace Judge.Api;

/// <summary>"Judge" section of appsettings.json. Relative paths start from the application root.</summary>
public sealed class JudgeOptions
{
    public string DatabasePath { get; set; } = "judge.db";
    public string ProblemsPath { get; set; } = "problems";
    public string SandboxPath { get; set; } = "runs";
    public int TimeLimitMs { get; set; } = 5000;
    public int MemoryLimitMb { get; set; } = 256;
    public int OutputLimitMb { get; set; } = 16;
    public int MaxParallelRuns { get; set; } = 2;

    public void ResolvePaths(string root)
    {
        DatabasePath = Path.GetFullPath(DatabasePath, root);
        ProblemsPath = Path.GetFullPath(ProblemsPath, root);
        SandboxPath = Path.GetFullPath(SandboxPath, root);
    }
}
