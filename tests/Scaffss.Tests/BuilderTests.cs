using System.Text;

namespace Scaffss.Tests;

[TestFixture]
public class BuilderTests
{
    private TestSite _site = null!;

    [SetUp]
    public void SetUp() => _site = new TestSite();

    [TearDown]
    public void TearDown() => _site.Dispose();

    // ---- config loading ----

    [Test]
    public void NoConfigFile_BuildsAndLeavesPagesUnchanged()
    {
        _site.Write("scaffold/index.html", "<p>hello</p>\n");
        _site.Build();
        Assert.That(_site.ReadOutput("index.html"), Is.EqualTo("<p>hello</p>\n"));
    }

    [Test]
    public void ValidObjectConfig_IsLoaded()
    {
        _site.WriteConfig("{\"version\": \"1.0.0\"}");
        _site.Write("scaffold/index.html", "<p>{{ version }}</p>\n");
        _site.Build();
        Assert.That(_site.ReadOutput("index.html"), Is.EqualTo("<p>1.0.0</p>\n"));
    }

    [TestCase("[1, 2]")]
    [TestCase("\"text\"")]
    [TestCase("42")]
    public void NonObjectConfig_IsRejected(string json)
    {
        _site.WriteConfig(json);
        _site.Write("scaffold/index.html", "<p>hi</p>\n");
        var ex = Assert.Throws<BuildException>(() => _site.Build());
        Assert.That(ex!.Message, Does.Contain("must contain a JSON object"));
    }

    [Test]
    public void InvalidJsonConfig_FailsTheBuild()
    {
        _site.WriteConfig("{not json");
        _site.Write("scaffold/index.html", "<p>hi</p>\n");
        Assert.Throws<BuildException>(() => _site.Build());
    }

    // ---- substitution ----

    [Test]
    public void Variable_InHtmlPage()
    {
        _site.WriteConfig("{\"title\": \"Home\"}");
        _site.Write("scaffold/index.html", "<title>{{ title }}</title>\n");
        _site.Build();
        Assert.That(_site.ReadOutput("index.html"), Is.EqualTo("<title>Home</title>\n"));
    }

    [Test]
    public void Variable_InCssPage()
    {
        _site.WriteConfig("{\"colour\": \"#fff\"}");
        _site.Write("scaffold/style.css", "body { color: {{ colour }}; }\n");
        _site.Build();
        Assert.That(_site.ReadOutput("style.css"), Is.EqualTo("body { color: #fff; }\n"));
    }

    [Test]
    public void WhitespaceInsideBraces_IsOptional()
    {
        _site.WriteConfig("{\"v\": \"X\"}");
        _site.Write("scaffold/index.html", "{{v}}|{{ v }}|{{   v   }}\n");
        _site.Build();
        Assert.That(_site.ReadOutput("index.html"), Is.EqualTo("X|X|X\n"));
    }

    [Test]
    public void MultipleVariables_OnOneLine()
    {
        _site.WriteConfig("{\"a\": \"1\", \"b\": \"2\"}");
        _site.Write("scaffold/index.html", "{{ a }}-{{ b }}-{{ a }}\n");
        _site.Build();
        Assert.That(_site.ReadOutput("index.html"), Is.EqualTo("1-2-1\n"));
    }

    [Test]
    public void NonStringValues_UsePythonStr()
    {
        _site.WriteConfig("{\"n\": 1, \"f\": 1.5, \"t\": true, \"z\": null}");
        _site.Write("scaffold/index.html", "{{ n }} {{ f }} {{ t }} {{ z }}\n");
        _site.Build();
        Assert.That(_site.ReadOutput("index.html"), Is.EqualTo("1 1.5 True None\n"));
    }

    [Test]
    public void ScalarValues_RenderLikePython()
    {
        _site.WriteConfig("{\"t\": true, \"f\": false, \"z\": null, \"a\": 42, \"big\": 12345678901234567890}");
        _site.Write("scaffold/index.html", "{{ t }}|{{ f }}|{{ z }}|{{ a }}|{{ big }}\n");
        _site.Build();
        Assert.That(_site.ReadOutput("index.html"), Is.EqualTo("True|False|None|42|12345678901234567890\n"));
    }

    [Test]
    public void Variables_InComponent_AreReplacedAndIndentationKept()
    {
        _site.WriteConfig("{\"year\": \"2026\"}");
        _site.Write("components/footer.html", "<footer>\n  (c) {{ year }}\n</footer>\n");
        _site.Write("scaffold/index.html", "<body>\n    {{{ footer.html }}}\n</body>\n");
        _site.Build();
        Assert.That(
            _site.ReadOutput("index.html"),
            Is.EqualTo("<body>\n    <footer>\n      (c) 2026\n    </footer>\n</body>\n"));
    }

    [Test]
    public void Variables_InNestedScaffoldFolder()
    {
        _site.WriteConfig("{\"v\": \"ok\"}");
        _site.Write("scaffold/blog/post.html", "{{ v }}\n");
        _site.Build();
        Assert.That(_site.ReadOutput(Path.Combine("blog", "post.html")), Is.EqualTo("ok\n"));
    }

    // ---- non-substitution ----

    [Test]
    public void ComponentInclude_IsNotTreatedAsVariable()
    {
        _site.WriteConfig("{}");
        _site.Write("components/comp.html", "<p>component</p>\n");
        _site.Write("scaffold/index.html", "{{{ comp.html }}}\n");
        _site.Build();
        Assert.That(_site.ReadOutput("index.html"), Is.EqualTo("<p>component</p>\n"));
    }

    [Test]
    public void InvalidIdentifiers_AreLeftAlone()
    {
        _site.WriteConfig("{}");
        const string content = "{{ 1abc }} {{ a-b }} {{ }}\n";
        _site.Write("scaffold/index.html", content);
        _site.Build();
        Assert.That(_site.ReadOutput("index.html"), Is.EqualTo(content));
    }

    [Test]
    public void Values_AreNotExpandedRecursively()
    {
        _site.WriteConfig("{\"outer\": \"{{ inner }}\", \"inner\": \"nope\"}");
        _site.Write("scaffold/index.html", "{{ outer }}\n");
        _site.Build();
        Assert.That(_site.ReadOutput("index.html"), Is.EqualTo("{{ inner }}\n"));
    }

    [Test]
    public void OtherFileTypes_AreCopiedVerbatim()
    {
        _site.WriteConfig("{\"version\": \"1.0.0\"}");
        _site.Write("scaffold/app.js", "const v = '{{ version }}';\n");
        _site.Build();
        Assert.That(_site.ReadOutput("app.js"), Is.EqualTo("const v = '{{ version }}';\n"));
    }

    [Test]
    public void BinaryFiles_AreCopiedByteForByte()
    {
        byte[] bytes = [0xFF, 0xFE, 0x00, 0x0D, 0x0A, 0x0D, 0x80];
        _site.WriteBytes("scaffold/img/blob.bin", bytes);
        _site.Build();
        Assert.That(_site.ReadOutputBytes(Path.Combine("img", "blob.bin")), Is.EqualTo(bytes));
    }

    // ---- unknown variables ----

    [Test]
    public void UnknownVariable_InPage_NamesVariableAndPage()
    {
        _site.WriteConfig("{}");
        _site.Write("scaffold/index.html", "{{ missing }}\n");
        var ex = Assert.Throws<BuildException>(() => _site.Build());
        Assert.That(ex!.Message, Does.Contain("Unknown variable 'missing'"));
        Assert.That(ex.Message, Does.Contain(Path.Combine("scaffold", "index.html")));
    }

    [Test]
    public void UnknownVariable_WithoutConfigFile_Fails()
    {
        _site.Write("scaffold/index.html", "{{ missing }}\n");
        var ex = Assert.Throws<BuildException>(() => _site.Build());
        Assert.That(ex!.Message, Does.Contain("Unknown variable 'missing'"));
    }

    [Test]
    public void UnknownVariable_InComponent_NamesTheComponent()
    {
        _site.WriteConfig("{}");
        _site.Write("components/footer.html", "{{ missing }}\n");
        _site.Write("scaffold/index.html", "{{{ footer.html }}}\n");
        var ex = Assert.Throws<BuildException>(() => _site.Build());
        Assert.That(ex!.Message, Does.Contain("Unknown variable 'missing'"));
        Assert.That(ex.Message, Does.Contain(Path.Combine("components", "footer.html")));
        Assert.That(ex.Message, Does.Not.Contain("index.html"));
    }

    [Test]
    public void MissingComponent_NamesTheComponent()
    {
        _site.Write("scaffold/index.html", "{{{ nope.html }}}\n");
        var ex = Assert.Throws<BuildException>(() => _site.Build());
        Assert.That(ex!.Message, Does.Contain("nope.html"));
        Assert.That(ex.Message, Does.Contain("index.html"));
    }

    // ---- output wiping ----

    [Test]
    public void StaleFilesAndDirectories_AreWiped_OutputFolderKept()
    {
        File.WriteAllText(_site.OutputPath("stale.html"), "old");
        Directory.CreateDirectory(_site.OutputPath(Path.Combine("stale-dir", "deep")));
        File.WriteAllText(_site.OutputPath(Path.Combine("stale-dir", "deep", "x.txt")), "old");
        _site.Write("scaffold/index.html", "new\n");

        _site.Build();

        Assert.That(_site.OutputExists("stale.html"), Is.False);
        Assert.That(_site.OutputExists("stale-dir"), Is.False);
        Assert.That(Directory.Exists(_site.Output), Is.True);
        Assert.That(_site.ReadOutput("index.html"), Is.EqualTo("new\n"));
    }

    [Test]
    public void MissingOutputFolder_IsCreated()
    {
        Directory.Delete(_site.Output);
        _site.Write("scaffold/index.html", "x\n");
        _site.Build();
        Assert.That(_site.ReadOutput("index.html"), Is.EqualTo("x\n"));
    }

    [Test]
    public void EmptyScaffoldDirectories_AreMirrored()
    {
        Directory.CreateDirectory(Path.Combine(_site.Input, "scaffold", "empty", "inner"));
        _site.Build();
        Assert.That(Directory.Exists(_site.OutputPath(Path.Combine("empty", "inner"))), Is.True);
    }

    // ---- encoding and newlines ----

    [Test]
    public void Bom_IsNotStripped()
    {
        _site.WriteBytes("scaffold/index.html", [0xEF, 0xBB, 0xBF, (byte)'a', (byte)'\n']);
        _site.Build();
        Assert.That(_site.ReadOutputBytes("index.html"), Is.EqualTo(new byte[] { 0xEF, 0xBB, 0xBF, (byte)'a', (byte)'\n' }));
    }

    [Test]
    public void Output_HasNoBomAdded()
    {
        _site.Write("scaffold/index.html", "café\n");
        _site.Build();
        Assert.That(_site.ReadOutputBytes("index.html"), Is.EqualTo(new byte[] { (byte)'c', (byte)'a', (byte)'f', 0xC3, 0xA9, (byte)'\n' }));
    }

    [Test]
    public void CrLfAndLoneCr_AreNormalisedToLf()
    {
        _site.WriteBytes("scaffold/index.html", Encoding.UTF8.GetBytes("a\r\nb\rc\n"));
        _site.Build();
        Assert.That(_site.ReadOutput("index.html"), Is.EqualTo("a\nb\nc\n"));
    }

    [Test]
    public void Component_WithCrLf_IsNormalised()
    {
        _site.WriteBytes("components/c.html", Encoding.UTF8.GetBytes("x\r\ny\r\n"));
        _site.Write("scaffold/index.html", "  {{{ c.html }}}\n");
        _site.Build();
        Assert.That(_site.ReadOutput("index.html"), Is.EqualTo("  x\n  y\n"));
    }

    [Test]
    public void ComponentWithoutTrailingNewline_JoinsNextLine()
    {
        _site.Write("components/c.html", "tail");
        _site.Write("scaffold/index.html", "{{{ c.html }}}\nnext\n");
        _site.Build();
        Assert.That(_site.ReadOutput("index.html"), Is.EqualTo("tailnext\n"));
    }

    [Test]
    public void ComponentName_IsStrippedOfWhitespace()
    {
        _site.Write("components/c.html", "ok\n");
        _site.Write("scaffold/index.html", "{{{\tc.html  }}}  \n");
        _site.Build();
        Assert.That(_site.ReadOutput("index.html"), Is.EqualTo("ok\n"));
    }

    // ---- logging ----

    [Test]
    public void Log_ListsFilesAndCompletion()
    {
        _site.Write("scaffold/a.html", "a\n");
        string log = _site.Build();
        Assert.That(log, Does.Contain("Constructing [1] a.html"));
        Assert.That(log, Does.Contain("Construction complete"));
    }
}
