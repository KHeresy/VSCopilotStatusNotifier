using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CopilotStatusNotifier.Tests;

[TestClass]
public sealed class CopilotHarnessShadowFeatureTests
{
    [TestMethod]
    public void IsEnabledValue_DefaultsToFalse()
    {
        Assert.IsFalse(CopilotHarnessShadowFeature.Parse(null));
        Assert.IsFalse(CopilotHarnessShadowFeature.Parse(string.Empty));
        Assert.IsFalse(CopilotHarnessShadowFeature.Parse("0"));
        Assert.IsFalse(CopilotHarnessShadowFeature.Parse("false"));
        Assert.IsFalse(CopilotHarnessShadowFeature.Parse("off"));
        Assert.IsFalse(CopilotHarnessShadowFeature.Parse("random"));
    }

    [TestMethod]
    public void IsEnabledValue_AcceptsDocumentedValuesCaseInsensitively()
    {
        Assert.IsTrue(CopilotHarnessShadowFeature.Parse("1"));
        Assert.IsTrue(CopilotHarnessShadowFeature.Parse("true"));
        Assert.IsTrue(CopilotHarnessShadowFeature.Parse("TRUE"));
        Assert.IsTrue(CopilotHarnessShadowFeature.Parse("yes"));
        Assert.IsTrue(CopilotHarnessShadowFeature.Parse("on"));
    }
}