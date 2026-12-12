namespace Scaffss.Tests;

[TestFixture]
public class ParityTests
{
    private string _tmp = null!;

    private static string Fixtures => Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "parity");

    [SetUp]
    public void SetUp()
    {
        _tmp = Path.Combine(Path.GetTempPath(), "scaffss-parity-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tmp);
    }

    [TearDown]
    public void TearDown()
    {
        try
        {
            Directory.Delete(_tmp, true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    [Test]
    public void OutputMatchesGoldenExpected()
    {
        string input = Path.Combine(_tmp, "in");
        string output = Path.Combine(_tmp, "out");
        CopyDirectory(Path.Combine(Fixtures, "input"), input);
        Directory.CreateDirectory(Path.Combine(input, "scaffold", "empty-dir"));
        Directory.CreateDirectory(output);

        SiteBuilder.Build(input, output, new StringWriter());

        string? mismatch = Compare(Path.Combine(Fixtures, "expected"), output);
        Assert.That(mismatch, Is.Null, mismatch);

        string emptyDir = Path.Combine(output, "empty-dir");
        Assert.That(Directory.Exists(emptyDir), Is.True, "empty-dir/ missing from output");
        Assert.That(Directory.GetFileSystemEntries(emptyDir), Is.Empty);
    }

    [Test]
    public void CompareReportsPathAndFirstDifferingByteOffset()
    {
        string expected = Path.Combine(_tmp, "expected");
        string actual = Path.Combine(_tmp, "actual");
        CopyDirectory(Path.Combine(Fixtures, "expected"), expected);
        CopyDirectory(Path.Combine(Fixtures, "expected"), actual);
        Assert.That(Compare(expected, actual), Is.Null);

        string target = Directory.EnumerateFiles(actual, "*", SearchOption.AllDirectories)
            .Where(f => new FileInfo(f).Length > 3)
            .OrderBy(f => f, StringComparer.Ordinal)
            .First();
        byte[] bytes = File.ReadAllBytes(target);
        bytes[2] ^= 0xFF;
        File.WriteAllBytes(target, bytes);

        string rel = Path.GetRelativePath(actual, target).Replace('\\', '/');
        string? mismatch = Compare(expected, actual);
        Assert.That(mismatch, Is.Not.Null);
        Assert.That(mismatch, Does.Contain(rel));
        Assert.That(mismatch, Does.Contain("offset 2"));
    }

    [Test]
    public void CompareReportsExtraFiles()
    {
        string expected = Path.Combine(_tmp, "expected");
        string actual = Path.Combine(_tmp, "actual");
        CopyDirectory(Path.Combine(Fixtures, "expected"), expected);
        CopyDirectory(Path.Combine(Fixtures, "expected"), actual);
        File.WriteAllText(Path.Combine(actual, "extra-file.txt"), "x");

        Assert.That(Compare(expected, actual), Does.Contain("extra-file.txt"));
    }

    [Test]
    public void CompareReportsMissingFiles()
    {
        string expected = Path.Combine(_tmp, "expected");
        string actual = Path.Combine(_tmp, "actual");
        CopyDirectory(Path.Combine(Fixtures, "expected"), expected);
        CopyDirectory(Path.Combine(Fixtures, "expected"), actual);
        string victim = Directory.EnumerateFiles(actual, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal).First();
        string rel = Path.GetRelativePath(actual, victim).Replace('\\', '/');
        File.Delete(victim);

        Assert.That(Compare(expected, actual), Does.Contain("Missing").And.Contain(rel));
    }

    /// <summary>Returns a description of the first mismatch between two trees, or null if identical.</summary>
    internal static string? Compare(string expectedDir, string actualDir)
    {
        string[] expected = RelativeFiles(expectedDir);
        string[] actual = RelativeFiles(actualDir);

        string? missing = expected.Except(actual).OrderBy(p => p, StringComparer.Ordinal).FirstOrDefault();
        if (missing != null)
        {
            return $"Missing file in output: {missing}";
        }

        string? extra = actual.Except(expected).OrderBy(p => p, StringComparer.Ordinal).FirstOrDefault();
        if (extra != null)
        {
            return $"Unexpected file in output: {extra}";
        }

        foreach (string rel in expected)
        {
            byte[] e = File.ReadAllBytes(Path.Combine(expectedDir, rel));
            byte[] a = File.ReadAllBytes(Path.Combine(actualDir, rel));
            int n = Math.Min(e.Length, a.Length);
            for (int i = 0; i < n; i++)
            {
                if (e[i] != a[i])
                {
                    return $"{rel}: first difference at byte offset {i} (expected 0x{e[i]:X2}, actual 0x{a[i]:X2})";
                }
            }

            if (e.Length != a.Length)
            {
                return $"{rel}: first difference at byte offset {n} (length expected {e.Length}, actual {a.Length})";
            }
        }

        return null;
    }

    private static string[] RelativeFiles(string dir) =>
        Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(dir, f).Replace('\\', '/'))
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToArray();

    private static void CopyDirectory(string source, string dest)
    {
        Directory.CreateDirectory(dest);
        foreach (string dir in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(dest, Path.GetRelativePath(source, dir)));
        }

        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            File.Copy(file, Path.Combine(dest, Path.GetRelativePath(source, file)), true);
        }
    }
}
