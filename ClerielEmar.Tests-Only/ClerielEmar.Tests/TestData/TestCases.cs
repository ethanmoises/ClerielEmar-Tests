namespace ClerielEmar.Tests.TestData;

public static class TestCases
{
    public static TestCaseData Variant(string id, string fr, string suffix, params object[] args) => new TestCaseData(args).SetName(id + "_" + suffix).SetProperty("TestCaseId", id).SetProperty("RequirementId", fr);
}
