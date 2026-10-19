using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using CoinTrace.WPF.Models;
using Newtonsoft.Json.Linq;

namespace CoinTrace.WPF.Services
{
    /// <summary>
    /// Saved projects for the Project Estimator. Storage: projects.json
    /// ({ "NextId": n, "Projects": [ { ..., "Lines": [ ... ] } ] }).
    /// Every change is saved at once; if saving fails, memory is put back.
    /// </summary>
    public class ProjectManager
    {
        public const string FileName = "projects.json";
        public const int MaxNameLength = 80;
        public const int MaxTextLength = 120;
        public const int MaxNotesLength = 1000;
        public const int MaxLines = 500;

        public static ProjectManager Instance { get; } = new ProjectManager(DataPaths.File(FileName));

        private readonly JsonListStore<Project> _store;

        public ProjectManager(string filePath)
        {
            _store = new JsonListStore<Project>(filePath, "Projects", FromRecord, p => p.Id, (p, id) => p.Id = id);
        }

        public ObservableCollection<Project> Projects => _store.Items;
        public void EnsureLoaded() => _store.EnsureLoaded();
        public void Reload() => _store.Load();
        public Project Find(int id) => _store.Find(id);

        /// <summary>Raised after any project or line changes (the Projects page listens).</summary>
        public event EventHandler ProjectsChanged;
        private void Changed(Project p)
        {
            p?.RaiseTotals();
            ProjectsChanged?.Invoke(this, EventArgs.Empty);
        }

        // ================================================================ read

        private static Project FromRecord(JObject r)
        {
            var p = new Project
            {
                Id = JsonDataFile.Int(r, "Id") ?? 0,
                Name = JsonDataFile.Str(r, "Name", "Title"),
                Client = JsonDataFile.Str(r, "Client", "Customer"),
                Location = JsonDataFile.Str(r, "Location", "Address", "Site"),
                Notes = JsonDataFile.Str(r, "Notes", "Note"),
                ContingencyPercent = Clamp(JsonDataFile.Dec(r, "ContingencyPercent", "Contingency"), 0m, 100m),
                TaxPercent = Clamp(JsonDataFile.Dec(r, "TaxPercent", "Tax", "Vat"), 0m, 100m),
                Delivery = Math.Max(0m, JsonDataFile.Dec(r, "Delivery", "DeliveryFee")),
                Discount = Math.Max(0m, JsonDataFile.Dec(r, "Discount")),
                CreatedAt = (JsonDataFile.Date(r, "CreatedAt", "Date") ?? DateTime.Today).Date
            };
            p.UpdatedAt = (JsonDataFile.Date(r, "UpdatedAt") ?? p.CreatedAt).Date;
            if (p.Name.Length == 0) p.Name = Loc.Get("Str_Proj_Untitled");

            if (JsonDataFile.Find(r, "Lines", "Items") is JArray lines)
            {
                foreach (var line in lines.OfType<JObject>())
                {
                    var l = new ProjectLine
                    {
                        Id = JsonDataFile.Int(line, "Id") ?? 0,
                        Category = RecordParse.Enum(JsonDataFile.Find(line, "Category", "Kind", "Type"), ProjectLineCategory.Material),
                        Description = JsonDataFile.Str(line, "Description", "Name", "Item"),
                        Quantity = Math.Max(0m, JsonDataFile.AsDecimal(JsonDataFile.Find(line, "Quantity", "Qty")) ?? 1m),
                        Unit = JsonDataFile.Str(line, "Unit"),
                        UnitCost = Math.Max(0m, JsonDataFile.Dec(line, "UnitCost", "Price", "UnitPrice")),
                        Source = JsonDataFile.Str(line, "Source")
                    };
                    if (l.Description.Length == 0) l.Description = "Item";
                    p.Lines.Add(l);
                }
            }

            // Line IDs must be unique within the project.
            var seen = new HashSet<int>();
            int next = p.Lines.Count == 0 ? 1 : Math.Max(1, p.Lines.Max(l => l.Id) + 1);
            foreach (var l in p.Lines)
                if (l.Id <= 0 || !seen.Add(l.Id)) { l.Id = next; seen.Add(next++); }
            return p;
        }

        private static decimal Clamp(decimal v, decimal min, decimal max) => Math.Max(min, Math.Min(max, v));

        // ================================================================ projects

        public string ValidateProject(Project p)
        {
            if (p == null) return Loc.Get("Str_ProjVal_NothingToSave");
            var name = (p.Name ?? string.Empty).Trim();
            if (name.Length == 0) return Loc.Get("Str_ProjVal_NameRequired");
            if (name.Length > MaxNameLength) return Loc.Format("Str_ProjVal_NameTooLong", MaxNameLength);
            if ((p.Client ?? string.Empty).Trim().Length > MaxTextLength) return Loc.Format("Str_ProjVal_ClientTooLong", MaxTextLength);
            if ((p.Location ?? string.Empty).Trim().Length > MaxTextLength) return Loc.Format("Str_ProjVal_LocationTooLong", MaxTextLength);
            if ((p.Notes ?? string.Empty).Trim().Length > MaxNotesLength) return Loc.Format("Str_ProjVal_NotesTooLong", MaxNotesLength);
            if (p.ContingencyPercent < 0m || p.ContingencyPercent > 100m) return Loc.Get("Str_ProjVal_ContingencyRange");
            if (p.TaxPercent < 0m || p.TaxPercent > 100m) return Loc.Get("Str_ProjVal_TaxRange");
            if (p.Delivery < 0m) return Loc.Get("Str_ProjVal_DeliveryNegative");
            if (p.Discount < 0m) return Loc.Get("Str_ProjVal_DiscountNegative");
            return null;
        }

        private static Project Normalize(Project p) => new Project
        {
            Name = (p.Name ?? string.Empty).Trim(),
            Client = (p.Client ?? string.Empty).Trim(),
            Location = (p.Location ?? string.Empty).Trim(),
            Notes = (p.Notes ?? string.Empty).Trim(),
            ContingencyPercent = Math.Round(p.ContingencyPercent, 2),
            TaxPercent = Math.Round(p.TaxPercent, 2),
            Delivery = Math.Round(p.Delivery, 2),
            Discount = Math.Round(p.Discount, 2)
        };

        public Project AddProject(Project details)
        {
            var error = ValidateProject(details);
            if (error != null) throw new ArgumentException(error);
            var project = new Project { CreatedAt = DateTime.Today, UpdatedAt = DateTime.Today };
            project.CopyDetailsFrom(Normalize(details));
            _store.Add(project);
            Changed(project);
            return project;
        }

        public void UpdateProject(Project target, Project details)
        {
            if (target == null || !Projects.Contains(target)) throw new InvalidOperationException("That project no longer exists.");
            var error = ValidateProject(details);
            if (error != null) throw new ArgumentException(error);
            var backup = target.CloneDetails();
            var normalized = Normalize(details);
            _store.Commit(() => { target.CopyDetailsFrom(normalized); target.UpdatedAt = DateTime.Today; },
                          () => { target.CopyDetailsFrom(backup); target.UpdatedAt = backup.UpdatedAt; });
            Changed(target);
        }

        /// <summary>A copy with all its lines, named "... (copy)".</summary>
        public Project Duplicate(Project source)
        {
            if (source == null || !Projects.Contains(source)) throw new InvalidOperationException("That project no longer exists.");
            var copy = new Project { CreatedAt = DateTime.Today, UpdatedAt = DateTime.Today };
            copy.CopyDetailsFrom(source);
            var name = source.Name + " " + Loc.Get("Str_Proj_CopySuffix");
            copy.Name = name.Length > MaxNameLength ? name.Substring(0, MaxNameLength) : name;
            copy.Lines = source.Lines.Select(l => l.Clone()).ToList();
            _store.Add(copy);
            Changed(copy);
            return copy;
        }

        public void DeleteProject(Project project)
        {
            if (project == null) return;
            _store.Remove(project);
            ProjectsChanged?.Invoke(this, EventArgs.Empty);
        }

        // ================================================================ lines

        public string ValidateLine(ProjectLine l)
        {
            if (l == null) return Loc.Get("Str_ProjVal_NothingToSave");
            var d = (l.Description ?? string.Empty).Trim();
            if (d.Length == 0) return Loc.Get("Str_ProjVal_DescRequired");
            if (d.Length > MaxTextLength) return Loc.Format("Str_ProjVal_DescTooLong", MaxTextLength);
            if ((l.Unit ?? string.Empty).Trim().Length > 20) return Loc.Get("Str_ProjVal_UnitTooLong");
            if (l.Quantity < 0m) return Loc.Get("Str_ProjVal_QtyNegative");
            if (l.UnitCost < 0m) return Loc.Get("Str_ProjVal_CostNegative");
            if (l.Quantity > 1_000_000_000m || l.UnitCost > 1_000_000_000_000m) return Loc.Get("Str_ProjVal_TooBig");
            return null;
        }

        private static ProjectLine NormalizeLine(ProjectLine l) => new ProjectLine
        {
            Category = l.Category,
            Description = (l.Description ?? string.Empty).Trim(),
            Quantity = Math.Round(l.Quantity, 3),
            Unit = (l.Unit ?? string.Empty).Trim(),
            UnitCost = Math.Round(l.UnitCost, 2),
            Source = (l.Source ?? string.Empty).Trim()
        };

        /// <summary>Adds lines (e.g. from a calculator result) and saves once.</summary>
        public IReadOnlyList<ProjectLine> AddLines(Project project, IEnumerable<ProjectLine> lines)
        {
            if (project == null || !Projects.Contains(project)) throw new InvalidOperationException("That project no longer exists.");
            var list = (lines ?? Enumerable.Empty<ProjectLine>()).ToList();
            if (list.Count == 0) return list;
            foreach (var l in list)
            {
                var error = ValidateLine(l);
                if (error != null) throw new ArgumentException(error);
            }
            if (project.Lines.Count + list.Count > MaxLines) throw new ArgumentException($"A project can have at most {MaxLines} lines.");

            int next = project.Lines.Count == 0 ? 1 : project.Lines.Max(l => l.Id) + 1;
            var added = list.Select(l => { var n = NormalizeLine(l); n.Id = next++; return n; }).ToList();
            var updated = project.UpdatedAt;
            _store.Commit(() => { project.Lines.AddRange(added); project.UpdatedAt = DateTime.Today; },
                          () => { foreach (var a in added) project.Lines.Remove(a); project.UpdatedAt = updated; });
            Changed(project);
            return added;
        }

        public ProjectLine AddLine(Project project, ProjectLine line) => AddLines(project, new[] { line }).FirstOrDefault();

        public void UpdateLine(Project project, ProjectLine target, ProjectLine details)
        {
            if (project == null || target == null || !project.Lines.Contains(target)) throw new InvalidOperationException("That line no longer exists.");
            var error = ValidateLine(details);
            if (error != null) throw new ArgumentException(error);
            var backup = target.Clone();
            var normalized = NormalizeLine(details);
            var updated = project.UpdatedAt;
            _store.Commit(() => { target.CopyDetailsFrom(normalized); project.UpdatedAt = DateTime.Today; },
                          () => { target.CopyDetailsFrom(backup); project.UpdatedAt = updated; });
            Changed(project);
        }

        public void RemoveLines(Project project, IEnumerable<ProjectLine> lines)
        {
            if (project == null) return;
            var remove = (lines ?? Enumerable.Empty<ProjectLine>()).Where(project.Lines.Contains).Distinct().ToList();
            if (remove.Count == 0) return;
            var before = project.Lines.ToList();
            var updated = project.UpdatedAt;
            _store.Commit(() => { project.Lines.RemoveAll(remove.Contains); project.UpdatedAt = DateTime.Today; },
                          () => { project.Lines.Clear(); project.Lines.AddRange(before); project.UpdatedAt = updated; });
            Changed(project);
        }

        /// <summary>Calculator suggestions -> project lines (Source = calculator name).</summary>
        public static List<ProjectLine> FromSuggestions(IEnumerable<ProjectLineSuggestion> suggestions, string source)
            => (suggestions ?? Enumerable.Empty<ProjectLineSuggestion>())
                .Where(s => s != null && !string.IsNullOrWhiteSpace(s.Description))
                .Select(s => new ProjectLine
                {
                    Category = s.Category,
                    Description = s.Description.Length > MaxTextLength ? s.Description.Substring(0, MaxTextLength) : s.Description,
                    Quantity = Math.Max(0m, Math.Round((decimal)s.Quantity, 3)),
                    Unit = s.Unit ?? string.Empty,
                    UnitCost = Math.Max(0m, s.UnitCost),
                    Source = source ?? string.Empty
                }).ToList();
    }

    /// <summary>Builds the estimate / quotation PDF (and CSV) for a project.</summary>
    public static class ProjectQuote
    {
        public static ExportDocument Build(Project p, bool quotation = false, int validDays = 30)
        {
            if (p == null) throw new ArgumentNullException(nameof(p));
            string kind = Loc.Get(quotation ? "Str_ProjQuote_Quotation" : "Str_ProjQuote_Estimate");
            var doc = new ExportDocument
            {
                Title = $"{kind}: {p.Name}",
                Subtitle = Loc.Format("Str_ProjQuote_KindNo", kind, p.DisplayId, Fmt.Date(DateTime.Today)),
                Portrait = true,
                FileName = $"{kind}-{p.DisplayId}-{ExportDocument.SafeName(p.Name)}"
            };

            var info = doc.AddSection(Loc.Get("Str_ProjQuote_Details"));
            info.AddFact(Loc.Get("Str_Proj_Project"), p.Name);
            if (p.Client.Length > 0) info.AddFact(quotation ? Loc.Get("Str_ProjQuote_PreparedFor") : Loc.Get("Str_Proj_Client"), p.Client);
            if (p.Location.Length > 0) info.AddFact(Loc.Get("Str_Proj_Location"), p.Location);
            info.AddFact(Loc.Get("Str_ProjQuote_Date"), Fmt.Date(DateTime.Today));
            if (quotation) info.AddFact(Loc.Get("Str_ProjQuote_ValidUntil"), Fmt.Date(DateTime.Today.AddDays(validDays)));

            foreach (var cat in ProjectLineCategories.All)
            {
                var lines = p.Lines.Where(l => l.Category == cat.Category).ToList();
                if (lines.Count == 0) continue;
                var s = doc.AddSection(cat.Label);
                s.AddColumn(Loc.Get("Str_Proj_Item"), ExportKind.Text, 3).AddColumn(Loc.Get("Str_Proj_Qty"), ExportKind.Number, 0.8).AddColumn(Loc.Get("Str_Proj_Unit"), ExportKind.Text, 0.8)
                 .AddColumn(Loc.Get("Str_Proj_UnitCost"), ExportKind.Money, 1.2).AddColumn(Loc.Get("Str_Proj_Amount"), ExportKind.Money, 1.3);
                foreach (var l in lines)
                    s.AddRow(l.Description, l.Quantity, l.Unit, l.UnitCost, l.Total);
                s.Totals = new object[] { Loc.Format("Str_ProjQuote_CatTotal", cat.Label), null, null, null, lines.Sum(l => l.Total) };
            }

            if (p.Lines.Count == 0)
                doc.AddSection(Loc.Get("Str_ProjQuote_Items")).AddText(Loc.Get("Str_ProjQuote_NoItems"));

            var sum = doc.AddSection(Loc.Get("Str_ProjQuote_Summary"));
            foreach (var cat in ProjectLineCategories.All)
            {
                var t = p.TotalFor(cat.Category);
                if (t != 0m) sum.AddFact(cat.Label, t.ToMoney());
            }
            sum.AddFact(Loc.Get("Str_Proj_Subtotal"), p.Subtotal.ToMoney());
            if (p.Delivery != 0m) sum.AddFact(Loc.Get("Str_Proj_Delivery"), p.Delivery.ToMoney());
            if (p.ContingencyPercent != 0m) sum.AddFact($"{Loc.Get("Str_Proj_Contingency")} ({Pct(p.ContingencyPercent)})", p.Contingency.ToMoney());
            if (p.Discount != 0m) sum.AddFact(Loc.Get("Str_Proj_Discount"), (-p.Discount).ToMoney());
            if (p.TaxPercent != 0m) sum.AddFact($"{Loc.Get("Str_Proj_Tax")} ({Pct(p.TaxPercent)})", p.Tax.ToMoney());
            sum.AddFact(Loc.Get(quotation ? "Str_ProjQuote_TotalAmount" : "Str_ProjQuote_EstimatedTotal"), p.GrandTotal.ToMoney());

            var notes = doc.AddSection(Loc.Get("Str_ProjQuote_Notes"));
            if (p.Notes.Length > 0) notes.AddText(p.Notes);
            notes.AddText(quotation
                ? Loc.Format("Str_ProjQuote_QuoteNote", validDays)
                : Loc.Get("Str_ProjQuote_EstimateNote"));
            return doc;
        }

        private static string Pct(decimal v) => v.ToString("0.##", CultureInfo.CurrentCulture) + "%";
    }
}
