using System.Net;
using System.Net.Sockets;

namespace Judge.Tests;

/// <summary>Each program attempts something forbidden and prints the exact error it gets.</summary>
public sealed class IsolationTests(JudgeApp app) : IClassFixture<JudgeApp>
{
    private const string Denied = "UnauthorizedAccessException";

    private async Task AssertOutcome(string statement, string expected)
    {
        var (pass, observation) = await app.RunAsync(
            $$"""try { {{statement}}; Console.Write("PERMITIDO"); } catch (Exception e) { Console.Write(e.GetType().Name); }""",
            output: expected);
        Assert.True(pass, observation);
    }

    private static string Literal(string path) => $"@\"{path}\"";

    [Fact]
    public Task Can_read_and_write_its_own_folder() => AssertOutcome(
        "Directory.CreateDirectory(\"d\"); File.WriteAllText(\"d/a.txt\", \"x\"); if (File.ReadAllText(\"d/a.txt\") != \"x\") throw new Exception()",
        "PERMITIDO");

    [Fact]
    public Task Can_use_temporary_files() => AssertOutcome("File.Delete(Path.GetTempFileName())", "PERMITIDO");

    [Fact]
    public async Task Cannot_read_expected_output_or_database()
    {
        var code = await app.CreateProblemAsync(("", "secreto"));
        var output = Path.Combine(app.ProblemsPath, code, "output", $"{code}_1.out");
        Assert.True(File.Exists(output));
        Assert.True(File.Exists(app.DatabasePath));
        await AssertOutcome($"File.ReadAllText({Literal(output)})", Denied);
        await AssertOutcome($"File.ReadAllBytes({Literal(app.DatabasePath)})", Denied);
    }

    [Fact]
    public async Task Cannot_read_or_list_the_user_profile()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        await AssertOutcome($"Directory.GetFileSystemEntries({Literal(profile)})", Denied);
        await AssertOutcome($"File.ReadAllText({Literal(typeof(IsolationTests).Assembly.Location)})", Denied);
    }

    [Fact]
    public async Task Cannot_write_outside_its_folder()
    {
        var target = Path.Combine(app.Root, "fuera.txt");
        await AssertOutcome($"File.WriteAllText({Literal(target)}, \"x\")", Denied);
        await AssertOutcome("File.WriteAllText(\"../fuera.txt\", \"x\")", Denied);
        Assert.False(File.Exists(target));
        Assert.False(File.Exists(Path.Combine(app.RunsPath, "fuera.txt")));
    }

    [Fact]
    public async Task Cannot_open_network_connections()
    {
        // Real local server: without the sandbox, the connection would succeed.
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using (var control = new TcpClient())
            await control.ConnectAsync(IPAddress.Loopback, port, TestContext.Current.CancellationToken);

        listener.AcceptTcpClient().Dispose();

        static string Connect(string target) =>
            $"if (!new System.Net.Sockets.TcpClient().ConnectAsync({target}).Wait(2000)) throw new TimeoutException()";

        // Windows rejects external connections and silently drops local ones.
        await AssertOutcome(
            $"try {{ {Connect("\"1.1.1.1\", 443")}; }} catch (AggregateException e) when (e.InnerException is System.Net.Sockets.SocketException {{ SocketErrorCode: System.Net.Sockets.SocketError.AccessDenied }}) {{ throw new UnauthorizedAccessException(); }}",
            Denied);
        await AssertOutcome(Connect($"\"127.0.0.1\", {port}"), "TimeoutException");
        Assert.False(listener.Pending());
    }

    [Fact]
    public Task Cannot_start_other_processes() => AssertOutcome(
        "System.Diagnostics.Process.Start(@\"C:\\Windows\\System32\\whoami.exe\")", "Win32Exception");

    [Fact]
    public async Task Leaves_nothing_behind()
    {
        await AssertOutcome(
            "File.WriteAllText(\"a.txt\", \"x\"); File.SetAttributes(\"a.txt\", FileAttributes.ReadOnly)", "PERMITIDO");
        var packages = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");
        // Other parallel runs may have their folder alive for a moment.
        for (var i = 0; i < 100 && Directory.EnumerateDirectories(packages, "judge.*").Any(); i++)
            await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.Empty(Directory.EnumerateDirectories(packages, "judge.*"));
    }
}
