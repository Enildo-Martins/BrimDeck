using System.Diagnostics;
using System.Text;
using BrimDeck.Protocol;

// brim-notify command lookup, arguments, refusal and process exit status.
internal static class NotifyRunTests
{
    internal static async Task Run(Action<string, bool> check)
    {
        WindowsProgramSearch(check);
        ProgramSearch(check);
        Builtins(check);
        RejectedArguments(check);
        CmdThroughCmd(check);
        ExitCodes(check);
        await NotFoundIsReported(check);
    }

    private static void WindowsProgramSearch(Action<string, bool> check)
    {
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"C:\tools\git.exe", @"C:\scripts\build.bat", @"C:\work\make.exe", @"C:\work\run.cmd" };
        const string path = @"C:\tools;relative\dir;""C:\scripts"";;", pathExt = ".COM;.EXE;.BAT;.CMD";
        // Found with the extension as PATHEXT spells it; Windows paths compare without case.
        string? Find(string name) => WindowsPrograms.Find(name, path, pathExt, files.Contains)?.ToLowerInvariant();
        check("A bare name is found in PATH with PATHEXT", Find("git") == @"c:\tools\git.exe" && Find("build") == @"c:\scripts\build.bat");
        check("A name with its extension is found as it is", Find("build.bat") == @"c:\scripts\build.bat" && Find("git.exe") == @"c:\tools\git.exe");
        check("A program only in some other folder is not found by its bare name", Find("make") is null && Find("run") is null);
        check("A relative PATH entry is skipped", WindowsPrograms.Find("x", @"relative", pathExt, name => name.EndsWith(@"relative\x.exe", StringComparison.OrdinalIgnoreCase)) is null);
        check("A name with a folder is taken as written", Find(@"C:\work\make") == @"c:\work\make.exe" && Find(@"C:\work\run.cmd") == @"c:\work\run.cmd");
        check("Wildcards and empty names find nothing", Find("") is null && Find("g*t") is null);
        check("Executables start directly; batch files and scripts go through cmd",
            WindowsPrograms.RunsDirectly(@"C:\tools\git.exe") && WindowsPrograms.RunsDirectly(@"C:\x\a.COM") && !WindowsPrograms.RunsDirectly(@"C:\scripts\build.bat"));
        check("cmd's own commands are known", WindowsPrograms.IsBuiltin("echo") && WindowsPrograms.IsBuiltin("DIR") && !WindowsPrograms.IsBuiltin("git"));
    }

    private static void ProgramSearch(Action<string, bool> check)
    {
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"C:\BrimDeck\git.exe", @"C:\tools\git.exe", @"C:\scripts\tool.py", @"C:\scripts\a.ps1" };
        const string pathExt = ".COM;.EXE;.BAT;.CMD";
        // Found with the extension as PATHEXT spells it; Windows paths compare without case.
        string? Find(string name, string path, string? skip = null) => WindowsPrograms.Find(name, path, pathExt, files.Contains, skip) is { } found ? files.First(file => file.Equals(found, StringComparison.OrdinalIgnoreCase)) : null;
        check("BrimDeck's folder in PATH is skipped", Find("git", @"C:\BrimDeck;C:\tools", @"C:\BrimDeck\") == @"C:\tools\git.exe"
            && Find("git", @"""C:\BrimDeck\"";C:\tools", @"C:\brimdeck") == @"C:\tools\git.exe");
        check("Without it, PATH's first match wins", Find("git", @"C:\BrimDeck;C:\tools") == @"C:\BrimDeck\git.exe");
        check("A script with its own extension is found in PATH", Find("tool.py", @"C:\scripts") == @"C:\scripts\tool.py" && Find("a.ps1", @"C:\scripts") == @"C:\scripts\a.ps1");
        check("A script is never run directly", !WindowsPrograms.RunsDirectly(@"C:\scripts\tool.py"));
        check("A name without an extension is not found as a bare file", WindowsPrograms.Find("tool", @"C:\scripts", pathExt, name => name == @"C:\scripts\tool") is null);
    }

    private static void Builtins(Action<string, bool> check)
    {
        check("Call and start read their arguments again and are refused", WindowsPrograms.Reparses("call") && WindowsPrograms.Reparses("START")
            && !WindowsPrograms.Reparses("echo") && !WindowsPrograms.Reparses("callme"));
        check("They are no builtins run through cmd any more", !WindowsPrograms.IsBuiltin("call") && !WindowsPrograms.IsBuiltin("start") && WindowsPrograms.IsBuiltin("echo"));
    }

    private static void RejectedArguments(Action<string, bool> check)
    {
        check("A line break or NUL in a batch argument is refused",
            new[] { "a\nb", "a\rb", "a\0b" }.All(value => WindowsPrograms.CmdArguments(@"C:\b.bat", [value], false) is null));
        check("A program path with a quote or a trailing backslash is refused",
            WindowsPrograms.CmdArguments("C:\\a\"b.bat", [], false) is null && WindowsPrograms.CmdArguments(@"C:\a\", [], false) is null);
    }

    private static void CmdThroughCmd(Action<string, bool> check)
    {
        if (!OperatingSystem.IsWindows()) return;
        var folder = Path.Combine(Path.GetTempPath(), "BrimDeck-wsl2-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            // Prints its arguments without running anything in them: %1 inside brackets, and %~1 through a variable read
            // with delayed expansion, which does not expand what it reads.
            var batch = Path.Combine(folder, "args.bat");
            File.WriteAllText(batch, string.Join("\r\n",
                "@echo off", "chcp 65001 >nul", "echo 1=[%1]", "echo 2=[%2]", "set \"v=%~1\"", "setlocal enabledelayedexpansion", "echo t=[!v!]", "endlocal", ""), new UTF8Encoding(false));
            // The usual way a build script reads its first argument.
            var release = Path.Combine(folder, "release.bat");
            File.WriteAllText(release, string.Join("\r\n", "@echo off", "if \"%1\"==\"release\" echo matched", "set NAME=%1", "echo name=%NAME%", "exit /b 7", ""));
            var lines = Run(release, false, "release");
            check("if \"%1\"==\"release\" matches again, and set takes no quotes", lines.SequenceEqual(["matched", "name=release"]));
            check("A batch file's own exit code comes back", Run(release, false, out int code, "x") is not null && code == 7);
            lines = Run(batch, false, "release");
            check("A plain argument arrives unquoted", lines.Contains("1=[release]") && lines.Contains("2=[]"));
            lines = Run(batch, false, "a b", "c");
            check("An argument with a space is one argument", lines.Contains("1=[\"a b\"]") && lines.Contains("t=[a b]") && lines.Contains("2=[c]"));
            lines = Run(batch, false, "Release %s");
            check("npm's %s is passed as it is", lines.Contains("t=[Release %s]"));
            lines = Run(batch, false, "%PATH%", "%~1%");
            check("A variable is not expanded", lines.Contains("t=[%PATH%]") && lines.Contains("2=[\"%~1%\"]"));
            lines = Run(batch, false, "!OS!");
            check("! is passed as it is", lines.Contains("t=[!OS!]"));
            lines = Run(batch, false, "&|^<>()");
            check("cmd's special characters arrive literally", lines.Contains("t=[&|^<>()]"));
            lines = Run(batch, false, "x\" & echo INJECTED & \"", "a & echo INJECTED", "(echo INJECTED)", "^& echo INJECTED");
            check("Nothing in an argument runs as a command", !lines.Any(line => line.StartsWith("INJECTED", StringComparison.Ordinal)) && lines.Contains("2=[\"a & echo INJECTED\"]"));
            lines = Run(batch, false, "中文 ✓");
            check("Letters beyond ASCII arrive intact", lines.Contains("t=[中文 ✓]"));
            lines = Run("echo", true, "hello");
            check("echo hello prints hello, not \"hello\"", lines.SequenceEqual(["hello"]));
            lines = Run("echo", true, "a & echo INJECTED");
            check("A builtin's arguments do not run either", lines.SequenceEqual(["\"a & echo INJECTED\""]));
        }
        finally { try { Directory.Delete(folder, true); } catch (IOException) { } }
    }

    private static List<string> Run(string program, bool builtin, params string[] arguments) => Run(program, builtin, out _, arguments) ?? [];

    private static List<string>? Run(string program, bool builtin, out int code, params string[] arguments)
    {
        code = -1;
        var line = WindowsPrograms.CmdArguments(program, arguments, builtin);
        if (line is null) return null;
        // Its own hidden console: chcp must not change the test runner's.
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), line)
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8 };
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        code = process.ExitCode;
        return output.Split('\n').Select(text => text.TrimEnd('\r', ' ')).Where(text => text.Length > 0).ToList();
    }

    private static void ExitCodes(Action<string, bool> check)
    {
        var error = Console.Error;
        Console.SetError(TextWriter.Null);
        try
        {
            check("brim-notify's exit codes: unreachable, refused, delivered, filtered",
                NotifyCli.Report(null, "x") == NotifyCli.Unreachable && NotifyCli.Report(NoticeProtocol.Reply(NoticeResults.Rejected, "bad-time"), "x") == NotifyCli.Refused
                && NotifyCli.Report(NoticeProtocol.Reply(NoticeResults.Accepted), "x") == 0 && NotifyCli.Report(NoticeProtocol.Reply(NoticeResults.Filtered), "x") == 0);
        }
        finally { Console.SetError(error); }
    }

    private static async Task NotFoundIsReported(Action<string, bool> check)
    {
        var sent = new List<NoticeMessage>();
        var sender = new NotifySender("1",
            message => { sent.Add(message); return Task.FromResult<NoticeMessage?>(NoticeProtocol.Reply(NoticeResults.Accepted)); },
            _ => (null, WindowsPrograms.NotFound, true), "x", "x");
        int code = await NotifyCli.RunAsync(NotifyCommandLine.Parse(["run", "--", "nope", "a"]), sender);
        check("A program not found exits with 9009 and reports its run", code == 9009 && sent is [{ ExitCode: 9009 }]);
        sent.Clear();
        var quiet = sender with { Start = _ => (null, NotifyCli.Usage, false) };
        check("A refused start reports nothing", await NotifyCli.RunAsync(NotifyCommandLine.Parse(["run", "--", "x"]), quiet) == NotifyCli.Usage && sent.Count == 0);
    }
}
