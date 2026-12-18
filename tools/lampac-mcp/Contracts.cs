using System.Text.Json.Serialization;

namespace LampacMcp;

public sealed record StatusResult(
    [property: JsonPropertyName("online")] bool Online,
    [property: JsonPropertyName("profiles")] int? Profiles,
    [property: JsonPropertyName("custom_plugins")] int CustomPlugins,
    [property: JsonPropertyName("module_count")] int? ModuleCount,
    [property: JsonPropertyName("configuration_sections")] int? ConfigurationSections);

public sealed record PluginInfo(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("author")] string Author,
    [property: JsonPropertyName("enabled")] bool Enabled,
    [property: JsonPropertyName("host")] string Host);

public sealed record PluginsResult(
    [property: JsonPropertyName("count")] int Count,
    [property: JsonPropertyName("plugins")] IReadOnlyList<PluginInfo> Plugins);

public sealed record PluginAddResult(
    [property: JsonPropertyName("ok")] bool Ok,
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("restart_may_be_required")] bool RestartMayBeRequired);

public sealed record OkResult(
    [property: JsonPropertyName("ok")] bool Ok,
    [property: JsonPropertyName("restart_may_be_required")] bool RestartMayBeRequired);

public sealed record ModuleInfo(
    [property: JsonPropertyName("module")] string Module,
    [property: JsonPropertyName("enabled_in_manifest")] bool EnabledInManifest);

public sealed record ModulesResult(
    [property: JsonPropertyName("count")] int Count,
    [property: JsonPropertyName("modules")] IReadOnlyList<ModuleInfo> Modules);

public sealed record ModuleWriteResult(
    [property: JsonPropertyName("ok")] bool Ok,
    [property: JsonPropertyName("backup")] string Backup,
    [property: JsonPropertyName("restart_required_for_cs")] bool RestartRequiredForCs);

public sealed record ModuleCreateResult(
    [property: JsonPropertyName("module")] string Module,
    [property: JsonPropertyName("template")] string Template,
    [property: JsonPropertyName("created_files")] IReadOnlyList<string> CreatedFiles,
    [property: JsonPropertyName("enable")] bool Enable,
    [property: JsonPropertyName("restart_required")] bool RestartRequired);

public sealed record ModuleValidateResult(
    [property: JsonPropertyName("module")] string Module,
    [property: JsonPropertyName("ok")] bool Ok,
    [property: JsonPropertyName("missing_files")] IReadOnlyList<string> MissingFiles,
    [property: JsonPropertyName("unlisted_files")] IReadOnlyList<string> UnlistedFiles,
    [property: JsonPropertyName("errors")] IReadOnlyList<string> Errors,
    [property: JsonPropertyName("warnings")] IReadOnlyList<string> Warnings);

public sealed record ModuleActivateResult(
    [property: JsonPropertyName("module")] string Module,
    [property: JsonPropertyName("ok")] bool Ok,
    [property: JsonPropertyName("rolled_back")] bool RolledBack,
    [property: JsonPropertyName("restart_exit_code")] int RestartExitCode,
    [property: JsonPropertyName("message")] string Message);

public sealed record ProfilesResult([property: JsonPropertyName("count")] int Count);

public sealed record RestartResult(
    [property: JsonPropertyName("ok")] bool Ok,
    [property: JsonPropertyName("exit_code")] int ExitCode,
    [property: JsonPropertyName("message")] string Message);
