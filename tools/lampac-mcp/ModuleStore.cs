using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ModelContextProtocol;

namespace LampacMcp;

/// <summary>
/// Read and write access to the module directory. Every path is resolved through
/// symlinks and must stay inside LAMPAC_ROOT/module/&lt;module&gt;.
/// </summary>
public sealed partial class ModuleStore(LampacConfig config)
{
    public const int MaxFileBytes = 512 * 1024;

    private static readonly HashSet<string> EditableExtensions =
        new(StringComparer.Ordinal) { ".cs", ".csproj", ".js", ".json", ".xml", ".md" };

    public bool IsConfigured => !string.IsNullOrWhiteSpace(config.ModuleRoot);

    public IReadOnlyList<ModuleInfo> List()
    {
        var root = ModuleDirectory();
        var result = new List<ModuleInfo>();
        foreach (var directory in Directory.EnumerateDirectories(root).Order(StringComparer.Ordinal))
        {
            var info = new DirectoryInfo(directory);
            if (info.LinkTarget is not null || !ModuleNamePattern().IsMatch(info.Name))
            {
                continue;
            }

            if (!File.Exists(Path.Combine(directory, "manifest.json")))
            {
                // Lampac's loader treats a manifest-less directory as a container
                // and compiles the manifest-bearing subdirectories inside it
                // (Core/Startup.cs). Mirror that so nested modules such as
                // lampac-modules/FanCDN.2.0 stay visible here.
                foreach (var nested in Directory.EnumerateDirectories(directory).Order(StringComparer.Ordinal))
                {
                    var nestedInfo = new DirectoryInfo(nested);
                    if (nestedInfo.LinkTarget is not null ||
                        !ModuleNamePattern().IsMatch(nestedInfo.Name) ||
                        !File.Exists(Path.Combine(nested, "manifest.json")))
                    {
                        continue;
                    }

                    try
                    {
                        var nestedManifest = JsonNode.Parse(File.ReadAllText(Path.Combine(nested, "manifest.json"))) as JsonObject;
                        var nestedEnabled = nestedManifest?["enable"] is JsonValue value &&
                                            value.TryGetValue<bool>(out var flag) && flag;
                        result.Add(new ModuleInfo(nestedInfo.Name, nestedEnabled));
                    }
                    catch (IOException)
                    {
                    }
                    catch (UnauthorizedAccessException)
                    {
                    }
                    catch (JsonException)
                    {
                    }
                }

                continue;
            }

            try
            {
                var manifest = JsonNode.Parse(File.ReadAllText(Path.Combine(directory, "manifest.json"))) as JsonObject;
                var enabled = manifest?["enable"] is JsonValue value &&
                              value.TryGetValue<bool>(out var flag) && flag;
                result.Add(new ModuleInfo(info.Name, enabled));
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
            catch (JsonException)
            {
            }
        }

        return result;
    }

    public string Read(string module, string file)
    {
        var path = ResolveModuleFile(module, file);
        var info = new FileInfo(path);
        if (!info.Exists || info.Length > MaxFileBytes)
        {
            throw new McpException("module file is missing or larger than 512 KiB");
        }

        var bytes = File.ReadAllBytes(path);
        try
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            throw new McpException("module file is not valid UTF-8 text");
        }
    }

    public ModuleCreateResult Create(string module, string template, bool enable)
    {
        RequireWrite();

        if (!ModuleNamePattern().IsMatch(module))
        {
            throw new McpException("module name is invalid; use 1-80 characters of A-Z a-z 0-9 . _ -");
        }

        var root = ModuleDirectory();
        var target = Path.Combine(root, module);
        if (Directory.Exists(target) || ResolveModuleDirectory(root, module) is not null)
        {
            throw new McpException($"module \"{module}\" already exists");
        }

        var files = ModuleTemplates.Files(template);
        var rendered = new List<(string File, string Content)>();
        foreach (var file in files)
        {
            rendered.Add((file, ModuleTemplates.Render(module, ModuleTemplates.Read(template, file))));
        }

        Directory.CreateDirectory(target);
        foreach (var (file, content) in rendered)
        {
            var path = Path.Combine(target, file);
            File.WriteAllText(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(path,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
            }
        }

        // honor the requested enable flag in the freshly written manifest
        var manifestPath = Path.Combine(target, "manifest.json");
        var manifest = JsonNode.Parse(File.ReadAllText(manifestPath)) as JsonObject
            ?? throw new McpException("template manifest.json is not a JSON object");
        manifest["enable"] = enable;
        WriteManifest(manifestPath, manifest);

        return new ModuleCreateResult(module, template, files, enable, true);
    }

    public ModuleValidateResult Validate(string module)
    {
        var root = ModuleDirectory();
        var directory = ResolveModuleDirectory(root, module)
            ?? throw new McpException($"module \"{module}\" does not exist");

        var errors = new List<string>();
        var warnings = new List<string>();
        var missing = new List<string>();
        var listed = new HashSet<string>(StringComparer.Ordinal);

        var manifestPath = Path.Combine(directory, "manifest.json");
        if (!File.Exists(manifestPath))
        {
            errors.Add("manifest.json is missing");
        }
        else
        {
            JsonObject? manifest = null;
            try
            {
                manifest = JsonNode.Parse(File.ReadAllText(manifestPath)) as JsonObject;
            }
            catch (JsonException exception)
            {
                errors.Add($"manifest.json is not valid JSON: {exception.Message}");
            }

            if (manifest is null && errors.Count == 0)
            {
                errors.Add("manifest.json is not a JSON object");
            }

            if (manifest is not null)
            {
                if (manifest["enable"] is not JsonValue enableValue || !enableValue.TryGetValue<bool>(out _))
                {
                    warnings.Add("manifest.json has no boolean \"enable\" field");
                }

                if (manifest["dynamic"] is not JsonValue dynamicValue || !dynamicValue.TryGetValue<bool>(out _))
                {
                    warnings.Add("manifest.json has no boolean \"dynamic\" field");
                }

                if (manifest["tree"] is not JsonArray tree)
                {
                    errors.Add("manifest.json has no \"tree\" array");
                }
                else
                {
                    foreach (var node in tree)
                    {
                        if (node is not JsonValue treeValue || !treeValue.TryGetValue<string>(out var entry))
                        {
                            errors.Add("manifest.json \"tree\" contains a non-string entry");
                            continue;
                        }

                        listed.Add(entry);
                        if (!File.Exists(Path.Combine(directory, entry)))
                        {
                            missing.Add(entry);
                        }
                    }
                }
            }
        }

        var unlisted = new List<string>();
        foreach (var file in Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(directory, file).Replace(Path.DirectorySeparatorChar, '/');
            if (!listed.Contains(relative))
            {
                unlisted.Add(relative);
            }
        }

        if (unlisted.Count > 0)
        {
            warnings.Add("C# files not listed in the manifest tree are not compiled: " + string.Join(", ", unlisted));
        }

        return new ModuleValidateResult(module, errors.Count == 0, missing, unlisted, errors, warnings);
    }

    public OkResult SetEnabled(string module, bool enabled)
    {
        RequireWrite();

        var root = ModuleDirectory();
        var directory = ResolveModuleDirectory(root, module)
            ?? throw new McpException($"module \"{module}\" does not exist");

        var manifestPath = Path.Combine(directory, "manifest.json");
        if (!File.Exists(manifestPath))
        {
            throw new McpException("module has no manifest.json to toggle");
        }

        JsonObject manifest;
        try
        {
            manifest = JsonNode.Parse(File.ReadAllText(manifestPath)) as JsonObject
                ?? throw new JsonException("manifest.json is not a JSON object");
        }
        catch (JsonException exception)
        {
            throw new McpException($"manifest.json is not valid JSON: {exception.Message}");
        }

        manifest["enable"] = enabled;
        WriteManifest(manifestPath, manifest);
        return new OkResult(true, true);
    }

    private static void WriteManifest(string path, JsonObject manifest)
    {
        var backup = path + ".bak-mcp";
        if (File.Exists(path))
        {
            File.Copy(path, backup, overwrite: true);
        }

        var content = manifest.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        var temporary = path + ".tmp-mcp";
        try
        {
            File.WriteAllText(temporary, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(temporary,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
            }

            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    private void RequireWrite()
    {
        if (!config.AllowWrite)
        {
            throw new McpException("write operations are disabled; set LAMPAC_MCP_ALLOW_WRITE=1 explicitly");
        }
    }

    public ModuleWriteResult Write(string module, string file, string content)
    {
        RequireWrite();

        var path = ResolveModuleFile(module, file);
        var info = new FileInfo(path);
        var contentBytes = Encoding.UTF8.GetByteCount(content);
        if (!info.Exists || info.Length > MaxFileBytes || contentBytes > MaxFileBytes)
        {
            throw new McpException("only existing text files up to 512 KiB can be replaced");
        }

        var extension = Path.GetExtension(path).ToLowerInvariant();
        switch (extension)
        {
            case ".json":
                try
                {
                    JsonNode.Parse(content);
                }
                catch (JsonException)
                {
                    throw new McpException("JSON validation failed: the new content is not valid JSON");
                }

                break;
            case ".js":
                ValidateJavaScript(content);
                break;
        }

        var backup = path + ".bak-mcp";
        File.Copy(path, backup, overwrite: true);
        WriteAtomically(path, content);
        return new ModuleWriteResult(true, Path.GetFileName(backup), extension == ".cs");
    }

    public string ModuleDirectory()
    {
        if (!IsConfigured)
        {
            throw new McpException("LAMPAC_ROOT must point to the Lampac runtime directory");
        }

        string root;
        try
        {
            root = RealPath(Path.GetFullPath(config.ModuleRoot!));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new McpException($"resolve LAMPAC_ROOT: {exception.Message}");
        }

        var moduleDirectory = Path.Combine(root, "module");
        if (!Directory.Exists(moduleDirectory))
        {
            throw new McpException("lampac module/ directory does not exist");
        }

        return RealPath(moduleDirectory);
    }

    public string ResolveModuleFile(string module, string file)
    {
        if (!ModuleNamePattern().IsMatch(module) || module is "." or ".." || module.StartsWith('.'))
        {
            throw new McpException("invalid module or file name");
        }

        if (!ModuleFilePattern().IsMatch(file) || Path.IsPathRooted(file) || file.Contains('\\'))
        {
            throw new McpException("invalid module or file name");
        }

        foreach (var part in file.Split('/'))
        {
            if (part is "." or ".." || part.StartsWith('.'))
            {
                throw new McpException("hidden files and path traversal are forbidden");
            }
        }

        var root = ModuleDirectory();
        var moduleDirectory = ResolveModuleDirectory(root, module);
        if (moduleDirectory is null)
        {
            throw new McpException($"module \"{module}\" does not exist");
        }

        var realModule = RealPath(moduleDirectory);
        if (!IsInside(root, realModule))
        {
            throw new McpException("path must be an allowed text file inside the named module");
        }

        var target = Path.Combine(realModule, file.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(target))
        {
            throw new McpException($"module file \"{file}\" does not exist");
        }

        var realTarget = RealPath(target);
        if (!IsInside(realModule, realTarget) ||
            !EditableExtensions.Contains(Path.GetExtension(realTarget).ToLowerInvariant()))
        {
            throw new McpException("path must be an allowed text file inside the named module");
        }

        return realTarget;
    }

    /// <summary>
    /// Locates a module directory the way Lampac's loader does: a direct child
    /// of module/ first, then inside manifest-less container directories
    /// (e.g. module/lampac-modules/FanCDN.2.0).
    /// </summary>
    private static string? ResolveModuleDirectory(string root, string module)
    {
        var direct = Path.Combine(root, module);
        if (Directory.Exists(direct))
        {
            return direct;
        }

        foreach (var container in Directory.EnumerateDirectories(root))
        {
            var candidate = Path.Combine(container, module);
            if (Directory.Exists(candidate) && File.Exists(Path.Combine(candidate, "manifest.json")))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>Resolves symlinks component by component, like realpath(3).</summary>
    public static string RealPath(string path)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full)
            ?? throw new McpException("path has no root");
        var current = root;
        foreach (var part in full[root.Length..]
                     .Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            string? target = null;
            if (Directory.Exists(current))
            {
                target = Directory.ResolveLinkTarget(current, returnFinalTarget: true)?.FullName;
            }
            else if (File.Exists(current))
            {
                target = File.ResolveLinkTarget(current, returnFinalTarget: true)?.FullName;
            }

            if (target is not null)
            {
                current = target;
            }
        }

        return current;
    }

    public static bool IsInside(string root, string target)
    {
        var relative = Path.GetRelativePath(root, target);
        return relative != ".." &&
               !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
               !Path.IsPathRooted(relative);
    }

    private static void ValidateJavaScript(string content)
    {
        var result = ProcessRunner.Run("node", ["--check", "-"], content, TimeSpan.FromSeconds(10));
        if (result.ExitCode != 0)
        {
            throw new McpException($"JavaScript syntax validation failed: {ProcessRunner.Snippet(result.StandardError)}");
        }
    }

    private static void WriteAtomically(string path, string content)
    {
        var directory = Path.GetDirectoryName(path)
            ?? throw new McpException("module file has no directory");
        var temporary = Path.Combine(directory, $".mcp-{Guid.NewGuid():N}");
        try
        {
            File.WriteAllText(temporary, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(temporary, File.GetUnixFileMode(path));
            }

            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    [GeneratedRegex("^[A-Za-z0-9_.-]{1,80}$", RegexOptions.CultureInvariant)]
    private static partial Regex ModuleNamePattern();

    [GeneratedRegex("^[A-Za-z0-9_./-]{1,300}$", RegexOptions.CultureInvariant)]
    private static partial Regex ModuleFilePattern();
}
