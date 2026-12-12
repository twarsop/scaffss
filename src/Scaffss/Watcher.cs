namespace Scaffss;

public static class Watcher
{
    public static int Run(BuildOptions options, TextWriter stdout, TextWriter stderr, CancellationToken token)
    {
        stderr.WriteLine("watch mode not implemented");
        return 1;
    }
}
