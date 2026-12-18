using Atlas.Auto.Tests.TestHelpers.Settings;
using Azure.ResourceManager;
using Azure.ResourceManager.AppService;
using Newtonsoft.Json.Linq;

namespace Atlas.Auto.Tests.TestHelpers.Services;

internal class FunctionAppHelper(
    ArmClient armClient, AzureResourceSettings resourceSettings, PollyRetry pollyRetry, RetrySettings retry)
{
    private const string RunningHostState = "Running";

    /// <summary>
    /// Azure can restart a function app twice after one change of its settings: on DEV the second host started 10 to 26 s after
    /// the first one. A host that has run for this long is the last one.
    /// </summary>
    private static readonly TimeSpan StableHostUptime = TimeSpan.FromSeconds(40);

    private static readonly HttpClient HostStatusClient = new();

    public async Task<string?> GetAppSetting(string functionAppName, string settingKey)
    {
        var settings = await GetSite(functionAppName).GetApplicationSettingsAsync();
        return settings.Value.Properties.TryGetValue(settingKey, out var value) ? value : null;
    }

    /// <summary>
    /// Sets the app settings in one update, not one per setting: each update restarts the function app. A null value removes its setting.
    /// </summary>
    public async Task SetAppSettings(string functionAppName, IReadOnlyDictionary<string, string?> values)
    {
        var site = GetSite(functionAppName);
        var settings = (await site.GetApplicationSettingsAsync()).Value;

        foreach (var (settingKey, value) in values)
        {
            if (value == null)
                settings.Properties.Remove(settingKey);
            else
                settings.Properties[settingKey] = value;
        }

        await site.UpdateApplicationSettingsAsync(settings);
    }

    /// <summary>
    /// Azure restarts the function app to apply a setting, and the app reads its settings only on start.
    /// So we wait for a host that started after the change; until then an old host may still process messages.
    /// Azure can restart it once more right after that, which would stop a test halfway, so the host must also be stable
    /// (<see cref="StableHostUptime"/>).
    /// </summary>
    /// <returns>True once a stable host started after the change is running; false if there is none in time.</returns>
    public async Task<bool> SetAppSettingsAndWaitForRestart(string functionAppName, IReadOnlyDictionary<string, string?> values)
    {
        var description = string.Join(", ", values.Select(v => $"'{v.Key}' = '{v.Value ?? "(removed)"}'"));
        var changedAt = DateTimeOffset.MinValue;
        await pollyRetry.ExecuteWithRetry(async () =>
        {
            // Taken in the attempt that succeeds: Azure may have applied an attempt that timed out on our side,
            // and the host it restarted would otherwise pass for the restart of this one
            var attemptStartedAt = DateTimeOffset.UtcNow;
            await SetAppSettings(functionAppName, values);
            changedAt = attemptStartedAt;
        }, retry.ApiCall, $"Set {functionAppName} settings {description}");

        return await pollyRetry.WaitUntil(
            async () =>
            {
                var startedAt = await GetRunningHostStartTime(functionAppName);
                return startedAt > changedAt && IsStable(startedAt);
            },
            retry.FunctionAppRestart, $"Wait for {functionAppName} to restart after {changedAt:O}");
    }

    /// <summary>
    /// For settings that are already set: an earlier change may still be restarting the function app.
    /// </summary>
    /// <returns>True once a stable host is running; false if there is none in time.</returns>
    public async Task<bool> WaitForStableHost(string functionAppName)
    {
        return await pollyRetry.WaitUntil(
            async () => IsStable(await GetRunningHostStartTime(functionAppName)),
            retry.FunctionAppRestart, $"Wait for {functionAppName} host to run without a restart");
    }

    private static bool IsStable(DateTimeOffset? hostStartedAt)
    {
        return hostStartedAt != null && DateTimeOffset.UtcNow - hostStartedAt >= StableHostUptime;
    }

    /// <returns>
    /// How many instances the function app may scale out to (functionAppScaleLimit), or null when it has no limit of its own
    /// and may scale out to the maximum of its plan.
    /// </returns>
    public async Task<int?> GetScaleLimit(string functionAppName)
    {
        var config = await GetSite(functionAppName).GetWebSiteConfig().GetAsync();
        return config.Value.Data.FunctionAppScaleLimit;
    }

    /// <returns>App state as Azure reports it, e.g. "Running" or "Stopped".</returns>
    public async Task<string> GetState(string functionAppName)
    {
        return (await GetSite(functionAppName).GetAsync()).Value.Data.State;
    }

    /// <summary>
    /// Asks the Functions host for its status (admin endpoint, master key from ARM).
    /// </summary>
    /// <remarks>
    /// The endpoint answers from one instance only, so the result is the start time of the app only while it runs on one instance
    /// (see <see cref="GetScaleLimit"/>).
    /// </remarks>
    /// <returns>When the running host process started, or null while the host is not running.</returns>
    public async Task<DateTimeOffset?> GetRunningHostStartTime(string functionAppName)
    {
        var site = GetSite(functionAppName);
        var hostName = (await site.GetAsync()).Value.Data.DefaultHostName;
        var masterKey = (await site.GetHostKeysAsync()).Value.MasterKey;

        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://{hostName}/admin/host/status");
        request.Headers.Add("x-functions-key", masterKey);
        var requestedAt = DateTimeOffset.UtcNow;
        using var response = await HostStatusClient.SendAsync(request);
        response.EnsureSuccessStatusCode();

        var status = JObject.Parse(await response.Content.ReadAsStringAsync());
        if (status.Value<string>("state") != RunningHostState)
            return null;

        return requestedAt - TimeSpan.FromMilliseconds(status.Value<long>("processUptime"));
    }

    private WebSiteResource GetSite(string functionAppName)
    {
        var resourceId = WebSiteResource.CreateResourceIdentifier(
            resourceSettings.SubscriptionId, resourceSettings.ResourceGroupName, functionAppName);
        return armClient.GetWebSiteResource(resourceId);
    }
}
