# C# Online Judge

A .NET 11 + SQLite API that compiles a `.cs` file, runs it in isolation against each test case and compares its output.

Requirements: Windows 10 or later, the .NET 11 SDK and `git` on the PATH. Administrator rights are not needed.

```powershell
dotnet run --project src/Judge.Api      # http://localhost:5080
dotnet test --solution CcJvNet.slnx
```

## Usage

```bash
curl -X POST localhost:5080/api/problem -H "Content-Type: application/json" -d '{"code":"789","name":"Double"}'
curl -X PUT  localhost:5080/api/problem/789 -H "Content-Type: application/json" -d '{"name":"The double"}'
curl -X POST localhost:5080/api/problem/789/io -F input=@input.txt -F output=@output.txt
curl -X DELETE localhost:5080/api/problem/789/io/1
curl -X POST localhost:5080/api/problem/evaluate -F code=789 -F file=@solution.cs
```

The program reads from standard input and writes to standard output. The comparison ignores CRLF/LF differences,
trailing whitespace on each line and trailing blank lines.

### Ready-to-run example

`samples/judge.http` creates problem 2027-1, uploads the cases in `samples/2027-1/` and evaluates `solucion.cs`.
Visual Studio's `.http` editor does not attach files; with the API running and Node.js installed, send it from the terminal:

```powershell
cd samples
npx httpyac send judge.http --all
```

It also works in VS Code with the httpYac extension. The `.in`/`.out` files are sent with a `.txt` name, the only
extension the API accepts. Repeating the upload adds new cases; it does not replace the existing ones.

## Configuration

The `Judge` section of `src/Judge.Api/appsettings.json` sets paths, time limit (includes .NET startup), memory,
output size and concurrent runs. .NET reserves part of the memory limit: the managed heap
gets 75% of it.

## Isolation

Each case runs in its own process inside a Windows AppContainer and a Job Object: no network, no
child processes, and write access only to its temporary folder (`runs/{id}`), which is deleted when it finishes. It can read
that folder and the system and program files that Windows exposes to every AppContainer, which are needed to start .NET.

The API has no authentication and the diff reveals the expected output, so it should not be exposed to the Internet as is.
