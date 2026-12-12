using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Scaffss;

public static class SiteBuilder
{
    // {{ name }}, but not the {{{ component.html }}} include syntax
    private static readonly Regex VariablePattern = new(
        @"(?<!\{)\{\{\s*([A-Za-z_][A-Za-z0-9_]*)\s*\}\}(?!\})",
        RegexOptions.CultureInvariant);

    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly UTF8Encoding OutputUtf8 = new(false);

    public static void Build(string inputFolder, string outputFolder, TextWriter log)
    {
        string scaffoldFolder = Path.Combine(inputFolder, "scaffold");
        string componentsFolder = Path.Combine(inputFolder, "components");
        string configFile = Path.Combine(inputFolder, "config.json");

        var config = LoadConfig(configFile);

        PrepareOutput(outputFolder);

        int counter = 0;
        if (Directory.Exists(scaffoldFolder))
        {
            BuildDirectory(scaffoldFolder, outputFolder, scaffoldFolder, componentsFolder, configFile, config, log, ref counter);
        }

        log.WriteLine("Construction complete");
    }

    private static void BuildDirectory(
        string inputDir, string outputDir, string scaffoldFolder, string componentsFolder,
        string configFile, Dictionary<string, string> config, TextWriter log, ref int counter)
    {
        Directory.CreateDirectory(outputDir);

        foreach (string inputFile in SortedEntries(Directory.GetFiles(inputDir)))
        {
            counter++;
            string name = Path.GetFileName(inputFile);
            string relative = Path.GetRelativePath(scaffoldFolder, inputFile);
            log.WriteLine($"Constructing [{counter}] {relative}");

            string outputFile = Path.Combine(outputDir, name);
            string suffix = Suffix(name);
            if (suffix is ".css" or ".html")
            {
                File.WriteAllBytes(outputFile, OutputUtf8.GetBytes(ProcessFile(inputFile, componentsFolder, configFile, config)));
            }
            else
            {
                // Stream copy rather than File.Copy: on macOS/APFS File.Copy clones the file and
                // FSEvents then reports changes on the *source*, which makes --watch rebuild forever.
                using var source = new FileStream(inputFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var destination = new FileStream(outputFile, FileMode.Create, FileAccess.Write, FileShare.None);
                source.CopyTo(destination);
            }
        }

        foreach (string subDir in SortedEntries(Directory.GetDirectories(inputDir)))
        {
            BuildDirectory(subDir, Path.Combine(outputDir, Path.GetFileName(subDir)), scaffoldFolder,
                componentsFolder, configFile, config, log, ref counter);
        }
    }

    private static string[] SortedEntries(string[] entries)
    {
        Array.Sort(entries, StringComparer.Ordinal);
        return entries;
    }

    // Mirrors pathlib.PurePath.suffix.
    private static string Suffix(string name)
    {
        int i = name.LastIndexOf('.');
        return i > 0 && i < name.Length - 1 ? name[i..] : "";
    }

    private static string ProcessFile(string inputFile, string componentsFolder, string configFile, Dictionary<string, string> config)
    {
        var sb = new StringBuilder();
        foreach (string line in ReadLines(inputFile))
        {
            if (line.Contains("{{{", StringComparison.Ordinal) && line.Contains("}}}", StringComparison.Ordinal))
            {
                string parsed = PyStrip(line.Replace("{{{", "").Replace("}}}", ""));
                string componentFile = Path.Combine(componentsFolder, parsed);
                if (!File.Exists(componentFile))
                {
                    throw new BuildException($"Component '{parsed}' not found at {componentFile}, referenced from {inputFile}");
                }

                int brace = line.IndexOf('{');
                string indent = new(' ', CodePointCount(line, brace));
                foreach (string componentLine in ReadLines(componentFile))
                {
                    sb.Append(InjectVariables(indent + componentLine, componentFile, configFile, config));
                }
            }
            else
            {
                sb.Append(InjectVariables(line, inputFile, configFile, config));
            }
        }

        return sb.ToString();
    }

    private static int CodePointCount(string s, int length)
    {
        int count = 0;
        for (int i = 0; i < length; i++)
        {
            if (!char.IsLowSurrogate(s[i])) count++;
        }

        return count;
    }

    private static string InjectVariables(string line, string sourceFile, string configFile, Dictionary<string, string> config)
    {
        return VariablePattern.Replace(line, match =>
        {
            string name = match.Groups[1].Value;
            if (!config.TryGetValue(name, out string? value))
            {
                throw new BuildException($"Unknown variable '{name}' in {sourceFile}, add it to {configFile}");
            }

            return value;
        });
    }

    // Python text mode: UTF-8 (BOM kept), universal newlines, lines keep their "\n".
    private static List<string> ReadLines(string path)
    {
        string text;
        try
        {
            text = StrictUtf8.GetString(File.ReadAllBytes(path));
        }
        catch (DecoderFallbackException)
        {
            throw new BuildException($"{path} is not valid UTF-8");
        }

        text = text.Replace("\r\n", "\n").Replace('\r', '\n');
        var lines = new List<string>();
        int start = 0;
        while (start < text.Length)
        {
            int nl = text.IndexOf('\n', start);
            if (nl < 0)
            {
                lines.Add(text[start..]);
                break;
            }

            lines.Add(text[start..(nl + 1)]);
            start = nl + 1;
        }

        return lines;
    }

    // Python's str.strip() whitespace set (str.isspace).
    private static bool IsPyWhitespace(char c)
    {
        if (c is >= '\t' and <= '\r' or >= '\x1c' and <= ' ' or '\x85') return true;
        var cat = char.GetUnicodeCategory(c);
        return cat is UnicodeCategory.SpaceSeparator or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;
    }

    private static string PyStrip(string s)
    {
        int start = 0;
        int end = s.Length;
        while (start < end && IsPyWhitespace(s[start])) start++;
        while (end > start && IsPyWhitespace(s[end - 1])) end--;
        return s[start..end];
    }

    private static void PrepareOutput(string outputFolder)
    {
        if (!Directory.Exists(outputFolder))
        {
            Directory.CreateDirectory(outputFolder);
            return;
        }

        foreach (string file in Directory.GetFiles(outputFolder))
        {
            File.Delete(file);
        }

        foreach (string dir in Directory.GetDirectories(outputFolder))
        {
            var info = new DirectoryInfo(dir);
            if (info.LinkTarget != null) info.Delete();
            else info.Delete(true);
        }
    }

    private static Dictionary<string, string> LoadConfig(string configFile)
    {
        var config = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!File.Exists(configFile)) return config;

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(File.ReadAllBytes(configFile));
        }
        catch (JsonException ex)
        {
            throw new BuildException($"{configFile} is not valid JSON: {ex.Message}", ex);
        }

        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new BuildException($"{configFile} must contain a JSON object, e.g. {{\"version\": \"1.0.0\"}}");
            }

            foreach (var property in doc.RootElement.EnumerateObject())
            {
                config[property.Name] = PyStr(property.Value);
            }
        }

        return config;
    }

    // Python's str() of a json.load()ed value.
    private static string PyStr(JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                return value.GetString()!;
            case JsonValueKind.True:
                return "True";
            case JsonValueKind.False:
                return "False";
            case JsonValueKind.Null:
                return "None";
            case JsonValueKind.Number:
                string raw = value.GetRawText();
                if (raw.AsSpan().IndexOfAny('.', 'e', 'E') < 0)
                {
                    return BigInteger.Parse(raw, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
                }

                string d = double.Parse(raw, CultureInfo.InvariantCulture).ToString("R", CultureInfo.InvariantCulture);
                bool plain = d.All(c => char.IsAsciiDigit(c) || c == '-');
                return plain ? d + ".0" : d;
            default:
                return value.GetRawText();
        }
    }
}
