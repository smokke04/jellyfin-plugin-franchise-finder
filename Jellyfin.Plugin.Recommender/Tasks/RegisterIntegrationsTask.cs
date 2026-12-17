using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.Recommender.Web;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Recommender.Tasks;

/// <summary>
/// At startup, registers the index.html injection with the File Transformation plugin (if installed).
/// Both plugins load in their own contexts, so the call goes through reflection.
/// </summary>
public class RegisterIntegrationsTask : IScheduledTask, IConfigurableScheduledTask
{
    /// <summary>The id of our transformation registration.</summary>
    public static readonly Guid TransformationId = Guid.Parse("4e1d9a3c-6a0f-4f55-9a4b-6b0c7f6f2b11");

    private readonly ILogger<RegisterIntegrationsTask> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="RegisterIntegrationsTask"/> class.
    /// </summary>
    /// <param name="logger">The logger.</param>
    public RegisterIntegrationsTask(ILogger<RegisterIntegrationsTask> logger)
    {
        _logger = logger;
    }

    /// <inheritdoc />
    public string Name => "Register Franchise Finder integrations";

    /// <inheritdoc />
    public string Key => "RecommenderRegisterIntegrations";

    /// <inheritdoc />
    public string Description => "Registers the detail-page rows script with File Transformation.";

    /// <inheritdoc />
    public string Category => "Franchise Finder";

    /// <inheritdoc />
    public bool IsHidden => true;

    /// <inheritdoc />
    public bool IsEnabled => true;

    /// <inheritdoc />
    public bool IsLogged => false;

    /// <inheritdoc />
    public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["id"] = TransformationId.ToString(),
            ["fileNamePattern"] = IndexTransformation.FileNamePattern,
            ["callbackAssembly"] = typeof(IndexTransformation).Assembly.FullName!,
            ["callbackClass"] = typeof(IndexTransformation).FullName!,
            ["callbackMethod"] = nameof(IndexTransformation.Transform),
        });

        if (Invoke("Jellyfin.Plugin.FileTransformation", "Jellyfin.Plugin.FileTransformation.PluginInterface", "RegisterTransformation", payload))
        {
            _logger.LogInformation("Recommender: registered detail-page rows with File Transformation");
        }
        else
        {
            _logger.LogWarning("Recommender: File Transformation plugin not found; detail-page rows will not appear in jellyfin-web");
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        return [new TaskTriggerInfo { Type = TaskTriggerInfoType.StartupTrigger }];
    }

    /// <summary>
    /// Calls a static method taking one Newtonsoft JObject on another plugin, without referencing Newtonsoft ourselves.
    /// </summary>
    private bool Invoke(string assemblyName, string typeName, string methodName, string json)
    {
        var assembly = AssemblyLoadContext.All
            .SelectMany(c => c.Assemblies)
            .FirstOrDefault(a => a.GetName().Name == assemblyName);
        var method = assembly?.GetType(typeName)?.GetMethod(methodName, BindingFlags.Public | BindingFlags.Static);
        var parameterType = method?.GetParameters().FirstOrDefault()?.ParameterType;
        var parse = parameterType?.GetMethod("Parse", BindingFlags.Public | BindingFlags.Static, [typeof(string)]);
        if (method is null || parse is null)
        {
            return false;
        }

        try
        {
            method.Invoke(null, [parse.Invoke(null, [json])]);
            return true;
        }
        catch (TargetInvocationException ex)
        {
            _logger.LogError(ex.InnerException ?? ex, "Recommender: {Type}.{Method} failed", typeName, methodName);
            return false;
        }
    }
}
