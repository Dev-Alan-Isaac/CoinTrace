namespace CoinTrace.Tests;

[TestClass]
public class UpdateCheckTests
{
    [TestMethod]
    [DataRow("v2.5.0", "2.4.1", true)]
    [DataRow("2.4.10", "2.4.9", true)]      // numbers, not text
    [DataRow("v2.4.1", "2.4.1", false)]
    [DataRow("2.4", "2.4.0", false)]         // the same release
    [DataRow("v2.4.0", "2.4.1", false)]      // older on GitHub
    [DataRow("v3.0.0-beta", "2.9.9", true)]
    [DataRow("latest", "2.4.1", false)]      // not a version: never offered
    [DataRow("v2.5.0", "", false)]
    public void Only_a_higher_version_is_new(string latest, string current, bool newer) =>
        Assert.AreEqual(newer, UpdateCheck.IsNewer(latest, current));

    [TestMethod]
    public void The_check_runs_at_most_once_a_day()
    {
        var now = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
        Assert.IsTrue(UpdateCheck.IsDue(null, now));
        Assert.IsFalse(UpdateCheck.IsDue(now.AddHours(-23), now));
        Assert.IsTrue(UpdateCheck.IsDue(now.AddHours(-24), now));
        Assert.IsTrue(UpdateCheck.IsDue(now.AddDays(3), now));   // clock went back: check again
    }

    [TestMethod]
    public void A_release_reply_is_read()
    {
        const string json = """
            {"tag_name":"v2.5.0","name":"Coin Trace 2.5.0","html_url":"https://github.com/Dev-Alan-Isaac/CoinTrace/releases/tag/v2.5.0",
             "draft":false,"prerelease":false,"body":"- New thing\r\n- Fix"}
            """;
        var r = UpdateCheck.ParseLatest(json)!;
        Assert.AreEqual("2.5.0", r.Version);
        Assert.AreEqual("Coin Trace 2.5.0", r.Name);
        Assert.AreEqual("https://github.com/Dev-Alan-Isaac/CoinTrace/releases/tag/v2.5.0", r.PageUrl);
        Assert.AreEqual("- New thing\n- Fix", r.Notes);
    }

    [TestMethod]
    [DataRow("""{"tag_name":"v2.5.0","draft":true}""")]
    [DataRow("""{"tag_name":"v2.5.0","prerelease":true}""")]
    [DataRow("""{"tag_name":"nightly"}""")]
    [DataRow("""not json""")]
    [DataRow("""[]""")]
    public void Drafts_pre_releases_and_odd_replies_offer_nothing(string json) =>
        Assert.IsNull(UpdateCheck.ParseLatest(json));

    [TestMethod]
    public void Only_a_github_page_is_ever_opened()
    {
        var r = UpdateCheck.ParseLatest("""{"tag_name":"v9.0.0","html_url":"https://evil.example/download"}""")!;
        Assert.AreEqual(UpdateCheck.ReleasesPage, r.PageUrl);
        Assert.IsFalse(UpdateCheck.IsGitHubPage("http://github.com/x"));
        Assert.IsFalse(UpdateCheck.IsGitHubPage("https://github.com.evil.example/x"));
        Assert.IsTrue(UpdateCheck.IsGitHubPage("https://github.com/Dev-Alan-Isaac/CoinTrace/releases"));
    }
}
