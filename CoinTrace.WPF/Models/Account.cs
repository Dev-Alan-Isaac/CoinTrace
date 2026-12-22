namespace CoinTrace.WPF.Models;

/// <summary>A place where money is, as it is stored in accounts.json. The balance is not stored: it is worked out from everything that moved money (see AccountLedger).</summary>
public sealed class Account
{
    /// <summary>The unique identifier, like "AC-0001". Made by the app and never changed afterwards.</summary>
    public string Id { get; set; } = "";

    public string Name { get; set; } = "";

    /// <summary>The <see cref="CoinTrace.WPF.Modules.AccountType.Key"/> of its type ("Bank", "Cash"... for the built-in ones).</summary>
    public string Type { get; set; } = "Bank";

    /// <summary>ISO code of the currency of this account, for example "USD".</summary>
    public string Currency { get; set; } = "";

    /// <summary>What it had when it was added. Negative for a debt, like a credit card.</summary>
    public decimal OpeningBalance { get; set; }

    public string Bank { get; set; } = "";

    /// <summary>The last four digits, or empty. A full account or card number is never stored.</summary>
    public string Last4 { get; set; } = "";

    public DateTime Created { get; set; }

    public DateTime Updated { get; set; }
}

public enum MovementKind
{
    In,
    Out,
    Transfer,
}

/// <summary>Money moved by hand on the Accounts page, as it is stored in movements.json.</summary>
public sealed class AccountMovement
{
    /// <summary>Like "MV-0001".</summary>
    public string Id { get; set; } = "";

    public MovementKind Kind { get; set; }

    /// <summary>The account the money goes into (In) or comes out of (Out, Transfer).</summary>
    public string AccountId { get; set; } = "";

    /// <summary>Only for a transfer: the account the money goes into.</summary>
    public string ToAccountId { get; set; } = "";

    public DateOnly Date { get; set; }

    public decimal Amount { get; set; }

    /// <summary>Only for a transfer: what arrives. The same as <see cref="Amount"/> unless the two accounts have different currencies.</summary>
    public decimal ToAmount { get; set; }

    public string Note { get; set; } = "";

    public DateTime Created { get; set; }

    public DateTime Updated { get; set; }
}
