namespace CoinTrace.Tests;

/// <summary>Installing on temporary folders only: nothing here writes the real install folder, shortcuts or registry.</summary>
[TestClass]
public class AppInstallerTests
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "CoinTrace.Tests", Guid.NewGuid().ToString("N"));
    private string Source => Path.Combine(_root, "download");
    private string Target => Path.Combine(_root, "Programs", "Coin Trace");

    [TestInitialize]
    public void Create() => Directory.CreateDirectory(Source);

    [TestCleanup]
    public void Remove() => Directory.Delete(_root, recursive: true);

    private void Release(string version, params string[] files)
    {
        Directory.Delete(Source, recursive: true);
        foreach (string file in files.Append(AppInstaller.ExeName))
        {
            string path = Path.Combine(Source, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, version);
        }
        File.WriteAllLines(Path.Combine(Source, AppInstaller.ListName), files.Append(AppInstaller.ExeName));
    }

    private void Install(CancellationToken token = default) => AppInstaller.InstallFiles(Source, Target, null, token);

    private string Read(string file) => File.ReadAllText(Path.Combine(Target, file));

    private void AssertOnlyTheInstallFolder() =>
        CollectionAssert.AreEqual(new[] { Target }, Directory.GetDirectories(Path.GetDirectoryName(Target)!));

    [TestMethod]
    public void Only_the_listed_files_are_installed()
    {
        Release("1", @"Images\logo.png");
        File.WriteAllText(Path.Combine(Source, "my holiday.jpg"), "someone unzipped into Downloads");
        Install();
        Assert.AreEqual("1", Read(@"Images\logo.png"));
        Assert.IsTrue(File.Exists(Path.Combine(Target, AppInstaller.ListName)));   // the installed copy knows it is a release too
        Assert.IsFalse(File.Exists(Path.Combine(Target, "my holiday.jpg")));
        AssertOnlyTheInstallFolder();
    }

    [TestMethod]
    public void An_update_replaces_the_files_and_drops_the_old_ones()
    {
        Release("1", "gone.dll");
        Install();
        Release("2", "new.dll");
        Install();
        Assert.AreEqual("2", Read(AppInstaller.ExeName));
        Assert.AreEqual("2", Read("new.dll"));
        Assert.IsFalse(File.Exists(Path.Combine(Target, "gone.dll")));
        AssertOnlyTheInstallFolder();
    }

    [TestMethod]
    public void An_update_that_fails_or_is_cancelled_keeps_the_old_version()
    {
        Release("1", "a.dll");
        Install();

        Release("2", "a.dll");
        Assert.ThrowsExactly<OperationCanceledException>(() => Install(new CancellationToken(canceled: true)));
        Assert.AreEqual("1", Read(AppInstaller.ExeName));

        using (File.OpenRead(Path.Combine(Target, "a.dll")))   // the installed app is open
        {
            try { Install(); Assert.Fail("installed over an open copy"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        Assert.AreEqual("1", Read(AppInstaller.ExeName));
        Assert.AreEqual("1", Read("a.dll"));

        File.Delete(Path.Combine(Source, "a.dll"));   // an incomplete download
        Assert.ThrowsExactly<FileNotFoundException>(() => Install());
        Assert.AreEqual("1", Read("a.dll"));
        AssertOnlyTheInstallFolder();
    }

    [TestMethod]
    public void A_folder_with_other_files_is_not_replaced()
    {
        Release("1");
        Directory.CreateDirectory(Target);
        File.WriteAllText(Path.Combine(Target, "notes.txt"), "mine");
        Assert.ThrowsExactly<IOException>(() => Install());
        Assert.AreEqual("mine", Read("notes.txt"));
    }

    [TestMethod]
    public void The_list_cannot_point_outside_the_folder() => CollectionAssert.AreEqual(
        new[] { "a.dll", @"Images\b.png" },
        AppInstaller.ReadList("a.dll\r\nImages/b.png\n\nA.DLL\n..\\x.txt\nImages\\..\\..\\x\nC:\\x.exe\n\\\\server\\x\n\\x\ninstall-files.txt\n").ToList());

    [TestMethod]
    [DataRow("1.1.0", "1.2.0", false, true)]
    [DataRow("1.2.0", "1.2.0", false, false)]   // the same version
    [DataRow("1.3.0", "1.2.0", false, false)]   // the installed one is newer
    [DataRow("1.1.0", "1.2.0", true, false)]    // this is the installed copy
    [DataRow(null, "1.2.0", false, false)]      // nothing installed
    public void An_update_is_offered_only_from_a_newer_copy(string? installed, string running, bool same, bool offer) =>
        Assert.AreEqual(offer, AppInstaller.ShouldOfferUpdate(installed, running, same));

    [TestMethod]
    public void A_shortcut_can_be_made()
    {
        string link = Path.Combine(_root, "Coin Trace.lnk");
        AppInstaller.MakeShortcut(link, Path.Combine(Source, AppInstaller.ExeName));
        Assert.IsTrue(File.Exists(link));
    }
}
