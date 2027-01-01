using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace RiverSentry.E2E.Tests;

/// <summary>One of the real applications, started from its build output on a free local port.</summary>
public sealed class AppProcess : IDisposable
{
    private readonly Process _process;
    private readonly StringBuilder _output = new();

    public string BaseUrl { get; private set; } = "";

    private AppProcess(Process process) => _process = process;

    public static async Task<AppProcess> StartAsync(string project, IDictionary<string, string> environment)
    {
        var testOutput = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
        var configuration = testOutput.Parent!.Name; // bin/{configuration}/{framework}
        var projectDirectory = Path.Combine(RepositoryRoot(), "src", project);
        var assembly = Path.Combine(projectDirectory, "bin", configuration, testOutput.Name, project + ".dll");

        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = projectDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        start.ArgumentList.Add(assembly);
        start.ArgumentList.Add("--urls");
        start.ArgumentList.Add("http://127.0.0.1:0");

        // Only local addresses: nothing inherited from this machine may point the apps elsewhere.
        foreach (var key in start.Environment.Keys.Where(k =>
                     k.StartsWith("ASPNETCORE_", StringComparison.OrdinalIgnoreCase)
                     || k.StartsWith("ConnectionStrings", StringComparison.OrdinalIgnoreCase)
                     || k.StartsWith("Api__", StringComparison.OrdinalIgnoreCase)
                     || k.StartsWith("Assistant__", StringComparison.OrdinalIgnoreCase)).ToList())
            start.Environment.Remove(key);
        foreach (var (key, value) in environment)
            start.Environment[key] = value;

        var app = new AppProcess(new Process { StartInfo = start });
        var listening = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

        void OnLine(object _, DataReceivedEventArgs e)
        {
            if (e.Data is null) return;
            lock (app._output) app._output.AppendLine(e.Data);
            var match = Regex.Match(e.Data, @"Now listening on: (http://\S+)");
            if (match.Success) listening.TrySetResult(match.Groups[1].Value);
        }

        app._process.OutputDataReceived += OnLine;
        app._process.ErrorDataReceived += OnLine;
        app._process.EnableRaisingEvents = true;
        app._process.Exited += (_, _) => listening.TrySetException(new InvalidOperationException("Process exited."));
        app._process.Start();
        app._process.BeginOutputReadLine();
        app._process.BeginErrorReadLine();

        try
        {
            app.BaseUrl = await listening.Task.WaitAsync(TimeSpan.FromMinutes(3));
            return app;
        }
        catch (Exception ex)
        {
            var log = app.Output;
            app.Dispose();
            throw new InvalidOperationException($"{project} did not start ({assembly}).\n{log}", ex);
        }
    }

    public string Output
    {
        get { lock (_output) return _output.ToString(); }
    }

    public static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "RiverSentry.sln")))
                return directory.FullName;
        throw new InvalidOperationException("RiverSentry.sln was not found above the test output folder.");
    }

    public void Dispose()
    {
        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
                _process.WaitForExit(10_000);
            }
        }
        catch (InvalidOperationException)
        {
            // The process never started or is already gone.
        }
        _process.Dispose();
    }
}
