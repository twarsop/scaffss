using System.Diagnostics;

namespace Scaffss;

public static class Watcher
{
    private static readonly TimeSpan DefaultDebounce = TimeSpan.FromMilliseconds(200);

    public static int Run(BuildOptions options, TextWriter stdout, TextWriter stderr, CancellationToken token) =>
        Run(options, stdout, stderr, token, DefaultDebounce);

    public static int Run(BuildOptions options, TextWriter stdout, TextWriter stderr, CancellationToken token, TimeSpan debounce)
    {
        string inputFolder = Path.GetFullPath(options.InputFolder);
        string outputFolder = Path.GetFullPath(options.OutputFolder);

        var gate = new object();
        using var pending = new ManualResetEventSlim(false);
        long lastEvent = 0;

        void Signal()
        {
            lock (gate)
            {
                lastEvent = Stopwatch.GetTimestamp();
                pending.Set();
            }
        }

        void OnPathEvent(string path, string? oldPath = null)
        {
            // Events inside the output folder are our own build output (or noise); never rebuild for them.
            if (IsInsideOutput(path, outputFolder) && (oldPath == null || IsInsideOutput(oldPath, outputFolder))) return;
            Signal();
        }

        FileSystemWatcher fsw;
        try
        {
            fsw = new FileSystemWatcher(inputFolder)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite
                               | NotifyFilters.Size | NotifyFilters.CreationTime,
                InternalBufferSize = 64 * 1024,
            };
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            stderr.WriteLine(ex.Message);
            return 1;
        }

        using (fsw)
        {
            fsw.Created += (_, e) => OnPathEvent(e.FullPath);
            fsw.Changed += (_, e) => OnPathEvent(e.FullPath);
            fsw.Deleted += (_, e) => OnPathEvent(e.FullPath);
            fsw.Renamed += (_, e) => OnPathEvent(e.FullPath, e.OldFullPath);
            fsw.Error += (_, _) => Signal(); // e.g. buffer overflow: rebuild to be safe
            try
            {
                fsw.EnableRaisingEvents = true;
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
            {
                stderr.WriteLine(ex.Message);
                return 1;
            }

            // The watcher is live before the initial build, so an edit made right after it can't be
            // missed; events during the build just schedule one debounced rebuild. A failing build is
            // reported and watching continues.
            TryBuild(inputFolder, outputFolder, stdout, stderr);

            int rebuilds = 0;
            while (!token.IsCancellationRequested)
            {
                try
                {
                    pending.Wait(token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                // Wait until `debounce` has passed with no new event. The reset happens under the
                // same lock as Signal, so an event can never be lost between the check and the reset.
                bool cancelled = false;
                while (true)
                {
                    TimeSpan remaining;
                    lock (gate)
                    {
                        remaining = debounce - Stopwatch.GetElapsedTime(lastEvent);
                        if (remaining <= TimeSpan.Zero)
                        {
                            pending.Reset();
                            break;
                        }
                    }

                    if (token.WaitHandle.WaitOne(remaining))
                    {
                        cancelled = true;
                        break;
                    }
                }

                if (cancelled) break;

                // Builds run only on this thread, so they never overlap. An event arriving during the
                // build sets `pending` again, which schedules exactly one follow-up build.
                rebuilds++;
                stdout.WriteLine($"Rebuild #{rebuilds}");
                TryBuild(inputFolder, outputFolder, stdout, stderr);
            }
        }

        return 0;
    }

    private static void TryBuild(string inputFolder, string outputFolder, TextWriter stdout, TextWriter stderr)
    {
        try
        {
            SiteBuilder.Build(inputFolder, outputFolder, stdout);
        }
        catch (Exception ex) when (ex is BuildException or IOException or UnauthorizedAccessException)
        {
            stderr.WriteLine(ex.Message);
        }
    }

    private static bool IsInsideOutput(string path, string outputFolder)
    {
        foreach (string folder in Variants(outputFolder))
        {
            foreach (string p in Variants(path))
            {
                if (IsSameOrUnder(p, folder)) return true;
            }
        }

        return false;
    }

    // The full path, plus the symlink-resolved path (macOS /var -> /private/var etc.).
    private static IEnumerable<string> Variants(string path)
    {
        string full = Path.GetFullPath(path);
        yield return full;
        string resolved = Resolve(full);
        if (!string.Equals(resolved, full, StringComparison.Ordinal)) yield return resolved;
    }

    private static bool IsSameOrUnder(string path, string folder)
    {
        string root = folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string p = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var cmp = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        return string.Equals(p, root, cmp) || p.StartsWith(root + Path.DirectorySeparatorChar, cmp);
    }

    // Resolves symlinks in the deepest existing ancestor; a non-existing tail is kept as is.
    private static string Resolve(string fullPath)
    {
        try
        {
            string? existing = fullPath;
            var tail = new Stack<string>();
            while (existing != null && !Directory.Exists(existing) && !File.Exists(existing))
            {
                tail.Push(Path.GetFileName(existing));
                existing = Path.GetDirectoryName(existing);
            }

            if (existing == null) return fullPath;

            string resolved = ResolveExisting(existing);
            foreach (string part in tail) resolved = Path.Combine(resolved, part);
            return resolved;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return fullPath;
        }
    }

    private static string ResolveExisting(string path)
    {
        string? root = Path.GetPathRoot(path);
        if (root == null) return path;
        string current = root;
        foreach (string part in path[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            FileSystemInfo info = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
            FileSystemInfo? target = info.ResolveLinkTarget(true);
            if (target != null) current = target.FullName;
        }

        return current;
    }
}
