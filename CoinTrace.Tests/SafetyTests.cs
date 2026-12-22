using System.Reflection;
using System.Runtime.CompilerServices;

namespace CoinTrace.Tests;

[TestClass]
public class SafetyTests : SandboxTest
{
    /// <summary>An <c>.Instance</c> would read, and could rename, the real data files.</summary>
    [TestMethod]
    public void NoTestUsesTheAppsRealStores()
    {
        string folder = Path.GetDirectoryName(Here())!;
        var forbidden = new System.Text.RegularExpressions.Regex(@"(Store|Service|Lock)\.Instance\b");
        foreach (string file in Directory.GetFiles(folder, "*.cs"))
            Assert.IsFalse(forbidden.IsMatch(File.ReadAllText(file)), $"{Path.GetFileName(file)} uses a real store");
    }

    /// <summary>Using the stores on a folder (the sandbox has just made all of them) must not have created any of the app's own.</summary>
    [TestMethod]
    public void TheAppsOwnStoresAreNeverCreated()
    {
        S.Account();
        S.Loan(S.Borrower().Id);
        S.Backups.CreateBackup();
        foreach (var type in typeof(LoanStore).Assembly.GetTypes().Where(t => t.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static) != null))
        {
            var field = type.GetField("_instance", BindingFlags.NonPublic | BindingFlags.Static);
            if (type.Namespace != "CoinTrace.WPF.Modules") continue;
            Assert.IsNotNull(field, $"{type.Name}.Instance must be made on first use");
            object? value = field.GetValue(null);
            bool made = value != null && (value.GetType().GetProperty("IsValueCreated")?.GetValue(value) as bool? ?? true);
            Assert.IsFalse(made, $"{type.Name} loaded the real data");
        }
    }

    private static string Here([CallerFilePath] string path = "") => path;
}
