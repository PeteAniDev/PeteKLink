using System.Diagnostics;
using System.Text;

namespace PeteKLink.Git;

public sealed record GitResult(int ExitCode, string Output, string Error)
{
    public bool Ok => ExitCode == 0;
}

/// <summary>Runs git.exe and captures its output. All calls are asynchronous and never show a console window.</summary>
public static class GitRunner
{
    public static string GitExecutable { get; set; } = "git";

    static readonly string[] GlobalArgs = { "--no-pager", "-c", "core.quotepath=off", "-c", "color.ui=never" };

    static ProcessStartInfo CreateStartInfo(string workDir, IEnumerable<string> args, bool binaryOutput)
    {
        var psi = new ProcessStartInfo(GitExecutable)
        {
            WorkingDirectory = workDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardErrorEncoding = Encoding.UTF8,
        };
        if (!binaryOutput) psi.StandardOutputEncoding = new UTF8Encoding(false);
        foreach (var a in GlobalArgs) psi.ArgumentList.Add(a);
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
        return psi;
    }

    public static Task<GitResult> RunAsync(string workDir, params string[] args) =>
        RunAsync(workDir, (IEnumerable<string>)args, CancellationToken.None);

    public static async Task<GitResult> RunAsync(string workDir, IEnumerable<string> args, CancellationToken ct)
    {
        using var p = new Process { StartInfo = CreateStartInfo(workDir, args, false) };
        p.Start();
        var stdout = p.StandardOutput.ReadToEndAsync(ct);
        var stderr = p.StandardError.ReadToEndAsync(ct);
        try
        {
            await p.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch { /* already gone */ }
            throw;
        }
        return new GitResult(p.ExitCode, await stdout, await stderr);
    }

    public static async Task<(int ExitCode, byte[] Data)> RunBytesAsync(string workDir, params string[] args)
    {
        using var p = new Process { StartInfo = CreateStartInfo(workDir, args, true) };
        p.Start();
        using var ms = new MemoryStream();
        var copy = p.StandardOutput.BaseStream.CopyToAsync(ms);
        var stderr = p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync();
        await copy;
        await stderr;
        return (p.ExitCode, ms.ToArray());
    }
}
