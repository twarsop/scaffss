using System.Text;

namespace Scaffss.Tests;

/// <summary>
/// A throwaway site: a temp input folder (scaffold/, components/, optional config.json)
/// and an output folder. Deleted on dispose.
/// </summary>
public sealed class TestSite : IDisposable
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    private readonly string _root;

    public TestSite()
    {
        _root = Path.Combine(Path.GetTempPath(), "scaffss-test-" + Guid.NewGuid().ToString("N"));
        Input = Path.Combine(_root, "input");
        Output = Path.Combine(_root, "output");
        Directory.CreateDirectory(Path.Combine(Input, "scaffold"));
        Directory.CreateDirectory(Path.Combine(Input, "components"));
        Directory.CreateDirectory(Output);
    }

    public string Input { get; }

    public string Output { get; }

    /// <summary>Writes a UTF-8 (no BOM) text file relative to the input folder.</summary>
    public void Write(string relativePath, string content) => WriteBytes(relativePath, Utf8NoBom.GetBytes(content));

    /// <summary>Writes raw bytes relative to the input folder.</summary>
    public void WriteBytes(string relativePath, byte[] content)
    {
        string path = Path.Combine(Input, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
    }

    /// <summary>Writes config.json in the input folder with the given raw JSON text.</summary>
    public void WriteConfig(string json) => Write("config.json", json);

    /// <summary>Reads an output file as UTF-8 without stripping a BOM.</summary>
    public string ReadOutput(string relativePath) => new UTF8Encoding(false).GetString(ReadOutputBytes(relativePath));

    public byte[] ReadOutputBytes(string relativePath) => File.ReadAllBytes(Path.Combine(Output, relativePath));

    public string OutputPath(string relativePath) => Path.Combine(Output, relativePath);

    public bool OutputExists(string relativePath) =>
        File.Exists(OutputPath(relativePath)) || Directory.Exists(OutputPath(relativePath));

    /// <summary>Runs a build, returning the log text; throws BuildException on failure.</summary>
    public string Build()
    {
        var log = new StringWriter();
        SiteBuilder.Build(Input, Output, log);
        return log.ToString();
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
