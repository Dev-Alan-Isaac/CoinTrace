using MaterialDesignThemes.Wpf;

namespace CoinTrace.Tests;

[TestClass]
public class GoalIconTests : SandboxTest
{
    [TestMethod]
    public void EveryGoalIconExistsAndHasAColour()
    {
        foreach (var (icon, color) in GoalIcons.All)
        {
            Assert.IsTrue(Enum.TryParse<PackIconKind>(icon, out _), icon);
            CollectionAssert.Contains(PickColors.All, color, icon);
        }
    }

    [TestMethod]
    public void TheIconIsSavedAndKept()
    {
        var account = S.Account();
        Assert.IsNull(S.Goals.Save(null, "Beach", 500, "USD", account.Id, LoanPriority.Low, null, "", "Beach"));
        var goal = S.Goals.All.Single();
        Assert.IsNull(S.Goals.Save(goal.Id, "Beach trip", 600, "USD", account.Id, LoanPriority.Low, null, ""));
        Assert.AreEqual("Beach", S.Goals.All.Single().Icon);
        Assert.AreEqual(GoalIcons.Plain, GoalIcons.Of("").Icon);
    }

    [TestMethod]
    public void DebtCategoriesHaveIconsAndAreKept()
    {
        foreach (var (key, icon, color) in DebtCategories.All)
        {
            Assert.IsTrue(Enum.TryParse<PackIconKind>(icon, out _), key);
            CollectionAssert.Contains(PickColors.All, color, key);
        }
        Assert.IsNull(S.Debts.Save(null, "Card", 100, 0, 0, Sandbox.Today, "CreditCard"));
        var debt = S.Debts.All.Single();
        Assert.IsNull(S.Debts.Save(debt.Id, "Visa", 100, 0, 0, Sandbox.Today));
        Assert.AreEqual("CreditCard", S.Debts.All.Single().Category);
        Assert.AreEqual(DebtCategories.Plain, DebtCategories.Of("").Key);
    }
}
