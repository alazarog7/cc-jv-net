namespace Judge.Tests;

public sealed class LimitTests(JudgeApp app) : IClassFixture<JudgeApp>
{
    [Fact]
    public async Task Infinite_loop_hits_the_time_limit() =>
        Assert.Equal((false, "Time limit exceeded"), await app.RunAsync("while (true) { }"));

    [Fact]
    public async Task Endless_output_hits_the_output_limit() =>
        Assert.Equal((false, "Output limit exceeded"),
            await app.RunAsync("var s = new string('x', 65536); while (true) Console.Write(s);"));

    [Fact]
    public async Task Managed_memory_is_limited()
    {
        var (pass, observation) = await app.RunAsync(
            "var l = new List<byte[]>(); for (var i = 0; i < 1000; i++) { var b = new byte[1 << 20]; Array.Fill(b, (byte)1); l.Add(b); } Console.Write(l.Count);",
            output: "1000");
        Assert.False(pass);
        Assert.StartsWith("Memory limit exceeded", observation);
    }

    [Fact]
    public async Task Native_memory_is_limited()
    {
        var (_, observation) = await app.RunAsync(
            "System.Runtime.InteropServices.Marshal.AllocHGlobal(300 << 20);");
        Assert.StartsWith("Memory limit exceeded", observation);
    }

    [Fact]
    public async Task A_reasonable_amount_of_memory_is_allowed() =>
        Assert.Equal((true, ""), await app.RunAsync(
            "var a = new int[25_000_000]; Array.Fill(a, 1); Console.Write(a.Sum());", output: "25000000"));
}
