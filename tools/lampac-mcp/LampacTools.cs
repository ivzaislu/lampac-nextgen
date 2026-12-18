using System.ComponentModel;
using System.Globalization;
using System.Text.RegularExpressions;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace LampacMcp;

/// <summary>MCP tool surface exposed to the MCP client.</summary>
[McpServerToolType]
public sealed partial class LampacTools
{
    private const int DefaultLogLines = 50;
    private const int MinLogLines = 5;
    private const int MaxLogLines = 100;
    private const int MaxLogChars = 16000;
    private const int MaxRestartMessageChars = 1000;

    private readonly LampacConfig config;
    private readonly PanelClient panel;
    private readonly ModuleStore modules;

    public LampacTools(LampacConfig config, PanelClient panel, ModuleStore modules)
    {
        this.config = config;
        this.panel = panel;
        this.modules = modules;
    }

    [McpServerTool(Name = "lampac_status", UseStructuredContent = true)]
    [Description("Test AdminPanel access and return a non-secret service summary.")]
    public Task<StatusResult> Status(CancellationToken cancellationToken) =>
        panel.GetStatusAsync(modules, cancellationToken);

    [McpServerTool(Name = "lampac_plugins", UseStructuredContent = true)]
    [Description("List configured custom Lampa plugins without leaking tokenized URLs.")]
    public async Task<PluginsResult> Plugins(CancellationToken cancellationToken)
    {
        var plugins = await panel.ListPluginsAsync(cancellationToken).ConfigureAwait(false);
        return new PluginsResult(plugins.Count, plugins);
    }

    [McpServerTool(Name = "lampac_plugin_add", UseStructuredContent = true)]
    [Description("Add a custom Lampa plugin (requires LAMPAC_MCP_ALLOW_WRITE=1).")]
    public Task<PluginAddResult> PluginAdd(
        [Description("Custom plugin display name (1-120 characters)")] string name,
        [Description("HTTP(S) URL, a root-relative path, or a {localhost}/ path")] string url,
        [Description("Plugin author (default admin)")] string author = "admin",
        CancellationToken cancellationToken = default) =>
        panel.AddPluginAsync(name, url, author, cancellationToken);

    [McpServerTool(Name = "lampac_plugin_set_enabled", UseStructuredContent = true)]
    [Description("Enable or disable a custom plugin by the opaque ID returned by lampac_plugins.")]
    public Task<OkResult> PluginSetEnabled(
        [Description("Opaque plugin ID returned by lampac_plugins")] string plugin_id,
        [Description("true to enable the plugin, false to disable it")] bool enabled,
        CancellationToken cancellationToken = default) =>
        panel.SetPluginEnabledAsync(plugin_id, enabled, cancellationToken);

    [McpServerTool(Name = "lampac_plugin_delete", UseStructuredContent = true)]
    [Description("Remove a custom plugin by opaque ID (write access required).")]
    public Task<OkResult> PluginDelete(
        [Description("Opaque plugin ID returned by lampac_plugins")] string plugin_id,
        CancellationToken cancellationToken = default) =>
        panel.DeletePluginAsync(plugin_id, cancellationToken);

    [McpServerTool(Name = "lampac_modules", UseStructuredContent = true)]
    [Description("List installed module manifests (set LAMPAC_ROOT).")]
    public ModulesResult Modules()
    {
        var installed = modules.List();
        return new ModulesResult(installed.Count, installed);
    }

    [McpServerTool(Name = "lampac_module_read")]
    [Description("Read a permitted module text file; its content may be sensitive (administrator only).")]
    public string ModuleRead(
        [Description("Module directory name")] string module,
        [Description("Module-relative text file path")] string file) =>
        modules.Read(module, file);

    [McpServerTool(Name = "lampac_module_write", UseStructuredContent = true)]
    [Description("Replace one module text file, retaining a .bak-mcp backup; restart separately.")]
    public ModuleWriteResult ModuleWrite(
        [Description("Module directory name")] string module,
        [Description("Module-relative text file path")] string file,
        [Description("New file content")] string content) =>
        modules.Write(module, file, content);

    [McpServerTool(Name = "lampac_module_create", UseStructuredContent = true)]
    [Description("Scaffold a new module from an embedded Lampac template (write access required). " +
                "Templates mirror official module layouts: online = VOD provider " +
                "(BaseOnlineController + IModuleOnline, like Modules/OnlineRUS providers), " +
                "service = utility module (IModuleLoaded + custom routes, like LogUserRequest-Lite). " +
                "Created disabled by default; fill in the sources with lampac_module_write, " +
                "check with lampac_module_validate, then activate with lampac_module_activate.")]
    public ModuleCreateResult ModuleCreate(
        [Description("New module directory name (1-80 characters of A-Z a-z 0-9 . _ -)")] string module,
        [Description("Template name: online (VOD provider) or service (utility module); default online")] string template = "online",
        [Description("Write the manifest with enable=true; keep the default false until the module is ready")] bool enable = false) =>
        modules.Create(module, template, enable);

    [McpServerTool(Name = "lampac_module_validate", UseStructuredContent = true)]
    [Description("Check a module's manifest.json and file tree: JSON errors, missing tree files, " +
                "C# files not listed in the tree (they will not be compiled). Does not compile code.")]
    public ModuleValidateResult ModuleValidate(
        [Description("Module directory name")] string module) =>
        modules.Validate(module);

    [McpServerTool(Name = "lampac_module_enable", UseStructuredContent = true)]
    [Description("Toggle the enable flag in a module's manifest.json (write access required). " +
                "The change only takes effect after a restart; use lampac_module_activate for " +
                "a safe enable-with-verify-and-rollback.")]
    public OkResult ModuleEnable(
        [Description("Module directory name")] string module,
        [Description("true to enable, false to disable; default true")] bool enabled = true) =>
        modules.SetEnabled(module, enabled);

    [McpServerTool(Name = "lampac_module_activate", UseStructuredContent = true)]
    [Description("Enable a module, run the safe restart and verify Lampac health; if the service " +
                "does not come back healthy the module is disabled again and Lampac is restarted " +
                "(automatic rollback). Requires write and restart permissions. A restart is refused " +
                "while viewers are actively streaming; the module then stays enabled but unloaded. " +
                "The verify-and-rollback runs to completion on the server even if this call times " +
                "out or the client disconnects; in that case re-check the outcome with lampac_status " +
                "and lampac_module_read.")]
    public async Task<ModuleActivateResult> ModuleActivate(
        [Description("Module directory name")] string module,
        [Description("Seconds to wait for Lampac health after the restart (default 30)")] int waitSeconds = 30)
    {
        if (!config.AllowWrite)
        {
            throw new McpException("write operations are disabled; set LAMPAC_MCP_ALLOW_WRITE=1 explicitly");
        }

        if (!config.AllowRestart)
        {
            throw new McpException("restart is disabled; set LAMPAC_MCP_ALLOW_RESTART=1 explicitly");
        }

        var validation = modules.Validate(module);
        if (validation.Errors.Count != 0)
        {
            return new ModuleActivateResult(module, false, false, -1,
                "manifest validation failed: " + string.Join("; ", validation.Errors));
        }

        modules.SetEnabled(module, true);

        var restart = RunRestartScript();
        var message = TailText(restart.StandardOutput + restart.StandardError, MaxRestartMessageChars);

        // exit code 2: the script refused because viewers are streaming;
        // nothing was restarted, so there is nothing to roll back.
        if (restart.ExitCode == RestartRefusedExitCode)
        {
            return new ModuleActivateResult(module, false, false, restart.ExitCode,
                "restart refused (viewers are actively streaming); module is enabled but not loaded yet: " + message);
        }

        // Deliberately not tied to any caller cancellation: a client that times
        // out or disconnects must not abort the flow half-way, because the
        // rollback half of activate has to run no matter what.
        var deadline = DateTime.UtcNow.AddSeconds(Math.Clamp(waitSeconds, 5, 120));
        while (true)
        {
            if (await ProbeAsync(config))
            {
                return new ModuleActivateResult(module, true, false, restart.ExitCode, message);
            }

            if (DateTime.UtcNow >= deadline)
                break;

            await Task.Delay(HealthPollInterval);
        }

        // Lampac did not come back healthy: roll the module back and restart again.
        modules.SetEnabled(module, false);
        var rollback = RunRestartScript();
        var rollbackMessage = TailText(rollback.StandardOutput + rollback.StandardError, MaxRestartMessageChars);

        // The rollback restart needs the same grace period as the first one:
        // Lampac recompiles every enabled module before the port answers.
        var rollbackDeadline = DateTime.UtcNow.AddSeconds(Math.Clamp(waitSeconds, 5, 120));
        var recovered = false;
        while (true)
        {
            if (await ProbeAsync(config))
            {
                recovered = true;
                break;
            }

            if (DateTime.UtcNow >= rollbackDeadline)
                break;

            await Task.Delay(HealthPollInterval);
        }

        return new ModuleActivateResult(module, false, true, restart.ExitCode,
            recovered
                ? "module broke Lampac startup, was disabled again, and Lampac is healthy: " + rollbackMessage
                : "module was disabled again but Lampac is still unhealthy; manual intervention needed: " +
                  message + " / " + rollbackMessage);
    }

    private const int RestartRefusedExitCode = 2;
    private static readonly TimeSpan HealthPollInterval = TimeSpan.FromSeconds(2);

    private ProcessResult RunRestartScript()
    {
        var script = Path.GetFullPath(config.RestartScript);
        if (!File.Exists(script))
        {
            throw new McpException($"safe restart script is not installed: {script}");
        }

        try
        {
            return ProcessRunner.Run(script, [], standardInput: null, TimeSpan.FromSeconds(60));
        }
        catch (TimeoutException exception)
        {
            throw new McpException(exception.Message);
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
            throw new McpException($"run restart script: {exception.Message}");
        }
    }

    /// <summary>Any HTTP response (even an error status) means Lampac is up.</summary>
    private static async Task<bool> ProbeAsync(LampacConfig config)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
            await http.GetAsync(config.BaseUri).ConfigureAwait(false);
            return true;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            return false;
        }
    }

    [McpServerTool(Name = "lampac_profiles_count", UseStructuredContent = true)]
    [Description("Return only the number of accsdb profiles, never their names or credentials.")]
    public async Task<ProfilesResult> Profiles(CancellationToken cancellationToken) =>
        new(await panel.GetProfilesCountAsync(cancellationToken).ConfigureAwait(false) ?? 0);

    [McpServerTool(Name = "lampac_logs")]
    [Description("Read limited journal lines (explicitly enable LAMPAC_MCP_ALLOW_LOGS=1).")]
    public string Logs([Description("Journal lines to read (5-100, default 50)")] int lines = DefaultLogLines)
    {
        if (!config.AllowLogs)
        {
            throw new McpException(
                "logs are disabled because they can contain private information; set LAMPAC_MCP_ALLOW_LOGS=1 explicitly");
        }

        lines = lines switch
        {
            <= 0 => DefaultLogLines,
            < MinLogLines => MinLogLines,
            > MaxLogLines => MaxLogLines,
            _ => lines,
        };

        ProcessResult result;
        try
        {
            result = ProcessRunner.Run(
                "journalctl",
                ["-u", "lampac", "-n", lines.ToString(CultureInfo.InvariantCulture), "--no-pager", "--output=cat"],
                standardInput: null,
                TimeSpan.FromSeconds(10));
        }
        catch (TimeoutException exception)
        {
            throw new McpException(exception.Message);
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
            throw new McpException($"journalctl could not be started: {exception.Message}");
        }

        if (result.ExitCode != 0)
        {
            throw new McpException(
                $"journalctl returned an error; check journal permissions: {ProcessRunner.Snippet(result.StandardError)}");
        }

        return TailText(LogRedaction().Replace(result.StandardOutput, "$1=[REDACTED]"), MaxLogChars);
    }

    [McpServerTool(Name = "lampac_restart_safe", UseStructuredContent = true)]
    [Description("Run the optional safe restart script; never force active viewers offline.")]
    public RestartResult RestartSafe()
    {
        if (!config.AllowRestart)
        {
            throw new McpException("restart is disabled; set LAMPAC_MCP_ALLOW_RESTART=1 explicitly");
        }

        var script = Path.GetFullPath(config.RestartScript);
        if (!File.Exists(script))
        {
            throw new McpException($"safe restart script is not installed: {script}");
        }

        ProcessResult result;
        try
        {
            result = ProcessRunner.Run(script, [], standardInput: null, TimeSpan.FromSeconds(60));
        }
        catch (TimeoutException exception)
        {
            throw new McpException(exception.Message);
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
            throw new McpException($"run restart script: {exception.Message}");
        }

        var message = TailText(result.StandardOutput + result.StandardError, MaxRestartMessageChars);
        return new RestartResult(result.ExitCode == 0, result.ExitCode, message);
    }

    private static string TailText(string text, int maxChars)
    {
        if (text.Length <= maxChars)
        {
            return text;
        }

        var tail = text[^maxChars..];
        if (char.IsLowSurrogate(tail[0]))
        {
            tail = tail[1..];
        }

        return tail;
    }

    [GeneratedRegex(
        "(?i)(password|passwd|token|secret|apikey|cookie)[=:]\\s*[^\\s&]+",
        RegexOptions.CultureInvariant)]
    private static partial Regex LogRedaction();
}
