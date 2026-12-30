using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CopilotStatusNotifier.Tests;

[TestClass]
public sealed class CopilotPrimarySourceFeatureTests
{
    [TestMethod]
    public void Parse_DefaultsToHarness()
    {
        Assert.AreEqual(CopilotPrimarySourceKind.Harness, CopilotPrimarySourceFeature.Parse(null));
        Assert.AreEqual(CopilotPrimarySourceKind.Harness, CopilotPrimarySourceFeature.Parse(string.Empty));
        Assert.AreEqual(CopilotPrimarySourceKind.Harness, CopilotPrimarySourceFeature.Parse("harness"));
        Assert.AreEqual(CopilotPrimarySourceKind.Harness, CopilotPrimarySourceFeature.Parse("HARNESS"));
        Assert.AreEqual(CopilotPrimarySourceKind.Harness, CopilotPrimarySourceFeature.Parse("mef"));
        Assert.AreEqual(CopilotPrimarySourceKind.Harness, CopilotPrimarySourceFeature.Parse("Mef"));
        Assert.AreEqual(CopilotPrimarySourceKind.Harness, CopilotPrimarySourceFeature.Parse("unknown"));
    }

    [TestMethod]
    public void Parse_AcceptsOutputCaseInsensitively()
    {
        Assert.AreEqual(CopilotPrimarySourceKind.Output, CopilotPrimarySourceFeature.Parse("output"));
        Assert.AreEqual(CopilotPrimarySourceKind.Output, CopilotPrimarySourceFeature.Parse("OUTPUT"));
    }
}