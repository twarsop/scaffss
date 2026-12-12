namespace Scaffss.Tests;

[TestFixture]
public class CliTests
{
    private static (int Code, string Out, string Err) Run(params string[] args)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        int code = Cli.Run(args, stdout, stderr);
        return (code, stdout.ToString(), stderr.ToString());
    }

    [TestCase("-h")]
    [TestCase("--help")]
    public void Help_ListsAllOptions_AndReturnsZero(string flag)
    {
        var (code, stdout, _) = Run(flag);
        Assert.That(code, Is.EqualTo(0));
        Assert.That(stdout, Does.Contain("-i"));
        Assert.That(stdout, Does.Contain("--input-folder"));
        Assert.That(stdout, Does.Contain("-o"));
        Assert.That(stdout, Does.Contain("--output-folder"));
        Assert.That(stdout, Does.Contain("--watch"));
        Assert.That(stdout, Does.Contain("--help"));
    }

    [Test]
    public void MissingInput_ReturnsTwoWithUsage()
    {
        var (code, _, stderr) = Run("-o", "out");
        Assert.That(code, Is.EqualTo(2));
        Assert.That(stderr, Does.Contain("-i"));
        Assert.That(stderr, Does.Contain("Usage"));
    }

    [Test]
    public void MissingOutput_ReturnsTwoWithUsage()
    {
        var (code, _, stderr) = Run("-i", "in");
        Assert.That(code, Is.EqualTo(2));
        Assert.That(stderr, Does.Contain("-o"));
    }

    [Test]
    public void NoArguments_ReturnsTwo() => Assert.That(Run().Code, Is.EqualTo(2));

    [Test]
    public void UnknownArgument_ReturnsTwo()
    {
        var (code, _, stderr) = Run("-i", "a", "-o", "b", "--bogus");
        Assert.That(code, Is.EqualTo(2));
        Assert.That(stderr, Does.Contain("--bogus"));
    }

    [Test]
    public void OptionWithoutValue_ReturnsTwo() => Assert.That(Run("-i").Code, Is.EqualTo(2));

    [Test]
    public void SuccessfulBuild_ReturnsZero_AndWritesOutput()
    {
        using var site = new TestSite();
        site.Write("scaffold/index.html", "hi\n");
        var (code, stdout, stderr) = Run("-i", site.Input, "-o", site.Output);
        Assert.That(code, Is.EqualTo(0), stderr);
        Assert.That(stdout, Does.Contain("Construction complete"));
        Assert.That(site.ReadOutput("index.html"), Is.EqualTo("hi\n"));
    }

    [Test]
    public void LongOptionNames_AreAccepted()
    {
        using var site = new TestSite();
        site.Write("scaffold/index.html", "hi\n");
        Assert.That(Run("--input-folder", site.Input, "--output-folder=" + site.Output).Code, Is.EqualTo(0));
        Assert.That(site.ReadOutput("index.html"), Is.EqualTo("hi\n"));
    }

    [Test]
    public void BuildFailure_ReturnsOne_AndMessageOnStderr()
    {
        using var site = new TestSite();
        site.Write("scaffold/index.html", "{{ missing }}\n");
        var (code, _, stderr) = Run("-i", site.Input, "-o", site.Output);
        Assert.That(code, Is.EqualTo(1));
        Assert.That(stderr, Does.Contain("missing"));
        Assert.That(stderr, Does.Contain("index.html"));
    }

    [Test]
    public void NonObjectConfig_ReturnsOne()
    {
        using var site = new TestSite();
        site.WriteConfig("[1]");
        var (code, _, stderr) = Run("-i", site.Input, "-o", site.Output);
        Assert.That(code, Is.EqualTo(1));
        Assert.That(stderr, Does.Contain("JSON object"));
    }

    [Test]
    public void MissingComponent_ReturnsOne()
    {
        using var site = new TestSite();
        site.Write("scaffold/index.html", "{{{ gone.html }}}\n");
        var (code, _, stderr) = Run("-i", site.Input, "-o", site.Output);
        Assert.That(code, Is.EqualTo(1));
        Assert.That(stderr, Does.Contain("gone.html"));
    }
}
