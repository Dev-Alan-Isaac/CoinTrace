using System.IO;
using System.Text.Json;

namespace CoinTrace.WPF.Modules;

/// <summary>A price block: the first <see cref="PerMonth"/> units of a month cost <see cref="Price"/> each; 0 takes everything left.</summary>
public sealed record PriceBlock(decimal PerMonth, decimal Price);

/// <param name="Units">Used in the whole bill (kWh, m³...).</param>
/// <param name="Months">How many months the bill covers.</param>
/// <param name="Average">Average use per month used to decide about the limit (CFE takes the last 12 months); 0 = this bill's.</param>
/// <param name="Limit">Average units per month above which the subsidy is lost and every unit costs <see cref="HighPrice"/>; 0 = no limit.</param>
public sealed record BillInput(
    decimal Units, int Months, decimal Average, IReadOnlyList<PriceBlock> Blocks, decimal Limit, decimal HighPrice, decimal FixedPerMonth,
    decimal HighFixedPerMonth, decimal MinimumPerMonth, decimal SurchargePercent, decimal TaxPercent, decimal OtherFees);

public sealed record BillLine(decimal Units, decimal Price)
{
    public decimal Amount => Math.Round(Units * Price, 2, MidpointRounding.AwayFromZero);
}

/// <summary>One way of charging the bill: with the block prices, or at the high-use price.</summary>
public sealed record BillSide(IReadOnlyList<BillLine> Lines, decimal Energy, decimal Fixed, decimal Surcharge, decimal Tax, decimal Total);

/// <param name="Paid">The one that applies.</param>
/// <param name="Other">The other way, to compare (null when there is no limit).</param>
public sealed record Bill(BillSide Paid, BillSide? Other, bool OverLimit, decimal Average, decimal? LeftBeforeLimit);

/// <summary>Electricity, water or any bill charged by blocks with a subsidy limit.</summary>
public static class UtilityBill
{
    private const decimal Max = LoanStore.MaxAmount;

    private static decimal Money(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

    /// <summary>The bill, or null while what it needs is missing or wrong.</summary>
    public static Bill? Of(BillInput b)
    {
        decimal[] numbers = [b.Units, b.Average, b.Limit, b.HighPrice, b.FixedPerMonth, b.HighFixedPerMonth, b.MinimumPerMonth, b.SurchargePercent, b.TaxPercent, b.OtherFees];
        if (numbers.Any(n => n < 0 || n > Max) || b.Blocks.Any(x => x.PerMonth < 0 || x.Price < 0 || x.PerMonth > Max || x.Price > Max)
            || b.Months is < 1 or > 12 || b.Units == 0 || !b.Blocks.Any(x => x.Price > 0) || (b.Limit > 0 && b.HighPrice == 0)) return null;

        decimal billed = Math.Max(b.Units, b.MinimumPerMonth * b.Months);
        decimal average = b.Average > 0 ? b.Average : Math.Round(b.Units / b.Months, 2);

        var lines = new List<BillLine>();
        decimal left = billed;
        foreach (var block in b.Blocks.Where(x => x.Price > 0))
        {
            decimal take = block.PerMonth > 0 ? Math.Min(left, block.PerMonth * b.Months) : left;
            if (take > 0) lines.Add(new(take, block.Price));
            left -= take;
            if (left <= 0) break;
        }
        // more than all the sized blocks hold, and no block for the rest: the last price goes on
        if (left > 0) lines[^1] = lines[^1] with { Units = lines[^1].Units + left };

        BillSide Side(IReadOnlyList<BillLine> used, decimal fixedPerMonth)
        {
            decimal energy = used.Sum(l => l.Amount), fixedCharge = Money(fixedPerMonth * b.Months);
            decimal surcharge = Money((energy + fixedCharge) * b.SurchargePercent / 100);
            decimal tax = Money((energy + fixedCharge + surcharge) * b.TaxPercent / 100);
            return new(used, energy, fixedCharge, surcharge, tax, energy + fixedCharge + surcharge + tax + Money(b.OtherFees));
        }

        var normal = Side(lines, b.FixedPerMonth);
        if (b.Limit == 0) return new(normal, null, false, average, null);
        var high = Side([new(billed, b.HighPrice)], b.HighFixedPerMonth);
        bool over = average > b.Limit;
        return new(over ? high : normal, over ? normal : high, over, average, b.Limit - average);
    }
}

/// <summary>
/// The rates typed in the household calculator, per tab, in household.json so they are not typed again. Only a convenience: a file that cannot be read
/// or written is ignored, and it is not part of the backup.
/// </summary>
public sealed class HouseholdRates
{
    // made on first use only (see SafetyTests)
    private static readonly Lazy<HouseholdRates> _instance = new(() => new HouseholdRates(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CoinTrace")));

    public static HouseholdRates Instance => _instance.Value;

    private readonly string _path;
    private readonly Dictionary<string, Dictionary<string, string>> _tabs = [];

    public HouseholdRates(string dataFolder)
    {
        _path = Path.Combine(dataFolder, "household.json");
        try
        {
            if (File.Exists(_path))
                _tabs = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(File.ReadAllText(_path))?
                    .Where(t => t.Value != null).ToDictionary(t => t.Key, t => t.Value) ?? [];
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { }
    }

    public IReadOnlyDictionary<string, string>? Of(string tab) => _tabs.GetValueOrDefault(tab);

    public void Save(string tab, Dictionary<string, string> values)
    {
        _tabs[tab] = values;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(_tabs));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
