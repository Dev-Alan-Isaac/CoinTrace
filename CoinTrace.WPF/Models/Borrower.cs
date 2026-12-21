namespace CoinTrace.WPF.Models;

/// <summary>Where a borrower stands with you. Chosen by you; Blocked means "do not lend again".</summary>
public enum BorrowerStatus
{
    Active,
    Inactive,
    Blocked,
}

/// <summary>
/// A person who borrows from you, as it is stored in borrowers.json.
/// The loans, the balance and the records of a borrower are not kept here: they are worked out from the loans and payments (see <see cref="BorrowerStats"/>).
/// </summary>
public sealed class Borrower
{
    /// <summary>The unique identifier, like "BR-0001". Made by the app when the borrower is created (one more than the highest number in use) and never changed afterwards.</summary>
    public string Id { get; set; } = "";

    public string Name { get; set; } = "";

    public BorrowerStatus Status { get; set; } = BorrowerStatus.Active;

    public string Notes { get; set; } = "";

    public DateTime Created { get; set; }

    public DateTime Updated { get; set; }
}

/// <summary>What the loans say about one borrower: how many loans, what is still owed, and how many records (payments) there are.</summary>
public readonly record struct BorrowerStats(int Loans, decimal Balance, int Records);
