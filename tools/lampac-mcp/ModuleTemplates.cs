using System.Reflection;
using System.Text;
using ModelContextProtocol;

namespace LampacMcp;

/// <summary>
/// Module skeletons embedded into the bridge binary. Templates mirror the
/// official Lampac module layouts (Modules/OnlineRUS providers and small
/// utility modules) and are parameterized with placeholder tokens that are
/// substituted when a module is created:
/// __MODULE__    folder name as written (settings/balanser names)
/// __NAMESPACE__ valid C# namespace identifier derived from the folder name
/// __ROUTE__     lowercase route segment
/// </summary>
internal static class ModuleTemplates
{
    public static readonly string[] Available = ["online", "service"];

    private static readonly Dictionary<string, string[]> FilesByTemplate = new(StringComparer.Ordinal)
    {
        ["online"] = ["manifest.json", "ModInit.cs", "Controller.cs", "Model.cs"],
        ["service"] = ["manifest.json", "ModInit.cs", "Controller.cs"],
    };

    public static IReadOnlyList<string> Files(string template) =>
        FilesByTemplate.TryGetValue(template, out var files)
            ? files
            : throw new McpException(
                $"unknown template \"{template}\"; available: {string.Join(", ", Available)}");

    public static string Read(string template, string file)
    {
        var assembly = typeof(ModuleTemplates).Assembly;
        var suffix = $"templates.{template}.{file}";
        foreach (var name in assembly.GetManifestResourceNames())
        {
            if (!name.EndsWith(suffix, StringComparison.Ordinal))
                continue;

            using var stream = assembly.GetManifestResourceStream(name)
                ?? throw new McpException($"embedded template resource \"{name}\" could not be opened");
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return reader.ReadToEnd();
        }

        throw new McpException($"template \"{template}\" is missing file \"{file}\"");
    }

    public static string Render(string module, string content) =>
        content
            .Replace("__MODULE__", module, StringComparison.Ordinal)
            .Replace("__NAMESPACE__", NamespaceOf(module), StringComparison.Ordinal)
            .Replace("__ROUTE__", RouteOf(module), StringComparison.Ordinal);

    /// <summary>Turns a module folder name into a valid C# namespace identifier.</summary>
    public static string NamespaceOf(string module)
    {
        var builder = new StringBuilder(module.Length);
        foreach (var character in module)
        {
            builder.Append(char.IsLetterOrDigit(character) ? character : '_');
        }

        var identifier = builder.ToString();
        return char.IsDigit(identifier[0]) ? $"_{identifier}" : identifier;
    }

    /// <summary>Route segment for the module, lowercase like existing /lite/ routes.</summary>
    public static string RouteOf(string module) => module.ToLowerInvariant();
}