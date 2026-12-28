using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CopilotStatusNotifier.Tests;

[TestClass]
public sealed class CopilotPrimarySourceFeatureTests
{
    [TestMethod]
    public void Parse_DefaultsToOutput()
    {
        Assert.AreEqual(CopilotPrimarySourceKind.Output, CopilotPrimarySourceFeature.Parse(null));
        Assert.AreEqual(CopilotPrimarySourceKind.Output, CopilotPrimarySourceFeature.Parse(string.Empty));
        Assert.AreEqual(CopilotPrimarySourceKind.Output, CopilotPrimarySourceFeature.Parse("output"));
        Assert.AreEqual(CopilotPrimarySourceKind.Output, CopilotPrimarySourceFeature.Parse("unknown"));
    }

    [TestMethod]
    public void Parse_AcceptsHarnessAndMefCaseInsensitively()
    {
        Assert.AreEqual(CopilotPrimarySourceKind.Harness, CopilotPrimarySourceFeature.Parse("harness"));
        Assert.AreEqual(CopilotPrimarySourceKind.Harness, CopilotPrimarySourceFeature.Parse("HARNESS"));
        Assert.AreEqual(CopilotPrimarySourceKind.Harness, CopilotPrimarySourceFeature.Parse("mef"));
        Assert.AreEqual(CopilotPrimarySourceKind.Harness, CopilotPrimarySourceFeature.Parse("Mef"));
    }
}