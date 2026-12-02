using Atlas.Auto.Tests.TestHelpers.Services;
using Atlas.Auto.Tests.TestHelpers.Settings;
using Atlas.Auto.Tests.Tests;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework.Interfaces;

namespace Atlas.Auto.Tests.TestHelpers.Attributes;

/// <summary>
/// Marks a test that needs donor genotype precomputation, so that an imported donor gets its precomputed genotype sets.
/// The test is skipped, before it does any work, where the precomputation is turned off: AN UAT and AN LIVE set
/// <c>DonorGenotypePrecomputation:Enabled</c> to false on the Donor Management function app (ATL-620).
/// </summary>
/// <remarks>Only reads the setting; it never changes it.</remarks>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
internal class RequiresDonorGenotypePrecomputationAttribute : NUnitAttribute, ITestAction
{
    private const string FunctionAppKey = "MatchingDonorManagement";
    private const string SettingKey = "DonorGenotypePrecomputation:Enabled";

    public ActionTargets Targets => ActionTargets.Test;

    public void BeforeTest(ITest test)
    {
        // Take the setting from the function app that precomputes imported donors
        var appName = TestBase.Provider.GetRequiredService<AzureResourceSettings>().FunctionApps[FunctionAppKey];
        var functionAppHelper = TestBase.Provider.GetRequiredService<FunctionAppHelper>();
        var value = functionAppHelper.GetAppSetting(appName, SettingKey).GetAwaiter().GetResult();

        // Atlas treats a missing setting as true, so only an explicit false skips the test
        if (bool.TryParse(value, out var enabled) && !enabled)
            Assert.Ignore($"{SettingKey} is false on {appName}: donor genotype precomputation is turned off on this environment, " +
                          "so imported donors get no precomputed genotype sets");
    }

    public void AfterTest(ITest test)
    {
    }
}
