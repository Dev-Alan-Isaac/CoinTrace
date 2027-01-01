using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace CoinTrace.Tests;

[TestClass]
public class SheetBackupTests : SandboxTest
{
    private string Sheet => Path.Combine(S.Folder, "cloud", "money.xlsx");

    private void Connect(BackupService.SheetContent expected = BackupService.SheetContent.Nothing)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Sheet)!);
        Assert.AreEqual(expected, S.Backups.ConnectSheet(Sheet));
    }

    private string AllText()
    {
        using var zip = ZipFile.OpenRead(Sheet);
        return string.Concat(zip.Entries.Where(e => e.FullName.EndsWith(".xml")).Select(e => { using var r = new StreamReader(e.Open()); return r.ReadToEnd(); }));
    }

    [TestMethod]
    public void EverythingComesBackFromTheFile()
    {
        var loan = S.Loan(S.Borrower("=1+1 <Ñandú> 😀").Id);
        Connect();
        Assert.IsNull(S.Backups.UpdateSheet(replaceOther: false));
        StringAssert.Contains(AllText(), "=1+1 &lt;Ñandú&gt; 😀");   // readable, and as text
        string before = File.ReadAllText(Path.Combine(S.Folder, "borrowers.json"));

        S.Borrower("Added later");
        File.Delete(Path.Combine(S.Folder, "loans.json"));
        Assert.IsNull(S.Backups.RestoreSheet());
        Assert.AreEqual(before, File.ReadAllText(Path.Combine(S.Folder, "borrowers.json")));
        StringAssert.Contains(File.ReadAllText(Path.Combine(S.Folder, "loans.json")), loan.Id);
        Assert.IsTrue(S.Backups.GetBackups().Any(b => b.Kind == BackupService.BackupKind.BeforeRestore));
        Assert.AreEqual(BackupService.SheetContent.Ours, S.Backups.InspectSheet());
    }

    [TestMethod]
    public void AFileWithSomethingElseIsOnlyReplacedWhenAsked()
    {
        S.Borrower();
        Directory.CreateDirectory(Path.GetDirectoryName(Sheet)!);
        File.WriteAllText(Sheet, "my own file");
        Connect(BackupService.SheetContent.Foreign);
        Assert.AreEqual("Str_Sheet_Different", S.Backups.UpdateSheet(replaceOther: false));
        Assert.AreEqual("my own file", File.ReadAllText(Sheet));
        Assert.AreEqual("Str_Sheet_NoBackup", S.Backups.RestoreSheet());
        Assert.IsNull(S.Backups.UpdateSheet(replaceOther: true));
        Assert.IsNull(S.Backups.UpdateSheet(replaceOther: false));
    }

    [TestMethod]
    public void AnotherPcCannotWipeTheGoodCopy()
    {
        S.Borrower("From the old PC");
        Connect();
        Assert.IsNull(S.Backups.UpdateSheet(replaceOther: false));
        byte[] good = File.ReadAllBytes(Sheet);

        using var other = new Sandbox();
        other.Borrower("New PC");
        Assert.AreEqual(BackupService.SheetContent.OtherBackup, other.Backups.ConnectSheet(Sheet));
        Assert.AreEqual("Str_Sheet_Different", other.Backups.UpdateSheet(replaceOther: false));
        CollectionAssert.AreEqual(good, File.ReadAllBytes(Sheet));
        Assert.IsNull(other.Backups.RestoreSheet());
        StringAssert.Contains(File.ReadAllText(Path.Combine(other.Folder, "borrowers.json")), "From the old PC");
        Assert.IsNull(other.Backups.UpdateSheet(replaceOther: false));
    }

    [TestMethod]
    public void AFileInUseOrAMissingFolderIsReported()
    {
        S.Borrower();
        Connect();
        Assert.IsNull(S.Backups.UpdateSheet(replaceOther: false));
        using (new FileStream(Sheet, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.AreEqual("Str_Sheet_InUse", S.Backups.UpdateSheet(replaceOther: false));
        Directory.Delete(Path.GetDirectoryName(Sheet)!, recursive: true);
        Assert.AreEqual("Str_Sheet_NoFolder", S.Backups.UpdateSheet(replaceOther: false));
    }

    [TestMethod]
    public void TheFileIsUpdatedAfterAChange()
    {
        S.Borrower();
        Connect();
        Assert.IsNull(S.Backups.UpdateSheet(replaceOther: false));
        S.Backups.AutoOnChange = false;   // the file has its own switch
        S.Backups.StartWatching();
        S.Borrower("Changed later");
        for (int i = 0; i < 100 && !AllText().Contains("Changed later"); i++) Thread.Sleep(100);
        StringAssert.Contains(AllText(), "Changed later");
    }

    [TestMethod]
    public void WhereTheFileIsIsNotReadable()
    {
        Connect();
        Assert.AreEqual(Sheet, new BackupService(S.Folder).SheetPath);
        Assert.IsFalse(File.ReadAllText(Path.Combine(S.Folder, "backup.json")).Contains("money"));
        S.Backups.DisconnectSheet();
        Assert.IsNull(new BackupService(S.Folder).SheetPath);
    }

    /// <summary>Excel and Google Sheets move the texts to a shared list when they save.</summary>
    [TestMethod]
    public void ItIsStillReadAfterExcelSavedIt()
    {
        byte[] payload = Enumerable.Range(0, 100_000).Select(i => (byte)(i * 31)).ToArray();
        byte[] book = XlsxBackup.Write("Cover", ["a"], [("Debts", Encoding.UTF8.GetBytes("""[{"Id":"D1","Payments":[{"Amount":1.5,"Date":"2026-12-01"}]}]"""))], payload);
        using var ms = new MemoryStream();
        ms.Write(book);
        XNamespace n = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Update, leaveOpen: true))
        {
            Assert.IsTrue(zip.Entries.Any(e => e.FullName == "xl/worksheets/sheet4.xml"));   // cover, debts, their payments, the hidden one
            var shared = new XElement(n + "sst");
            foreach (var e in zip.Entries.Where(e => e.FullName.StartsWith("xl/worksheets/")).ToList())
            {
                XDocument x;
                using (var s = e.Open()) x = XDocument.Load(s);
                foreach (var c in x.Descendants(n + "c").Where(c => (string?)c.Attribute("t") == "inlineStr"))
                {
                    shared.Add(new XElement(n + "si", c.Element(n + "is")!.Elements()));
                    c.SetAttributeValue("t", "s");
                    c.ReplaceNodes(new XElement(n + "v", shared.Elements().Count() - 1));
                }
                string name = e.FullName;
                e.Delete();
                using var o = zip.CreateEntry(name).Open();
                x.Save(o);
            }
            using var so = zip.CreateEntry("xl/sharedStrings.xml").Open();
            new XDocument(shared).Save(so);
        }
        CollectionAssert.AreEqual(payload, XlsxBackup.ReadBackup(ms.ToArray()));
    }
}
