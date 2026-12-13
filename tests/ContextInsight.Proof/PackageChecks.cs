using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;

namespace Posyra.ContextInsight.Proof;

internal static class PackageChecks
{
    public static void Run(string path, string? version, Action<bool, string> check)
    {
        using var zip = ZipFile.OpenRead(path);
        var files = zip.Entries.Select(e => e.FullName).ToHashSet(StringComparer.Ordinal);
        using var source = zip.GetEntry("mod.json")!.Open();
        using var json = JsonDocument.Parse(source);
        var root = json.RootElement;
        var mod = root.GetProperty("entry");
        check(root.GetProperty("id").GetString() == "posyra.context-insight" && root.GetProperty("version").GetString() == version &&
            mod.GetProperty("$type").GetString() == "universal" && mod.GetProperty("framework").GetString() == "net11.0" &&
            files.Contains(root.GetProperty("icon").GetString()!) && files.Contains(root.GetProperty("license").GetProperty("file").GetString()!),
            "package manifest declares a portable build and resolves its icon and license");
        var readme = root.GetProperty("readme");
        check(new[] { "en", "zh-hans" }.All(language => files.Contains(readme.GetProperty(language).GetString()!)),
            "localized package introductions resolve with case-sensitive paths");
        check(files.Where(f => f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)).ToHashSet().SetEquals(
            ["ContextInsight.dll", "zh-Hans/ContextInsight.resources.dll"]), "package includes no host, platform or third-party DLLs");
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
            var metadata = pe.GetMetadataReader();
            return metadata.ManifestResources.Select(handle => metadata.GetString(metadata.GetManifestResource(handle).Name))
                .ToHashSet(StringComparer.Ordinal);
        }
    }
}
