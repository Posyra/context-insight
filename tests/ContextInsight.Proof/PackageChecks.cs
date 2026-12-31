using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;

namespace Posyra.ContextInsight.Proof;

internal static class PackageChecks
{
    public const string ModId = "posyra.context-insight";

    public static void Run(string path, string? version, Action<bool, string> check)
    {
        using var zip = ZipFile.OpenRead(path);
        var files = zip.Entries.Select(e => e.FullName).ToHashSet(StringComparer.Ordinal);
        using var source = zip.GetEntry("mod.json")!.Open();
        using var json = JsonDocument.Parse(source);
        var root = json.RootElement;
        var mod = root.GetProperty("entry");
        var dependencies = mod.GetProperty("dependencies").EnumerateArray().ToArray();
        var api = dependencies.Single(d => !d.GetProperty("isOptional").GetBoolean());
        check(api.GetProperty("id").GetString() == "everywhere.api" &&
            api.GetProperty("version").GetString() == "[1.2.0,2.0.0-0)" &&
            api.GetProperty("assemblies").EnumerateArray().Single().GetString() == "Everywhere.Mods.Api" &&
            mod.GetProperty("hostVersion").GetString() == "[1.0.0-canary.20261231.46,2.0.0)",
            "the package requires Canary 46 and the built-in Everywhere API 1.2 sidebar contract");
        check(root.GetProperty("id").GetString() == ModId && root.GetProperty("version").GetString() == version &&
            mod.GetProperty("$type").GetString() == "universal" && mod.GetProperty("framework").GetString() == "net11.0" &&
            files.Contains(root.GetProperty("icon").GetString()!) && files.Contains(root.GetProperty("license").GetProperty("file").GetString()!),
            "package manifest declares a portable build and resolves its icon and license");
        const string author = "[Posyra](https://github.com/Posyra)";
        const string repository = "https://github.com/Posyra/context-insight";
        check(root.GetProperty("author").GetString() == "Posyra" &&
            root.GetProperty("repository").GetProperty("url").GetString() == repository &&
            root.GetProperty("homepage").GetString() == repository + "#readme",
            "the author, repository and homepage identify the Posyra project");
        check(mod.GetProperty("type").GetString() == typeof(ContextInsightMod).FullName &&
            mod.GetProperty("assembly").GetString() == typeof(ContextInsightMod).Assembly.GetName().Name + ".dll" &&
            typeof(ContextInsightMod).Namespace == "Posyra.ContextInsight",
            "the package entry resolves to the declared Posyra namespace and assembly");
        var readme = root.GetProperty("readme");
        foreach (var (language, heading) in new[] { ("en", "# Context Insight"), ("zh-hans", "# 上下文洞察") })
        {
            var entry = zip.GetEntry(readme.GetProperty(language).GetString()!);
            using var reader = entry is null ? null : new StreamReader(entry.Open());
            var guide = reader?.ReadToEnd();
            check(guide?.StartsWith(heading, StringComparison.Ordinal) == true && guide.Contains(author, StringComparison.Ordinal) &&
                !guide.Replace(author, string.Empty, StringComparison.Ordinal).Contains("](") &&
                !guide.Contains("<img", StringComparison.OrdinalIgnoreCase) && guide.Contains("describe_context"),
                $"{language} package guide credits Posyra and has no local links or HTML");
        }
        check(files.Where(f => f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)).ToHashSet().SetEquals(
            ["ContextInsight.dll", "zh-Hans/ContextInsight.resources.dll"]), "package includes no host, platform or third-party DLLs");
        var examples = new[] { "home", "chat", "requests", "activity" }
            .SelectMany(name => new[] { name + ".png", name + ".zh-Hans.png" }).Append("intro.png").Append("intro-dark.png");
        check(examples.All(name => zip.GetEntry("docs/images/" + name) is { Length: > 1024 }),
            "offline package contains both theme headers and all four examples in both languages");
        var resources = Names("ContextInsight.dll");
        check(resources.Contains("Posyra.ContextInsight.I18N.Strings.resources") && resources.Contains("Posyra.ContextInsight.Icon.svg") &&
            Names("zh-Hans/ContextInsight.resources.dll").Contains("Posyra.ContextInsight.I18N.Strings.zh-Hans.resources"),
            "compiled English and Chinese resource names match the host locale provider in the final ZIP");

        HashSet<string> Names(string file)
        {
            using var entry = zip.GetEntry(file)!.Open();
            using var contents = new MemoryStream();
            entry.CopyTo(contents);
            contents.Position = 0;
            using var pe = new PEReader(contents);
            check(!pe.ReadDebugDirectory().Any(e => e.Type is DebugDirectoryEntryType.CodeView or DebugDirectoryEntryType.EmbeddedPortablePdb),
                $"{file} publishes no local symbol paths or embedded debug sources");
            var metadata = pe.GetMetadataReader();
            return metadata.ManifestResources.Select(handle => metadata.GetString(metadata.GetManifestResource(handle).Name))
                .ToHashSet(StringComparer.Ordinal);
        }
    }
}
