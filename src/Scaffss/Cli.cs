namespace Scaffss;

public static class Cli
{
    private const string Usage =
        "Usage: scaffss -i <input-folder> -o <output-folder> [--watch]\n" +
        "\n" +
        "Options:\n" +
        "  -i, --input-folder <path>   The location of the input folder scaffss will use to build the site.\n" +
        "  -o, --output-folder <path>  The location of the output folder scaffss will output the built site to.\n" +
        "      --watch                 Rebuild whenever the input folder changes.\n" +
        "  -h, --help                  Show this help and exit.\n";

    public static int Run(string[] args, TextWriter stdout, TextWriter stderr)
    {
        string? input = null;
        string? output = null;
        bool watch = false;

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            string? inline = null;
            if (arg.StartsWith("--", StringComparison.Ordinal) && arg.Contains('='))
            {
                int eq = arg.IndexOf('=');
                inline = arg[(eq + 1)..];
                arg = arg[..eq];
            }

            switch (arg)
            {
                case "-h":
                case "--help":
                    stdout.Write(Usage);
                    return 0;
                case "--watch":
                    if (inline != null) return UsageError(stderr, "--watch does not take a value");
                    watch = true;
                    break;
                case "-i":
                case "--input-folder":
                case "-o":
                case "--output-folder":
                    string? value = inline;
                    if (value == null)
                    {
                        if (i + 1 >= args.Length) return UsageError(stderr, $"argument {arg} expects a value");
                        value = args[++i];
                    }

                    if (arg is "-i" or "--input-folder") input = value;
                    else output = value;
                    break;
                default:
                    return UsageError(stderr, $"unrecognized argument: {args[i]}");
            }
        }

        if (input == null) return UsageError(stderr, "missing required argument -i/--input-folder");
        if (output == null) return UsageError(stderr, "missing required argument -o/--output-folder");

        if (watch)
        {
            using var cts = new CancellationTokenSource();
            ConsoleCancelEventHandler handler = (_, e) =>
            {
                e.Cancel = true;
                cts.Cancel();
            };
            Console.CancelKeyPress += handler;
            try
            {
                return Watcher.Run(new BuildOptions(input, output, true), stdout, stderr, cts.Token);
            }
            finally
            {
                Console.CancelKeyPress -= handler;
            }
        }

        try
        {
            SiteBuilder.Build(input, output, stdout);
            return 0;
        }
        catch (BuildException ex)
        {
            stderr.WriteLine(ex.Message);
            return 1;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            stderr.WriteLine(ex.Message);
            return 1;
        }
    }

    private static int UsageError(TextWriter stderr, string message)
    {
        stderr.WriteLine($"scaffss: error: {message}");
        stderr.Write(Usage);
        return 2;
    }
}
