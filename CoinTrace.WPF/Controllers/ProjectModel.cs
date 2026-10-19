using System;
using System.Collections.Generic;
using System.Linq;
using CoinTrace.WPF.Services;
using Newtonsoft.Json;

namespace CoinTrace.WPF.Models
{
    // =====================================================================
    //  Project estimator
    //
    //  A project (e.g. "Kitchen floor retiling") is a list of lines - materials,
    //  labor, equipment, other - usually added from the calculators, plus the
    //  extras a quotation needs: delivery, contingency, discount and tax.
    //
    //    Subtotal     = sum of the lines
    //    Contingency  = Subtotal x Contingency %          (a buffer for surprises)
    //    Before tax   = Subtotal + Delivery + Contingency - Discount
    //    Tax          = Before tax x Tax %
    //    Total        = Before tax + Tax
    //
    //  Storage: projects.json (lines are stored inside their project).
    // =====================================================================

    public static class ProjectLineCategories
    {
        public sealed class Info
        {
            public ProjectLineCategory Category { get; }
            /// <summary>The name in the current language (Str_Proj_Cat_*).</summary>
            public string Label => Loc.Get("Str_Proj_Cat_" + Category);
            public string Icon { get; }
            public string Color { get; }

            public Info(ProjectLineCategory category, string label, string icon, string color)
            {
                Category = category;
                Icon = icon;
                Color = color;
            }
        }

        public static IReadOnlyList<Info> All { get; } = new List<Info>
        {
            new Info(ProjectLineCategory.Material, "Materials", "PackageVariantClosed", "#3987E5"),
            new Info(ProjectLineCategory.Labor, "Labor", "AccountHardHat", "#D95926"),
            new Info(ProjectLineCategory.Equipment, "Equipment", "Tools", "#8B5CF6"),
            new Info(ProjectLineCategory.Other, "Other", "DotsHorizontalCircleOutline", "#64748B")
        };

        public static Info For(ProjectLineCategory c) => All.FirstOrDefault(i => i.Category == c) ?? All[All.Count - 1];
    }

    public class ProjectLine : ObservableObject
    {
        private int _id;
        private ProjectLineCategory _category = ProjectLineCategory.Material;
        private string _description = string.Empty;
        private decimal _quantity = 1m;
        private string _unit = string.Empty;
        private decimal _unitCost;
        private string _source = string.Empty;

        /// <summary>Unique within its project.</summary>
        public int Id { get => _id; set => Set(ref _id, value); }

        public ProjectLineCategory Category
        {
            get => _category;
            set
            {
                if (Set(ref _category, value))
                {
                    OnPropertyChanged(nameof(CategoryLabel));
                    OnPropertyChanged(nameof(CategoryIcon));
                    OnPropertyChanged(nameof(CategoryColor));
                }
            }
        }

        public string Description { get => _description; set => Set(ref _description, value ?? string.Empty); }

        public decimal Quantity
        {
            get => _quantity;
            set { if (Set(ref _quantity, value)) { OnPropertyChanged(nameof(Total)); OnPropertyChanged(nameof(QuantityText)); } }
        }

        /// <summary>"box", "bag", "m³", "man-day", "lot"...</summary>
        public string Unit { get => _unit; set { if (Set(ref _unit, value ?? string.Empty)) OnPropertyChanged(nameof(QuantityText)); } }

        public decimal UnitCost
        {
            get => _unitCost;
            set { if (Set(ref _unitCost, value)) { OnPropertyChanged(nameof(Total)); OnPropertyChanged(nameof(QuantityText)); } }
        }

        /// <summary>The calculator it came from ("Floor Tile"), or empty if typed in.</summary>
        public string Source { get => _source; set => Set(ref _source, value ?? string.Empty); }

        [JsonIgnore] public decimal Total => Math.Round(Quantity * UnitCost, 2);
        /// <summary>"23 box @ ₱1,200.00"</summary>
        [JsonIgnore] public string QuantityText => $"{Quantity:#,##0.###} {Unit} @ {Fmt.Money(UnitCost)}".Replace("  ", " ");
        [JsonIgnore] public string CategoryLabel => ProjectLineCategories.For(Category).Label;
        [JsonIgnore] public string CategoryIcon => ProjectLineCategories.For(Category).Icon;
        [JsonIgnore] public string CategoryColor => ProjectLineCategories.For(Category).Color;

        public ProjectLine Clone() => new ProjectLine
        {
            Id = Id, Category = Category, Description = Description, Quantity = Quantity, Unit = Unit, UnitCost = UnitCost, Source = Source
        };

        public void CopyDetailsFrom(ProjectLine other)
        {
            Category = other.Category;
            Description = other.Description;
            Quantity = other.Quantity;
            Unit = other.Unit;
            UnitCost = other.UnitCost;
            Source = other.Source;
        }
    }

    public class Project : ObservableObject
    {
        private int _id;
        private string _name = string.Empty;
        private string _client = string.Empty;
        private string _location = string.Empty;
        private string _notes = string.Empty;
        private decimal _contingencyPercent;
        private decimal _taxPercent;
        private decimal _delivery;
        private decimal _discount;
        private DateTime _createdAt = DateTime.Today;
        private DateTime _updatedAt = DateTime.Today;

        public int Id
        {
            get => _id;
            set { if (Set(ref _id, value)) OnPropertyChanged(nameof(DisplayId)); }
        }

        public string Name { get => _name; set => Set(ref _name, value ?? string.Empty); }
        /// <summary>Who the estimate is for (optional).</summary>
        public string Client { get => _client; set => Set(ref _client, value ?? string.Empty); }
        public string Location { get => _location; set => Set(ref _location, value ?? string.Empty); }
        public string Notes { get => _notes; set => Set(ref _notes, value ?? string.Empty); }

        public decimal ContingencyPercent { get => _contingencyPercent; set { if (Set(ref _contingencyPercent, value)) RaiseTotals(); } }
        public decimal TaxPercent { get => _taxPercent; set { if (Set(ref _taxPercent, value)) RaiseTotals(); } }
        public decimal Delivery { get => _delivery; set { if (Set(ref _delivery, value)) RaiseTotals(); } }
        public decimal Discount { get => _discount; set { if (Set(ref _discount, value)) RaiseTotals(); } }

        public DateTime CreatedAt { get => _createdAt; set => Set(ref _createdAt, value); }
        public DateTime UpdatedAt { get => _updatedAt; set => Set(ref _updatedAt, value); }

        public List<ProjectLine> Lines { get; set; } = new List<ProjectLine>();

        [JsonIgnore] public string DisplayId => $"P-{Id:D4}";
        [JsonIgnore] public int LineCount => Lines.Count;

        public decimal TotalFor(ProjectLineCategory c) => Lines.Where(l => l.Category == c).Sum(l => l.Total);

        [JsonIgnore] public decimal Materials => TotalFor(ProjectLineCategory.Material);
        [JsonIgnore] public decimal Labor => TotalFor(ProjectLineCategory.Labor);
        [JsonIgnore] public decimal Equipment => TotalFor(ProjectLineCategory.Equipment);
        [JsonIgnore] public decimal Other => TotalFor(ProjectLineCategory.Other);
        [JsonIgnore] public decimal Subtotal => Lines.Sum(l => l.Total);
        [JsonIgnore] public decimal Contingency => Math.Round(Subtotal * ContingencyPercent / 100m, 2);
        [JsonIgnore] public decimal BeforeTax => Subtotal + Delivery + Contingency - Discount;
        [JsonIgnore] public decimal Tax => Math.Round(Math.Max(0m, BeforeTax) * TaxPercent / 100m, 2);
        [JsonIgnore] public decimal GrandTotal => BeforeTax + Tax;

        /// <summary>Call after the lines change so bound totals update.</summary>
        public void RaiseTotals()
        {
            foreach (var name in new[] { nameof(LineCount), nameof(Materials), nameof(Labor), nameof(Equipment), nameof(Other),
                                         nameof(Subtotal), nameof(Contingency), nameof(BeforeTax), nameof(Tax), nameof(GrandTotal) })
                OnPropertyChanged(name);
        }

        /// <summary>The details (not the lines, id or dates).</summary>
        public void CopyDetailsFrom(Project other)
        {
            Name = other.Name;
            Client = other.Client;
            Location = other.Location;
            Notes = other.Notes;
            ContingencyPercent = other.ContingencyPercent;
            TaxPercent = other.TaxPercent;
            Delivery = other.Delivery;
            Discount = other.Discount;
        }

        public Project CloneDetails() => new Project
        {
            Id = Id, Name = Name, Client = Client, Location = Location, Notes = Notes,
            ContingencyPercent = ContingencyPercent, TaxPercent = TaxPercent, Delivery = Delivery, Discount = Discount,
            CreatedAt = CreatedAt, UpdatedAt = UpdatedAt
        };
    }
}
