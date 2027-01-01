using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.Win32.SafeHandles;
using static Judge.Api.Sandbox.NativeMethods;

namespace Judge.Api.Sandbox;

public enum RunStatus { Exited, TimeLimit, OutputLimit }

public sealed record RunResult(RunStatus Status, int ExitCode, byte[] Stdout, string Stderr);

/// <summary>
/// Runs a .NET program in an isolated process: an AppContainer without capabilities (no network) that can only
/// write to its own folder, inside a Job Object that limits memory and processes.
/// If the isolation cannot be created it throws an exception; it never runs without it.
/// </summary>
public sealed partial class AppContainerRunner : IDisposable
{
    private const int StderrLimit = 64 * 1024;

    // ...\dotnet\shared\Microsoft.NETCore.App\11.x\ -> ...\dotnet\dotnet.exe
    private static readonly string DotnetPath =
        Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "..", "dotnet.exe"));

    private readonly JudgeOptions _options;
    private readonly ILogger<AppContainerRunner> _logger;
    private readonly SemaphoreSlim _slots;

    public AppContainerRunner(IOptions<JudgeOptions> options, ILogger<AppContainerRunner> logger)
    {
        _options = options.Value;
        _logger = logger;
        _slots = new SemaphoreSlim(_options.MaxParallelRuns);
    }

    public void Dispose() => _slots.Dispose();

    /// <param name="files">Files placed in the run folder.</param>
    /// <param name="assemblyName">The .dll from <paramref name="files"/> to run.</param>
    public async Task<RunResult> RunAsync(
        IReadOnlyDictionary<string, byte[]> files, string assemblyName, ReadOnlyMemory<byte> stdin, CancellationToken ct)
    {
        await _slots.WaitAsync(ct);
        try
        {
            return await Task.Factory.StartNew(
                () => Run(files, assemblyName, stdin, ct), ct, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }
        finally
        {
            _slots.Release();
        }
    }

    private RunResult Run(
        IReadOnlyDictionary<string, byte[]> files, string assemblyName, ReadOnlyMemory<byte> stdin, CancellationToken ct)
    {
        // A different profile per run: two simultaneous submissions cannot see each other.
        var id = Guid.NewGuid().ToString("N");
        var profile = "judge." + id;
        var workDir = Path.Combine(_options.SandboxPath, id);

        Marshal.ThrowExceptionForHR(CreateAppContainerProfile(profile, profile, profile, 0, 0, out var sid));
        try
        {
            // Windows creates a writable folder for the profile. It is deleted before running
            // so that the only location with write permission is workDir.
            var profileDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages", profile);
            if (Directory.Exists(profileDir))
                Directory.Delete(profileDir, recursive: true);

            var directory = Directory.CreateDirectory(workDir);
            GrantAccess(directory, new SecurityIdentifier(sid));
            // Windows redirects TEMP to this path, relative to the LOCALAPPDATA the process receives (workDir).
            directory.CreateSubdirectory(Path.Combine("Packages", profile, "AC", "Temp"));
            foreach (var (name, content) in files)
                File.WriteAllBytes(Path.Combine(workDir, name), content);

            return Execute(workDir, assemblyName, sid, stdin, ct);
        }
        finally
        {
            FreeSid(sid);
            var result = DeleteAppContainerProfile(profile);
            if (result < 0)
                LogProfileNotDeleted(Marshal.GetExceptionForHR(result), profile);
            DeleteDirectory(workDir);
        }
    }

    private RunResult Execute(
        string workDir, string assemblyName, nint sid, ReadOnlyMemory<byte> stdin, CancellationToken ct)
    {
        using var job = CreateJob();
        using var stdinPipe = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable);
        using var stdoutPipe = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
        using var stderrPipe = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);

        using var process = StartProcess(workDir, assemblyName, sid, job, stdinPipe, stdoutPipe, stderrPipe);
        stdinPipe.DisposeLocalCopyOfClientHandle();
        stdoutPipe.DisposeLocalCopyOfClientHandle();
        stderrPipe.DisposeLocalCopyOfClientHandle();

        using var killOnCancel = ct.Register(() => TerminateJobObject(job, 1));

        var outputExceeded = false;
        var writer = StartThread(() =>
        {
            try
            {
                stdinPipe.Write(stdin.Span);
            }
            catch (IOException e) when (IsPipeClosed(e))
            {
                // This is valid and does not affect the verdict. Any other error fails the run.
                LogInputNotFullyRead(Path.GetFileName(workDir));
            }
            finally
            {
                stdinPipe.Dispose();
            }
        });
        var stdout = StartThread(() => ReadLimited(stdoutPipe, _options.OutputLimitMb * 1024 * 1024, () =>
        {
            outputExceeded = true;
            TerminateJobObject(job, 1);
        }));
        var stderr = StartThread(() => ReadLimited(stderrPipe, StderrLimit, onExceeded: null));

        var wait = WaitForSingleObject(process, (uint)_options.TimeLimitMs);
        if (wait is not (WAIT_OBJECT_0 or WAIT_TIMEOUT))
            throw new Win32Exception();
        // If this fails, the process may still be alive: closing the job on the way out kills it.
        if (!TerminateJobObject(job, 1) || WaitForSingleObject(process, uint.MaxValue) != WAIT_OBJECT_0)
            throw new Win32Exception();

        writer.GetAwaiter().GetResult();
        var output = stdout.GetAwaiter().GetResult();
        var errors = Encoding.UTF8.GetString(stderr.GetAwaiter().GetResult());
        ct.ThrowIfCancellationRequested();

        // Without this check, a failure would look like exit code 0: a successful run.
        if (!GetExitCodeProcess(process, out var exitCode))
            throw new Win32Exception();
        var status = outputExceeded ? RunStatus.OutputLimit
            : wait == WAIT_TIMEOUT ? RunStatus.TimeLimit
            : RunStatus.Exited;
        return new RunResult(status, unchecked((int)exitCode), output, errors);
    }

    private unsafe SafeFileHandle CreateJob()
    {
        var job = CreateJobObjectW(0, 0);
        if (job.IsInvalid)
            throw new Win32Exception();

        var limits = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            LimitFlags = JOB_OBJECT_LIMIT_ACTIVE_PROCESS | JOB_OBJECT_LIMIT_PROCESS_MEMORY
                | JOB_OBJECT_LIMIT_DIE_ON_UNHANDLED_EXCEPTION | JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE,
            ActiveProcessLimit = 1,
            ProcessMemoryLimit = (nuint)_options.MemoryLimitMb * 1024 * 1024,
        };
        var ui = JOB_OBJECT_UILIMIT_ALL;
        if (!SetInformationJobObject(job, JobObjectExtendedLimitInformation, &limits, sizeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION))
            || !SetInformationJobObject(job, JobObjectBasicUIRestrictions, &ui, sizeof(uint)))
        {
            var error = new Win32Exception();
            job.Dispose();
            throw error;
        }
        return job;
    }

    private static unsafe SafeProcessHandle StartProcess(
        string workDir, string assemblyName, nint sid, SafeFileHandle job,
        AnonymousPipeServerStream stdin, AnonymousPipeServerStream stdout, AnonymousPipeServerStream stderr)
    {
        var handles = stackalloc nint[3];
        handles[0] = stdin.ClientSafePipeHandle.DangerousGetHandle();
        handles[1] = stdout.ClientSafePipeHandle.DangerousGetHandle();
        handles[2] = stderr.ClientSafePipeHandle.DangerousGetHandle();
        var jobHandle = job.DangerousGetHandle();
        var capabilities = new SECURITY_CAPABILITIES { AppContainerSid = sid };

        nuint size = 0;
        InitializeProcThreadAttributeList(0, 3, 0, ref size);
        var attributes = Marshal.AllocHGlobal((nint)size);
        var initialized = false;
        try
        {
            initialized = InitializeProcThreadAttributeList(attributes, 3, 0, ref size);
            if (!initialized
                || !UpdateProcThreadAttribute(attributes, 0, PROC_THREAD_ATTRIBUTE_SECURITY_CAPABILITIES,
                    &capabilities, (nuint)sizeof(SECURITY_CAPABILITIES), 0, 0)
                || !UpdateProcThreadAttribute(attributes, 0, PROC_THREAD_ATTRIBUTE_HANDLE_LIST,
                    handles, (nuint)(3 * sizeof(nint)), 0, 0)
                || !UpdateProcThreadAttribute(attributes, 0, PROC_THREAD_ATTRIBUTE_JOB_LIST,
                    &jobHandle, (nuint)sizeof(nint), 0, 0))
                throw new Win32Exception();

            var startup = new STARTUPINFOEXW
            {
                cb = sizeof(STARTUPINFOEXW),
                dwFlags = STARTF_USESTDHANDLES,
                hStdInput = handles[0],
                hStdOutput = handles[1],
                hStdError = handles[2],
                lpAttributeList = attributes,
            };
            PROCESS_INFORMATION info;
            var commandLine = $"\"{DotnetPath}\" exec \"{Path.Combine(workDir, assemblyName)}\"\0".ToCharArray();

            fixed (char* application = DotnetPath, command = commandLine, environment = BuildEnvironment(workDir), cwd = workDir)
            {
                if (!CreateProcessW(application, command, 0, 0, inheritHandles: true,
                        EXTENDED_STARTUPINFO_PRESENT | CREATE_UNICODE_ENVIRONMENT | DETACHED_PROCESS,
                        environment, cwd, &startup, &info))
                    throw new Win32Exception();
            }

            CloseHandle(info.hThread);
            return new SafeProcessHandle(info.hProcess, ownsHandle: true);
        }
        finally
        {
            if (initialized)
                DeleteProcThreadAttributeList(attributes);
            Marshal.FreeHGlobal(attributes);
        }
    }

    /// <summary>Minimal environment: no server variables are inherited.</summary>
    private static string BuildEnvironment(string workDir)
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var variables = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["DOTNET_EnableDiagnostics"] = "0",
            // Same number and date format regardless of the server language (3.14, not 3,14).
            ["DOTNET_SYSTEM_GLOBALIZATION_INVARIANT"] = "1",
            ["LOCALAPPDATA"] = workDir,
            ["PATH"] = Path.Combine(windows, "System32"),
            ["SystemRoot"] = windows,
            ["TEMP"] = workDir,
            ["TMP"] = workDir,
        };
        return string.Concat(variables.Select(v => $"{v.Key}={v.Value}\0")) + "\0";
    }

    private static void GrantAccess(DirectoryInfo directory, SecurityIdentifier sid)
    {
        var acl = directory.GetAccessControl();
        acl.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.Modify,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None, AccessControlType.Allow));
        directory.SetAccessControl(acl);
    }

    /// <summary>Reads to the end, but only keeps the first <paramref name="limit"/> bytes.</summary>
    private static byte[] ReadLimited(Stream stream, int limit, Action? onExceeded)
    {
        var result = new MemoryStream();
        var buffer = new byte[16 * 1024];
        int read;
        while ((read = stream.Read(buffer)) > 0)
        {
            var keep = Math.Min(read, limit - (int)result.Length);
            result.Write(buffer, 0, keep);
            if (keep < read)
                onExceeded?.Invoke();
        }
        return result.ToArray();
    }

    private static Task StartThread(Action action) =>
        Task.Factory.StartNew(action, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private static Task<T> StartThread<T>(Func<T> action) =>
        Task.Factory.StartNew(action, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    /// <summary>The other end of the pipe was closed: the program exited or closed its input.</summary>
    private static bool IsPipeClosed(IOException e) =>
        (e.HResult & 0xFFFF) is ERROR_BROKEN_PIPE or ERROR_NO_DATA or ERROR_PIPE_NOT_CONNECTED;

    private void DeleteDirectory(string path)
    {
        // The antivirus may briefly hold on to the dll that was just run.
        for (var attempt = 1; Directory.Exists(path); attempt++)
        {
            try
            {
                // Links are not followed: the program may have created one pointing outside its folder.
                var options = new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    AttributesToSkip = FileAttributes.ReparsePoint,
                };
                foreach (var file in Directory.EnumerateFiles(path, "*", options))
                    File.SetAttributes(file, FileAttributes.Normal);
                Directory.Delete(path, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (attempt == 10)
                {
                    // The verdict is still valid, so the run does not fail, but the folder needs attention.
                    LogFolderNotDeleted(e, path);
                    return;
                }
                Thread.Sleep(50);
            }
        }
    }

    [LoggerMessage(LogLevel.Debug, "Run {RunId} ended without reading all of its input")]
    private partial void LogInputNotFullyRead(string runId);

    [LoggerMessage(LogLevel.Warning, "Could not delete the AppContainer profile {Profile}")]
    private partial void LogProfileNotDeleted(Exception? exception, string profile);

    [LoggerMessage(LogLevel.Warning, "Could not delete the run folder {Path}")]
    private partial void LogFolderNotDeleted(Exception exception, string path);
}
