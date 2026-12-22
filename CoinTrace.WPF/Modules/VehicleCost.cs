namespace CoinTrace.WPF.Modules;

/// <summary>The maths of the vehicle calculator, in kilometres and litres. Each method returns null while what it needs is missing or wrong.</summary>
public static class VehicleCost
{
    private const decimal Max = LoanStore.MaxAmount;

    private static bool Ok(params decimal[] values) => values.All(v => v >= 0 && v <= Max);

    private static decimal Money(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

    public sealed record Trip(decimal Distance, decimal Litres, decimal Fuel, decimal Tolls, decimal Other, decimal Total, decimal PerPerson, decimal PerKm);

    /// <param name="distance">One way, in km.</param>
    /// <param name="kmPerLitre">The car's mileage.</param>
    /// <param name="tolls">For one way; doubled on a round trip.</param>
    public static Trip? ForTrip(decimal distance, bool roundTrip, decimal kmPerLitre, decimal pricePerLitre, decimal tolls, decimal other, int people)
    {
        if (!Ok(distance, kmPerLitre, pricePerLitre, tolls, other) || distance == 0 || kmPerLitre == 0 || people < 1) return null;
        int ways = roundTrip ? 2 : 1;
        decimal km = distance * ways, litres = km / kmPerLitre, fuel = Money(litres * pricePerLitre), road = Money(tolls * ways);
        decimal total = fuel + road + Money(other);
        return new(km, Math.Round(litres, 2), fuel, road, Money(other), total, Money(total / people), Money(total / km));
    }

    public sealed record Mileage(decimal KmPerLitre, decimal LitresPer100, decimal Paid, decimal PerKm, decimal? PerMonth);

    /// <summary>The real mileage from a fill-up: the km driven since the last full tank and the litres it took to fill it again.</summary>
    public static Mileage? ForFuel(decimal kmDriven, decimal litres, decimal pricePerLitre, decimal kmPerMonth)
    {
        if (!Ok(kmDriven, litres, pricePerLitre, kmPerMonth) || kmDriven == 0 || litres == 0) return null;
        decimal perKm = litres * pricePerLitre / kmDriven;
        return new(Math.Round(kmDriven / litres, 2), Math.Round(litres * 100 / kmDriven, 2), Money(litres * pricePerLitre), Money(perKm),
            kmPerMonth > 0 ? Money(perKm * kmPerMonth) : null);
    }

    /// <summary>One thing the car costs in a year.</summary>
    public sealed record Cost(string NameKey, decimal PerYear);

    public sealed record Ownership(IReadOnlyList<Cost> Costs, decimal PerYear, decimal PerMonth, decimal? PerKm);

    /// <param name="value">What the car is worth now, and <paramref name="laterValue"/> what it should be worth in <paramref name="years"/> years
    /// (the difference is the value it loses).</param>
    public static Ownership? ForOwnership(decimal loanPerMonth, decimal insurancePerYear, decimal taxesPerYear, decimal maintenancePerYear,
        decimal tyresPerYear, decimal parkingPerMonth, decimal kmPerYear, decimal kmPerLitre, decimal pricePerLitre, decimal value, decimal laterValue, int years)
    {
        if (!Ok(loanPerMonth, insurancePerYear, taxesPerYear, maintenancePerYear, tyresPerYear, parkingPerMonth, kmPerYear, kmPerLitre, pricePerLitre, value, laterValue))
            return null;
        decimal fuel = kmPerLitre > 0 ? kmPerYear / kmPerLitre * pricePerLitre : 0;
        // without a later value or the years there is nothing to say about the value lost
        decimal lost = years > 0 && laterValue > 0 && value > laterValue ? (value - laterValue) / years : 0;
        var costs = new List<Cost>
        {
            new("Str_Veh_Loan", loanPerMonth * 12), new("Str_Veh_FuelCost", fuel), new("Str_Veh_Insurance", insurancePerYear),
            new("Str_Veh_Taxes", taxesPerYear), new("Str_Veh_Maintenance", maintenancePerYear), new("Str_Veh_Tyres", tyresPerYear),
            new("Str_Veh_Parking", parkingPerMonth * 12), new("Str_Veh_ValueLost", lost),
        }.Where(c => c.PerYear > 0).Select(c => c with { PerYear = Money(c.PerYear) }).OrderByDescending(c => c.PerYear).ToList();
        if (costs.Count == 0) return null;
        decimal year = costs.Sum(c => c.PerYear);
        return new(costs, year, Money(year / 12), kmPerYear > 0 ? Money(year / kmPerYear) : null);
    }
}
