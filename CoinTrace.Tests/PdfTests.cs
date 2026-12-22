using CoinTrace.WPF.View;

namespace CoinTrace.Tests;

[TestClass]
public class PdfTests : SandboxTest
{
    private ReportData Data() => new(S.Borrowers.All, S.Loans.All, S.Deposits.All, S.Expenses.All, S.Budgets.All, S.Accounts.All, S.Accounts.Movements, S.Debts.All, S.Goals.All);

    private static bool IsPdf(string path) => File.ReadAllBytes(path) is [(byte)'%', (byte)'P', (byte)'D', (byte)'F', ..];

    [TestMethod]
    public void EveryReportAndAReceiptAreWrittenAsPdf()
    {
        var loan = S.Loan(S.Borrower().Id);
        S.Account();
        var today = Sandbox.Today;
        Report[] reports = [ReportBuilder.Personal(Data(), today, today), ReportBuilder.Lent(Data(), today, today), ReportBuilder.NetWorth(Data(), today, today)];
        for (int i = 0; i < reports.Length; i++)
        {
            string path = Path.Combine(S.Folder, $"r{i}.pdf");
            ReportPdf.Save(reports[i], path);
            Assert.IsTrue(IsPdf(path));
        }
        string receipt = Path.Combine(S.Folder, "receipt.pdf");
        ReportPdf.SaveReceipt("DP-0001", [("Loan", loan.Name, false), ("Amount", "$10.00", true)], receipt);
        Assert.IsTrue(IsPdf(receipt));
    }
}
