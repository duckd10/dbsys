using System.ComponentModel.DataAnnotations;
using EquipmentBorrowing.Data;
using EquipmentBorrowing.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace EquipmentBorrowing.Pages
{
    public class EquipmentInput
    {
        [Required, StringLength(30)]
        public string AssetTag { get; set; } = "";

        [Required, StringLength(120)]
        public string Name { get; set; } = "";

        [Required, StringLength(60)]
        public string Category { get; set; } = "";

        [StringLength(100)]
        public string Location { get; set; } = "";
    }

    public class EquipmentEditInput : EquipmentInput
    {
        [Required]
        public int Id { get; set; }

        [Required, StringLength(40)]
        public string Condition { get; set; } = "Good";

        [Required]
        public EquipmentStatus Status { get; set; } = EquipmentStatus.Available;
    }

    [Authorize(Policy = "DeskStaff")]
    public class IndexModel(ApplicationDbContext db) : PageModel
    {
        public List<Equipment> Equipment { get; private set; } = [];
        public List<Loan> Loans { get; private set; } = [];
        public List<MaintenanceRecord> Maintenance { get; private set; } = [];

        public int AvailableCount => Equipment.Count(x => x.Status == EquipmentStatus.Available);
        public int ActiveLoanCount => Loans.Count(x => x.Status != LoanStatus.Returned);
        public int OverdueCount => Loans.Count(x => x.Status == LoanStatus.Overdue || (x.Status == LoanStatus.Active && x.DueOn.Date < DateTime.UtcNow.Date));

        [BindProperty]
        public EquipmentInput NewEquipment { get; set; } = new();

        [BindProperty]
        public EquipmentEditInput EditEquipment { get; set; } = new();

        [BindProperty]
        public int SelectedEquipmentId { get; set; }

        [BindProperty]
        public string BorrowerName { get; set; } = "";

        [BindProperty]
        public string BorrowerEmail { get; set; } = "";

        [BindProperty]
        public DateTime DueOn { get; set; } = DateTime.UtcNow.Date.AddDays(14);

        [BindProperty]
        public string Issue { get; set; } = "";

        public async Task OnGetAsync() => await LoadAsync();

        public async Task<IActionResult> OnPostAddEquipmentAsync()
        {
            NewEquipment.AssetTag = NewEquipment.AssetTag.Trim();
            NewEquipment.Name = NewEquipment.Name.Trim();
            NewEquipment.Category = NewEquipment.Category.Trim();
            NewEquipment.Location = NewEquipment.Location.Trim();
            ModelState.Clear();
            TryValidateModel(NewEquipment, nameof(NewEquipment));
            if (!ModelState.IsValid)
            {
                await LoadAsync();
                return Page();
            }
            if (await db.Equipment.AnyAsync(x => x.AssetTag == NewEquipment.AssetTag))
            {
                ModelState.AddModelError("NewEquipment.AssetTag", "Asset tag must be unique.");
                await LoadAsync();
                return Page();
            }
            db.Equipment.Add(new Equipment { AssetTag = NewEquipment.AssetTag, Name = NewEquipment.Name, Category = NewEquipment.Category, Location = NewEquipment.Location });
            await db.SaveChangesAsync();
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostUpdateEquipmentAsync()
        {
            EditEquipment.AssetTag = EditEquipment.AssetTag.Trim();
            EditEquipment.Name = EditEquipment.Name.Trim();
            EditEquipment.Category = EditEquipment.Category.Trim();
            EditEquipment.Location = EditEquipment.Location.Trim();
            EditEquipment.Condition = EditEquipment.Condition.Trim();
            ModelState.Clear();
            TryValidateModel(EditEquipment, nameof(EditEquipment));
            if (!ModelState.IsValid)
            {
                await LoadAsync();
                return Page();
            }

            var item = await db.Equipment.FindAsync(EditEquipment.Id);
            if (item is null) return RedirectToPage();
            if (await db.Equipment.AnyAsync(x => x.Id != item.Id && x.AssetTag == EditEquipment.AssetTag))
            {
                TempData["Error"] = "Asset tag must be unique.";
                return RedirectToPage();
            }

            item.AssetTag = EditEquipment.AssetTag;
            item.Name = EditEquipment.Name;
            item.Category = EditEquipment.Category;
            item.Location = EditEquipment.Location;
            item.Condition = EditEquipment.Condition;
            item.Status = EditEquipment.Status;
            await db.SaveChangesAsync();
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostDeleteEquipmentAsync(int id)
        {
            var item = await db.Equipment.FindAsync(id);
            if (item is null) return RedirectToPage();
            var hasHistory = await db.Loans.AnyAsync(x => x.EquipmentId == id)
                || await db.Reservations.AnyAsync(x => x.EquipmentId == id)
                || await db.MaintenanceRecords.AnyAsync(x => x.EquipmentId == id);
            if (hasHistory)
            {
                TempData["Error"] = "This equipment cannot be deleted because it has transaction history. Set its status to Retired instead.";
                return RedirectToPage();
            }

            db.Equipment.Remove(item);
            await db.SaveChangesAsync();
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostCheckoutAsync()
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            var item = await db.Equipment.SingleOrDefaultAsync(x => x.Id == SelectedEquipmentId);
            if (item is null || item.Status != EquipmentStatus.Available || string.IsNullOrWhiteSpace(BorrowerName) || string.IsNullOrWhiteSpace(BorrowerEmail) || DueOn.Date < DateTime.UtcNow.Date)
                return RedirectToPage();
            var dueDateUtc = DateTime.SpecifyKind(DueOn.Date, DateTimeKind.Utc);
            db.Loans.Add(new Loan { EquipmentId = item.Id, BorrowerName = BorrowerName.Trim(), BorrowerEmail = BorrowerEmail.Trim(), DueOn = dueDateUtc });
            item.Status = EquipmentStatus.Borrowed;
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostReturnAsync(int id)
        {
            var loan = await db.Loans.Include(x => x.Equipment).SingleOrDefaultAsync(x => x.Id == id);
            if (loan is null || loan.Status == LoanStatus.Returned)
                return RedirectToPage();
            loan.Status = LoanStatus.Returned;
            loan.ReturnedOn = DateTime.UtcNow;
            loan.Equipment.Status = EquipmentStatus.Available;
            await db.SaveChangesAsync();
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostLogMaintenanceAsync()
        {
            var item = await db.Equipment.FindAsync(SelectedEquipmentId);
            if (item is null || string.IsNullOrWhiteSpace(Issue))
                return RedirectToPage();
            db.MaintenanceRecords.Add(new MaintenanceRecord { EquipmentId = item.Id, Issue = Issue.Trim(), ReportedBy = User.Identity?.Name ?? "Desk staff" });
            item.Status = EquipmentStatus.Maintenance;
            await db.SaveChangesAsync();
            return RedirectToPage();
        }

        private async Task LoadAsync()
        {
            Equipment = await db.Equipment.AsNoTracking().OrderBy(x => x.Name).ToListAsync();
            Loans = await db.Loans.Include(x => x.Equipment).OrderByDescending(x => x.CheckedOutOn).ToListAsync();
            foreach (var loan in Loans.Where(x => x.Status == LoanStatus.Active && x.DueOn.Date < DateTime.UtcNow.Date))
                loan.Status = LoanStatus.Overdue;
            Maintenance = await db.MaintenanceRecords.Include(x => x.Equipment).AsNoTracking().Where(x => x.Status != MaintenanceStatus.Resolved).ToListAsync();
        }
    }
}