using CoinTrace.Core.Lending;
using Microsoft.Data.Sqlite;

namespace CoinTrace.Core.Data;

/// <summary>Reads and writes borrowers, loans and payments. No rules here: <see cref="LendingService"/> checks first.</summary>
public sealed class LendingStore
{
    private readonly Database _db;

    public LendingStore(Database db) => _db = db;

    // ================================================================ borrowers

    public List<Borrower> Borrowers()
    {
        using var c = _db.Open();
        using var q = c.CreateCommand();
        q.CommandText = "SELECT id, name, phone, address, notes, created_on FROM borrowers ORDER BY name COLLATE NOCASE;";
        using var r = q.ExecuteReader();
        var list = new List<Borrower>();
        while (r.Read())
            list.Add(new Borrower
            {
                Id = r.GetInt64(0),
                Name = r.GetString(1),
                Phone = r.GetString(2),
                Address = r.GetString(3),
                Notes = r.GetString(4),
                CreatedOn = Database.Date(r.GetString(5)),
            });
        return list;
    }

    public long Insert(Borrower b)
    {
        using var c = _db.Open();
        using var q = c.CreateCommand();
        q.CommandText = """
            INSERT INTO borrowers (name, phone, address, notes, created_on) VALUES ($n, $p, $a, $o, $c);
            SELECT last_insert_rowid();
            """;
        AddBorrower(q, b);
        q.Parameters.AddWithValue("$c", Database.Date(b.CreatedOn));
        return (long)q.ExecuteScalar()!;
    }

    public bool Update(Borrower b)
    {
        using var c = _db.Open();
        using var q = c.CreateCommand();
        q.CommandText = "UPDATE borrowers SET name = $n, phone = $p, address = $a, notes = $o WHERE id = $id;";
        AddBorrower(q, b);
        q.Parameters.AddWithValue("$id", b.Id);
        return q.ExecuteNonQuery() == 1;
    }

    public bool DeleteBorrower(long id) => Execute("DELETE FROM borrowers WHERE id = $id;", id) == 1;

    private static void AddBorrower(SqliteCommand q, Borrower b)
    {
        q.Parameters.AddWithValue("$n", b.Name);
        q.Parameters.AddWithValue("$p", b.Phone);
        q.Parameters.AddWithValue("$a", b.Address);
        q.Parameters.AddWithValue("$o", b.Notes);
    }

    // ================================================================ loans

    public List<Loan> Loans()
    {
        using var c = _db.Open();
        using var q = c.CreateCommand();
        q.CommandText = """
            SELECT id, borrower_id, principal_cents, interest_percent, start_date, first_due_date, installments, frequency, notes
            FROM loans ORDER BY start_date DESC, id DESC;
            """;
        using var r = q.ExecuteReader();
        var list = new List<Loan>();
        while (r.Read())
            list.Add(new Loan
            {
                Id = r.GetInt64(0),
                BorrowerId = r.GetInt64(1),
                Principal = Money.FromCents(r.GetInt64(2)),
                InterestPercent = Database.Dec(r.GetString(3)),
                StartDate = Database.Date(r.GetString(4)),
                FirstDueDate = Database.Date(r.GetString(5)),
                Installments = r.GetInt32(6),
                Frequency = Enum.TryParse<PaymentFrequency>(r.GetString(7), out var f) ? f : PaymentFrequency.Once,
                Notes = r.GetString(8),
            });
        return list;
    }

    public long Insert(Loan l)
    {
        using var c = _db.Open();
        using var q = c.CreateCommand();
        q.CommandText = """
            INSERT INTO loans (borrower_id, principal_cents, interest_percent, start_date, first_due_date, installments, frequency, notes)
            VALUES ($b, $p, $i, $s, $f, $n, $q, $o);
            SELECT last_insert_rowid();
            """;
        AddLoan(q, l);
        return (long)q.ExecuteScalar()!;
    }

    public bool Update(Loan l)
    {
        using var c = _db.Open();
        using var q = c.CreateCommand();
        q.CommandText = """
            UPDATE loans SET borrower_id = $b, principal_cents = $p, interest_percent = $i, start_date = $s,
                first_due_date = $f, installments = $n, frequency = $q, notes = $o
            WHERE id = $id;
            """;
        AddLoan(q, l);
        q.Parameters.AddWithValue("$id", l.Id);
        return q.ExecuteNonQuery() == 1;
    }

    /// <summary>Deletes the loan; its payments go with it (ON DELETE CASCADE).</summary>
    public bool DeleteLoan(long id) => Execute("DELETE FROM loans WHERE id = $id;", id) == 1;

    private static void AddLoan(SqliteCommand q, Loan l)
    {
        q.Parameters.AddWithValue("$b", l.BorrowerId);
        q.Parameters.AddWithValue("$p", Money.ToCents(l.Principal));
        q.Parameters.AddWithValue("$i", Database.Dec(l.InterestPercent));
        q.Parameters.AddWithValue("$s", Database.Date(l.StartDate));
        q.Parameters.AddWithValue("$f", Database.Date(l.FirstDueDate));
        q.Parameters.AddWithValue("$n", l.Installments);
        q.Parameters.AddWithValue("$q", l.Frequency.ToString());
        q.Parameters.AddWithValue("$o", l.Notes);
    }

    // ================================================================ payments

    public List<Payment> Payments()
    {
        using var c = _db.Open();
        using var q = c.CreateCommand();
        q.CommandText = "SELECT id, loan_id, date, amount_cents, method, note FROM payments ORDER BY date, id;";
        using var r = q.ExecuteReader();
        var list = new List<Payment>();
        while (r.Read())
            list.Add(new Payment
            {
                Id = r.GetInt64(0),
                LoanId = r.GetInt64(1),
                Date = Database.Date(r.GetString(2)),
                Amount = Money.FromCents(r.GetInt64(3)),
                Method = Enum.TryParse<PaymentMethod>(r.GetString(4), out var m) ? m : PaymentMethod.Cash,
                Note = r.GetString(5),
            });
        return list;
    }

    public long Insert(Payment p)
    {
        using var c = _db.Open();
        using var q = c.CreateCommand();
        q.CommandText = """
            INSERT INTO payments (loan_id, date, amount_cents, method, note) VALUES ($l, $d, $a, $m, $n);
            SELECT last_insert_rowid();
            """;
        q.Parameters.AddWithValue("$l", p.LoanId);
        q.Parameters.AddWithValue("$d", Database.Date(p.Date));
        q.Parameters.AddWithValue("$a", Money.ToCents(p.Amount));
        q.Parameters.AddWithValue("$m", p.Method.ToString());
        q.Parameters.AddWithValue("$n", p.Note);
        return (long)q.ExecuteScalar()!;
    }

    public bool DeletePayment(long id) => Execute("DELETE FROM payments WHERE id = $id;", id) == 1;

    private int Execute(string sql, long id)
    {
        using var c = _db.Open();
        using var q = c.CreateCommand();
        q.CommandText = sql;
        q.Parameters.AddWithValue("$id", id);
        return q.ExecuteNonQuery();
    }
}

/// <summary>Key/value settings (theme, language, currency) in the same database.</summary>
public sealed class SettingsStore
{
    private readonly Database _db;

    public SettingsStore(Database db) => _db = db;

    public string Get(string key, string fallback)
    {
        using var c = _db.Open();
        using var q = c.CreateCommand();
        q.CommandText = "SELECT value FROM settings WHERE key = $k;";
        q.Parameters.AddWithValue("$k", key);
        return q.ExecuteScalar() as string ?? fallback;
    }

    public void Set(string key, string value)
    {
        using var c = _db.Open();
        using var q = c.CreateCommand();
        q.CommandText = "INSERT INTO settings (key, value) VALUES ($k, $v) ON CONFLICT(key) DO UPDATE SET value = excluded.value;";
        q.Parameters.AddWithValue("$k", key);
        q.Parameters.AddWithValue("$v", value);
        q.ExecuteNonQuery();
    }
}
