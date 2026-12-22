namespace CoinTrace.Tests;

[TestClass]
public class ReportTests : SandboxTest
{
    private ReportData Data() => new(S.Borrowers.All, S.Loans.All, S.Deposits.All, S.Expenses.All, S.Budgets.All, S.Accounts.All, S.Accounts.Movements, S.Debts.All, S.Goals.All);

    [TestMethod]
    public void LentReportShowsTrendAndStatusCharts()
    {
        var loan = S.Loan(S.Borrower().Id, start: Today);
        S.Deposits.Add(loan.Id, Today, 300, "", out _);
        var report = ReportBuilder.Lent(Data(), Today, Today);
        var charts = report.Sections.Where(s => s.Chart != null).Select(s => s.Chart!).ToList();
        Assert.AreEqual(2, charts.Count);
        Assert.AreEqual(1000m, charts[0].Series[0].Values[^1]);
        Assert.AreEqual(300m, charts[0].Series[1].Values[^1]);
        CollectionAssert.AreEqual(new decimal[] { 1, 0, 0 }, charts[1].Series.Select(s => s.Values[0]).ToArray());
    }

    [TestMethod]
    public void PersonalReportBuildsWithNoData() => Assert.IsTrue(ReportBuilder.Personal(Data(), Today, Today).Sections.Count > 0);
}

[TestClass]
public class BackupTests : SandboxTest
{
    [TestMethod]
    public void RestoreBringsBackWhatWasSaved()
    {
        S.Borrower("Kept");
        var backup = S.Backups.CreateBackup();
        S.Borrower("Added later");
        Assert.IsNull(S.Backups.Restore(backup));
        S.Borrowers.Reload();
        Assert.AreEqual("Kept", S.Borrowers.All.Single().Name);
    }

    [TestMethod]
    public void DamagedFileIsKeptAsideAndReplacedByTheBackup()
    {
        S.Borrower("Kept");
        S.Backups.CreateBackup();
        File.WriteAllText(Path.Combine(S.Folder, BorrowerStore.FileName), "not json");
        S.Borrowers.Reload();
        Assert.AreEqual("Kept", S.Borrowers.All.Single().Name);
        Assert.AreEqual(1, Directory.GetFiles(S.Folder, "borrowers.json.bad-*").Length);
    }

    [TestMethod]
    public void TheNewListsAreBackedUp()
    {
        var files = BackupService.DataSets.Select(d => d.File).ToList();
        CollectionAssert.Contains(files, CategoryStore.FileName);
        CollectionAssert.Contains(files, AccountTypeStore.FileName);
    }
}

[TestClass]
public class PasswordTests : SandboxTest
{
    [TestMethod]
    public async Task SetCheckLockRemove()
    {
        string file = Path.Combine(S.Folder, "lock.json");
        var appLock = new AppLock(file);
        await appLock.SetPasswordAsync("correct horse".ToCharArray());
        Assert.IsFalse(File.ReadAllText(file).Contains("correct horse"));
        appLock.Lock();
        Assert.IsFalse(await appLock.UnlockAsync("wrong one".ToCharArray()));
        Assert.IsTrue(appLock.IsLocked);
        Assert.IsTrue(await appLock.UnlockAsync("correct horse".ToCharArray()));
        appLock.RemovePassword();
        Assert.IsFalse(appLock.HasPassword);
    }
}
