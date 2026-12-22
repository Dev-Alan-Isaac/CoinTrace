namespace CoinTrace.Tests;

[TestClass]
public class CalcHistoryTests : SandboxTest
{
    [TestMethod]
    public void NewestFirstKeptOnDiskAndCleared()
    {
        var history = new CalcHistory(S.Folder);
        history.Add("1+1", "2");
        history.Add("2×3", "6");
        Assert.AreEqual("6", new CalcHistory(S.Folder).All[0].Answer);
        for (int i = 0; i < CalcHistory.Max + 5; i++) history.Add("0", "0");
        Assert.AreEqual(CalcHistory.Max, history.All.Count);
        history.Clear();
        Assert.AreEqual(0, new CalcHistory(S.Folder).All.Count);
    }

    [TestMethod]
    public void ADamagedFileIsIgnored()
    {
        File.WriteAllText(Path.Combine(S.Folder, "calchistory.json"), "not json");
        Assert.AreEqual(0, new CalcHistory(S.Folder).All.Count);
    }
}
