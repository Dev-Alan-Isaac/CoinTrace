using System.Globalization;
using Microsoft.Data.Sqlite;

namespace CoinTrace.Core.Data;

/// <summary>
/// The app's SQLite file. Every call opens its own short connection (SQLite is a local file,
/// this keeps no handle open between actions). The schema is versioned with PRAGMA user_version:
/// add a step to <see cref="Migrations"/>, never change an old one.
/// </summary>
public sealed class Database
{
    private readonly string _connectionString;

    public string FilePath { get; }

    public Database(string filePath)
    {
        FilePath = filePath;
        var dir = Path.GetDirectoryName(Path.GetFullPath(filePath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = filePath,
            ForeignKeys = true,
            Pooling = false,   // lets the file be copied or deleted as soon as a call ends
        }.ToString();

        Migrate();
    }

    public SqliteConnection Open()
    {
        var c = new SqliteConnection(_connectionString);
        c.Open();
        return c;
    }

    private static readonly string[] Migrations =
    {
        // 1: lending + settings
        """
        CREATE TABLE borrowers (
            id          INTEGER PRIMARY KEY AUTOINCREMENT,
            name        TEXT NOT NULL,
            phone       TEXT NOT NULL DEFAULT '',
            address     TEXT NOT NULL DEFAULT '',
            notes       TEXT NOT NULL DEFAULT '',
            created_on  TEXT NOT NULL
        );
        CREATE TABLE loans (
            id               INTEGER PRIMARY KEY AUTOINCREMENT,
            borrower_id      INTEGER NOT NULL REFERENCES borrowers(id) ON DELETE RESTRICT,
            principal_cents  INTEGER NOT NULL,
            interest_percent TEXT NOT NULL,
            start_date       TEXT NOT NULL,
            first_due_date   TEXT NOT NULL,
            installments     INTEGER NOT NULL,
            frequency        TEXT NOT NULL,
            notes            TEXT NOT NULL DEFAULT ''
        );
        CREATE INDEX ix_loans_borrower ON loans(borrower_id);
        CREATE TABLE payments (
            id            INTEGER PRIMARY KEY AUTOINCREMENT,
            loan_id       INTEGER NOT NULL REFERENCES loans(id) ON DELETE CASCADE,
            date          TEXT NOT NULL,
            amount_cents  INTEGER NOT NULL,
            method        TEXT NOT NULL,
            note          TEXT NOT NULL DEFAULT ''
        );
        CREATE INDEX ix_payments_loan ON payments(loan_id);
        CREATE TABLE settings (
            key   TEXT PRIMARY KEY,
            value TEXT NOT NULL
        );
        """,
    };

    private void Migrate()
    {
        using var c = Open();
        long version;
        using (var q = c.CreateCommand())
        {
            q.CommandText = "PRAGMA user_version;";
            version = (long)q.ExecuteScalar()!;
        }

        for (long v = version; v < Migrations.Length; v++)
        {
            using var tx = c.BeginTransaction();
            using (var cmd = c.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = Migrations[v] + $"\nPRAGMA user_version = {v + 1};";
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    // ---- value helpers shared by the repositories

    internal static string Date(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    internal static DateOnly Date(string s) => DateOnly.ParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    internal static string Dec(decimal d) => d.ToString(CultureInfo.InvariantCulture);

    internal static decimal Dec(string s) => decimal.Parse(s, NumberStyles.Number, CultureInfo.InvariantCulture);
}
