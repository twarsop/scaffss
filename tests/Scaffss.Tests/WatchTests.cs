using System.Diagnostics;

namespace Scaffss.Tests;

[TestFixture]
public class WatchTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private sealed class Running : IDisposable
    {
        private readonly CancellationTokenSource _cts = new();
        private readonly StringWriter _out = new();
        private readonly StringWriter _err = new();
        private readonly TextWriter _syncOut;
        private readonly TextWriter _syncErr;

        public Running(string input, string output, TimeSpan debounce)
        {
            _syncOut = TextWriter.Synchronized(_out);
            _syncErr = TextWriter.Synchronized(_err);
            var token = _cts.Token;
            Task = System.Threading.Tasks.Task.Run(() =>
                Watcher.Run(new BuildOptions(input, output, true), _syncOut, _syncErr, token, debounce));
        }

        public Task<int> Task { get; }

        public string StdOut
        {
            get
            {
                lock (_syncOut) return _out.ToString();
            }
        }

        public string StdErr
        {
            get
            {
                lock (_syncErr) return _err.ToString();
            }
        }

        public int Rebuilds => StdOut.Split('\n').Count(l => l.StartsWith("Rebuild #", StringComparison.Ordinal));

        public int Builds => StdOut.Split('\n').Count(l => l.TrimEnd() == "Construction complete");

        public void Cancel() => _cts.Cancel();

        public void Dispose()
        {
            _cts.Cancel();
            try
            {
                Task.Wait(TimeSpan.FromSeconds(5));
            }
            catch (AggregateException)
            {
            }

            _cts.Dispose();
        }
    }

    private static bool WaitFor(Func<bool> condition, TimeSpan? timeout = null)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < (timeout ?? Timeout))
        {
            try
            {
                if (condition()) return true;
            }
            catch (IOException)
            {
            }

            Thread.Sleep(10);
        }

        return false;
    }

    private static bool OutputIs(TestSite site, string path, string expected) =>
        site.OutputExists(path) && site.ReadOutput(path) == expected;

    // Starts the watcher and waits for the initial build plus a short settle, so FSEvents
    // can't attribute earlier setup writes to a later "change".
    private static Running Start(TestSite site, string? output = null, int debounceMs = 50)
    {
        Thread.Sleep(300);
        var run = new Running(site.Input, output ?? site.Output, TimeSpan.FromMilliseconds(debounceMs));
        Assert.That(WaitFor(() => run.Builds >= 1), "initial build did not complete");
        Thread.Sleep(300);
        return run;
    }

    // Runs `change`, then asserts the output reflects it within 2 s.
    private static void AssertRebuilds(Running run, Action change, Func<bool> reflected)
    {
        var sw = Stopwatch.StartNew();
        change();
        Assert.That(WaitFor(reflected), "output did not reflect the change");
        Assert.That(sw.Elapsed, Is.LessThan(TimeSpan.FromSeconds(2)));
        Assert.That(run.Rebuilds, Is.GreaterThanOrEqualTo(1));
    }

    [Test]
    public void InitialBuildRunsAtStartup()
    {
        using var site = new TestSite();
        site.Write("scaffold/index.html", "<p>hello</p>\n");
        using var run = new Running(site.Input, site.Output, TimeSpan.FromMilliseconds(50));
        Assert.That(WaitFor(() => OutputIs(site, "index.html", "<p>hello</p>\n")));
        Assert.That(WaitFor(() => run.StdOut.Contains("Construction complete")));
    }

    [Test]
    public void ModifyingPageRebuilds()
    {
        using var site = new TestSite();
        site.Write("scaffold/index.html", "one\n");
        using var run = Start(site);
        AssertRebuilds(run, () => site.Write("scaffold/index.html", "two\n"), () => OutputIs(site, "index.html", "two\n"));
    }

    [Test]
    public void ModifyingComponentRebuilds()
    {
        using var site = new TestSite();
        site.Write("components/c.html", "comp one\n");
        site.Write("scaffold/index.html", "{{{ c.html }}}\n");
        using var run = Start(site);
        AssertRebuilds(run, () => site.Write("components/c.html", "comp two\n"), () => OutputIs(site, "index.html", "comp two\n"));
    }

    [Test]
    public void EditingConfigRebuilds()
    {
        using var site = new TestSite();
        site.WriteConfig("{\"v\": \"1\"}");
        site.Write("scaffold/index.html", "v={{ v }}\n");
        using var run = Start(site);
        AssertRebuilds(run, () => site.WriteConfig("{\"v\": \"2\"}"), () => OutputIs(site, "index.html", "v=2\n"));
    }

    [Test]
    public void CreatingPageRebuilds()
    {
        using var site = new TestSite();
        site.Write("scaffold/index.html", "x\n");
        using var run = Start(site);
        AssertRebuilds(run, () => site.Write("scaffold/new.html", "fresh\n"), () => OutputIs(site, "new.html", "fresh\n"));
    }

    [Test]
    public void DeletingPageRebuilds()
    {
        using var site = new TestSite();
        site.Write("scaffold/index.html", "x\n");
        site.Write("scaffold/gone.html", "bye\n");
        using var run = Start(site);
        Assert.That(site.OutputExists("gone.html"));
        AssertRebuilds(run, () => File.Delete(Path.Combine(site.Input, "scaffold", "gone.html")), () => site.OutputExists("index.html") && !site.OutputExists("gone.html"));
    }

    [Test]
    public void RenamingPageRebuilds()
    {
        using var site = new TestSite();
        site.Write("scaffold/index.html", "x\n");
        site.Write("scaffold/old.html", "moved\n");
        using var run = Start(site);
        AssertRebuilds(
            run,
            () => File.Move(Path.Combine(site.Input, "scaffold", "old.html"), Path.Combine(site.Input, "scaffold", "renamed.html")),
            () => OutputIs(site, "renamed.html", "moved\n") && !site.OutputExists("old.html"));
    }

    [Test]
    public void BurstOfWritesCausesExactlyOneRebuild()
    {
        // The debounce (400 ms) is deliberately well above the 80 ms burst span and above any gap
        // FSEvents may introduce between delivered events, yet far under the 2 s limit.
        using var site = new TestSite();
        site.Write("scaffold/index.html", "v0\n");
        using var run = Start(site, debounceMs: 400);
        for (int i = 1; i <= 5; i++)
        {
            site.Write("scaffold/index.html", $"v{i}\n");
            Thread.Sleep(20);
        }

        Assert.That(WaitFor(() => run.Rebuilds >= 1 && OutputIs(site, "index.html", "v5\n")));
        Assert.That(run.Rebuilds, Is.EqualTo(1));
        Thread.Sleep(1000);
        Assert.That(run.Rebuilds, Is.EqualTo(1));
        Assert.That(site.ReadOutput("index.html"), Is.EqualTo("v5\n"));
    }

    [Test]
    public void OutputFolderInsideInputDoesNotTriggerRebuilds()
    {
        using var site = new TestSite();
        site.Write("scaffold/index.html", "x\n");
        string output = Path.Combine(site.Input, "out");
        using var run = Start(site, output);
        Thread.Sleep(1000);
        Assert.That(run.Rebuilds, Is.EqualTo(0));

        File.WriteAllText(Path.Combine(output, "stray.txt"), "noise");
        Directory.CreateDirectory(Path.Combine(output, "sub"));
        File.WriteAllText(Path.Combine(output, "sub", "stray.txt"), "noise");
        Thread.Sleep(1000);
        Assert.That(run.Rebuilds, Is.EqualTo(0));

        // A real input change still rebuilds.
        site.Write("scaffold/index.html", "y\n");
        Assert.That(WaitFor(() => File.ReadAllText(Path.Combine(output, "index.html")) == "y\n"));
    }

    private static void AddVerbatimFiles(TestSite site)
    {
        site.Write("scaffold/index.html", "one\n");
        site.Write("scaffold/app.js", "console.log(1);\n");
        site.Write("scaffold/notes.txt", "notes\n");
        site.WriteBytes("scaffold/img/pixel.png", [0x89, 0x50, 0x4E, 0x47, 0xFF, 0xFE, 0x00, 0xC3, 0x28, 0x80]);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void VerbatimFilesDoNotCauseRebuildsWhenIdle(bool outputInsideInput)
    {
        using var site = new TestSite();
        AddVerbatimFiles(site);
        using var run = Start(site, outputInsideInput ? Path.Combine(site.Input, "out") : null);
        Thread.Sleep(1500);
        Assert.That(run.Rebuilds, Is.EqualTo(0));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void VerbatimFilesDoNotCauseRebuildLoopAfterEdit(bool outputInsideInput)
    {
        using var site = new TestSite();
        AddVerbatimFiles(site);
        string output = outputInsideInput ? Path.Combine(site.Input, "out") : site.Output;
        using var run = Start(site, output);
        site.Write("scaffold/index.html", "two\n");
        Assert.That(WaitFor(() => File.Exists(Path.Combine(output, "index.html")) && File.ReadAllText(Path.Combine(output, "index.html")) == "two\n"));
        Thread.Sleep(1000);
        Assert.That(run.Rebuilds, Is.EqualTo(1));
        Assert.That(File.ReadAllBytes(Path.Combine(output, "img", "pixel.png")),
            Is.EqualTo(File.ReadAllBytes(Path.Combine(site.Input, "scaffold", "img", "pixel.png"))));
    }

    [Test]
    public void ParityFixtureComponentEditCausesExactlyOneRebuild()
    {
        using var site = new TestSite();
        string fixture = Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "parity", "input");
        CopyDirectory(fixture, site.Input);
        Directory.CreateDirectory(Path.Combine(site.Input, "scaffold", "empty-dir"));
        string component = Directory.GetFiles(Path.Combine(site.Input, "components")).Order(StringComparer.Ordinal).First();
        using var run = Start(site);
        Thread.Sleep(1000);
        Assert.That(run.Rebuilds, Is.EqualTo(0));

        File.AppendAllText(component, "<!-- edited -->\n");
        Assert.That(WaitFor(() => run.Rebuilds >= 1));
        Thread.Sleep(1500);
        Assert.That(run.Rebuilds, Is.EqualTo(1));
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (string file in Directory.GetFiles(source))
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
        foreach (string dir in Directory.GetDirectories(source))
            CopyDirectory(dir, Path.Combine(destination, Path.GetFileName(dir)));
    }

    [Test]
    public void FailingBuildReportsErrorAndKeepsWatching()
    {
        using var site = new TestSite();
        site.WriteConfig("{}");
        site.Write("scaffold/index.html", "ok\n");
        using var run = Start(site);

        site.Write("scaffold/index.html", "{{ nope }}\n");
        Assert.That(WaitFor(() => run.StdErr.Contains("nope")), "error not reported");
        Assert.That(run.Task.IsCompleted, Is.False);

        site.Write("scaffold/index.html", "fixed\n");
        Assert.That(WaitFor(() => OutputIs(site, "index.html", "fixed\n")));
        Assert.That(run.Task.IsCompleted, Is.False);
    }

    [Test]
    public void CancellingTokenReturnsZero()
    {
        using var site = new TestSite();
        site.Write("scaffold/index.html", "x\n");
        using var run = Start(site);
        var sw = Stopwatch.StartNew();
        run.Cancel();
        Assert.That(run.Task.Wait(TimeSpan.FromSeconds(2)), "Run did not return");
        Assert.That(run.Task.Result, Is.EqualTo(0));
        Assert.That(sw.Elapsed, Is.LessThan(TimeSpan.FromSeconds(2)));
    }

    [Test]
    [Platform(Exclude = "Win")]
    public void SigintStopsSubprocessWithExitCodeZero()
    {
        using var site = new TestSite();
        site.Write("scaffold/index.html", "x\n");
        string dll = Path.Combine(AppContext.BaseDirectory, "Scaffss.dll");
        Assert.That(File.Exists(dll), $"missing {dll}");

        var psi = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add(dll);
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add(site.Input);
        psi.ArgumentList.Add("-o");
        psi.ArgumentList.Add(site.Output);
        psi.ArgumentList.Add("--watch");

        using var proc = new Process { StartInfo = psi };
        var ready = new TaskCompletionSource();
        proc.OutputDataReceived += (_, e) =>
        {
            if (e.Data != null && e.Data.Contains("Construction complete")) ready.TrySetResult();
        };
        proc.ErrorDataReceived += (_, _) => { };
        proc.Start();
        try
        {
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();
            Assert.That(ready.Task.Wait(Timeout), "no initial build in subprocess");
            Thread.Sleep(300);

            using var kill = Process.Start("kill", ["-INT", proc.Id.ToString()])!;
            kill.WaitForExit();

            Assert.That(proc.WaitForExit(5000), "process did not exit after SIGINT");
            Assert.That(proc.ExitCode, Is.EqualTo(0));
        }
        finally
        {
            if (!proc.HasExited) proc.Kill(true);
        }
    }
}
