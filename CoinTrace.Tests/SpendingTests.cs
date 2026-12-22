namespace CoinTrace.Tests;

[TestClass]
public class ExpenseTests : SandboxTest
{
    [TestMethod]
    public void PayingARepeatingExpenseMakesTheNextOneOnce()
    {
        Assert.IsNull(S.Expenses.Add("Wifi", 780, Today, ExpenseRepeat.Monthly, ExpenseStatus.Pending, "", out var e));
        Assert.IsNull(S.Expenses.SetPaid(e!.Id, true, out var next));
        Assert.IsNotNull(next);
        S.Expenses.SetPaid(e.Id, false, out _);
        S.Expenses.SetPaid(e.Id, true, out _);
        Assert.AreEqual(2, S.Expenses.All.Count);
    }

    [TestMethod]
    public void PendingAndPastIsOverdue()
    {
        S.Expenses.Add("Rent", 100, Today.AddDays(-1), ExpenseRepeat.None, ExpenseStatus.Pending, "", out var e);
        Assert.AreEqual(ExpenseState.Overdue, e!.StateOn(Today));
    }

    [TestMethod]
    public void CategoryIsRequired()
        => Assert.IsNotNull(S.Expenses.Add("", 10, Today, ExpenseRepeat.None, ExpenseStatus.Pending, "", out _));
}

[TestClass]
public class BudgetTests : SandboxTest
{
    [TestMethod]
    public void TheOneMonthBudgetWins()
    {
        var month = new DateOnly(Today.Year, Today.Month, 1);
        S.Budgets.Add("Food", 100, null, "", out _);
        S.Budgets.Add("Food", 250, month, "", out _);
        Assert.AreEqual(250m, BudgetStore.Effective(S.Budgets.All, "food", month)!.Amount);
        Assert.AreEqual(100m, BudgetStore.Effective(S.Budgets.All, "Food", month.AddMonths(1))!.Amount);
    }

    [TestMethod]
    public void NoSecondBudgetForTheSamePeriod()
    {
        S.Budgets.Add("Food", 100, null, "", out _);
        Assert.AreEqual("Str_Budget_Duplicate", S.Budgets.Add("food", 1, null, "", out _));
    }
}

[TestClass]
public class CategoryTests : SandboxTest
{
    [TestMethod]
    public void UsualCategoriesAreOfferedWithoutWritingAFile()
    {
        Assert.AreEqual(14, S.Categories.List().Count);
        Assert.IsFalse(File.Exists(Path.Combine(S.Folder, CategoryStore.FileName)));
    }

    [TestMethod]
    public void RenameCarriesOverAndUsedOnesStay()
    {
        S.Expenses.Add("Wifi", 780, Today, ExpenseRepeat.None, ExpenseStatus.Pending, "", out _);
        S.Budgets.Add("Wifi", 800, null, "", out _);
        Assert.IsNull(S.Categories.Save("Str_Expense_Cat_Wifi", "Internet", "Wifi"));
        Assert.IsNull(S.Categories.Save("Wifi", "Home internet", "Wifi"));
        Assert.AreEqual("Home internet", S.Expenses.All[0].Category);
        Assert.AreEqual("Home internet", S.Budgets.All[0].Category);
        Assert.AreEqual("Str_Cat_InUse", S.Categories.Delete("Home internet"));
    }

    [TestMethod]
    public void NoTwoWithTheSameName()
    {
        Assert.IsNull(S.Categories.Save(null, "Pets", "PawOutline"));
        Assert.AreEqual("Str_Cat_Duplicate", S.Categories.Save(null, "pets", "Wifi"));
    }

    [TestMethod]
    public void ColoursAreDefaultedChosenAndKept()
    {
        Assert.IsTrue(S.Categories.Items().All(i => PickColors.All.Contains(i.Color)));
        Assert.IsTrue(S.AccountTypes.Items().All(i => PickColors.All.Contains(i.Color)));
        string red = PickColors.All[6];
        Assert.IsNull(S.Categories.Save(null, "Pets", "PawOutline", red));
        Assert.IsNull(S.Categories.Save("Pets", "Animals", "PawOutline"));
        Assert.AreEqual(red, S.Categories.Items().Single(i => i.Name == "Animals").Color);
        Assert.AreEqual(PickColors.Or(null, "Gym"), PickColors.Or("", "gym"));
    }

    [TestMethod]
    public void EveryIconExists()
    {
        foreach (string icon in S.Categories.IconChoices.Concat(S.AccountTypes.IconChoices))
            Assert.IsTrue(Enum.TryParse<MaterialDesignThemes.Wpf.PackIconKind>(icon, out _), icon);
    }
}
