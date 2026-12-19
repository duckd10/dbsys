using System.ComponentModel.DataAnnotations;
using EquipmentBorrowing.Data;
using EquipmentBorrowing.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace EquipmentBorrowing.Pages;

public class ReservationInput
{
    [Required] public int EquipmentId { get; set; }
    [Required, StringLength(120)] public string RequesterName { get; set; } = "";
    [Required, EmailAddress, StringLength(180)] public string RequesterEmail { get; set; } = "";
    [Required] public DateTime StartOn { get; set; }
    [Required] public DateTime EndOn { get; set; }
    [Required, StringLength(250)] public string Purpose { get; set; } = "";
}

[Authorize(Policy = "DeskStaff")]
public class ReservationsModel(ApplicationDbContext db) : PageModel
{
    public List<Equipment> Equipment { get; private set; } = [];
    public List<Reservation> Reservations { get; private set; } = [];
    public List<MaintenanceRecord> Maintenance { get; private set; } = [];

    [BindProperty] public ReservationInput NewReservation { get; set; } = new() { StartOn = DateTime.Today, EndOn = DateTime.Today.AddDays(1) };
    [BindProperty] public int SelectedEquipmentId { get; set; }
    [BindProperty] public string Issue { get; set; } = "";
    [BindProperty] public string Priority { get; set; } = "Medium";

    public async Task OnGetAsync() => await LoadAsync();

    public async Task<IActionResult> OnPostCreateAsync()
    {
        NewReservation.RequesterName = (NewReservation.RequesterName ?? "").Trim();
        NewReservation.RequesterEmail = (NewReservation.RequesterEmail ?? "").Trim();
        NewReservation.Purpose = (NewReservation.Purpose ?? "").Trim();
        var startDateUtc = DateTime.SpecifyKind(NewReservation.StartOn.Date, DateTimeKind.Utc);
        var endDateUtc = DateTime.SpecifyKind(NewReservation.EndOn.Date, DateTimeKind.Utc);
        ModelState.Clear();
        if (NewReservation.EquipmentId <= 0) ModelState.AddModelError("NewReservation.EquipmentId", "Select equipment.");
        if (string.IsNullOrWhiteSpace(NewReservation.RequesterName)) ModelState.AddModelError("NewReservation.RequesterName", "Enter the requester name.");
        if (string.IsNullOrWhiteSpace(NewReservation.RequesterEmail) || !new EmailAddressAttribute().IsValid(NewReservation.RequesterEmail)) ModelState.AddModelError("NewReservation.RequesterEmail", "Enter a valid email address.");
        if (string.IsNullOrWhiteSpace(NewReservation.Purpose)) ModelState.AddModelError("NewReservation.Purpose", "Enter the purpose of the reservation.");
        if (endDateUtc < startDateUtc || startDateUtc < DateTime.UtcNow.Date)
        {
            ModelState.AddModelError("NewReservation.StartOn", "Reservation dates must be today or later, and the end date cannot be before the start date.");
        }
        if (!await db.Equipment.AnyAsync(x => x.Id == NewReservation.EquipmentId))
        {
            ModelState.AddModelError("NewReservation.EquipmentId", "Select a valid equipment item.");
        }
        var conflict = await db.Reservations.AnyAsync(x => x.EquipmentId == NewReservation.EquipmentId && x.Status == ReservationStatus.Approved && x.StartOn < endDateUtc && startDateUtc < x.EndOn);
        if (conflict) ModelState.AddModelError("NewReservation.EquipmentId", "This equipment is already reserved for those dates.");
        if (!ModelState.IsValid) { await LoadAsync(); return Page(); }
        db.Reservations.Add(new Reservation
        {
            EquipmentId = NewReservation.EquipmentId,
            RequesterName = NewReservation.RequesterName,
            RequesterEmail = NewReservation.RequesterEmail,
            StartOn = startDateUtc,
            EndOn = endDateUtc,
            Purpose = NewReservation.Purpose,
            Status = ReservationStatus.Pending,
            CreatedOn = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostReviewAsync(int id, bool approve)
    {
        var reservation = await db.Reservations.FindAsync(id);
        if (reservation is null || reservation.Status != ReservationStatus.Pending) return RedirectToPage();
        if (approve)
        {
            var conflict = await db.Reservations.AnyAsync(x => x.Id != id && x.EquipmentId == reservation.EquipmentId && x.Status == ReservationStatus.Approved && x.StartOn < reservation.EndOn && reservation.StartOn < x.EndOn);
            reservation.Status = conflict ? ReservationStatus.Rejected : ReservationStatus.Approved;
        }
        else reservation.Status = ReservationStatus.Rejected;
        await db.SaveChangesAsync();
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostLogMaintenanceAsync()
    {
        if (SelectedEquipmentId == 0 || string.IsNullOrWhiteSpace(Issue)) return RedirectToPage();
        var equipment = await db.Equipment.FindAsync(SelectedEquipmentId);
        if (equipment is null) return RedirectToPage();
        db.MaintenanceRecords.Add(new MaintenanceRecord { EquipmentId = equipment.Id, Issue = Issue.Trim(), Priority = Priority, ReportedBy = User.Identity?.Name ?? "Desk staff" });
        equipment.Status = EquipmentStatus.Maintenance;
        await db.SaveChangesAsync();
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostResolveMaintenanceAsync(int id)
    {
        var issue = await db.MaintenanceRecords.Include(x => x.Equipment).SingleOrDefaultAsync(x => x.Id == id);
        if (issue is null) return RedirectToPage();
        issue.Status = MaintenanceStatus.Resolved;
        if (!await db.MaintenanceRecords.AnyAsync(x => x.EquipmentId == issue.EquipmentId && x.Status != MaintenanceStatus.Resolved)) issue.Equipment.Status = EquipmentStatus.Available;
        await db.SaveChangesAsync();
        return RedirectToPage();
    }

    private async Task LoadAsync()
    {
        Equipment = await db.Equipment.AsNoTracking().OrderBy(x => x.Name).ToListAsync();
        Reservations = await db.Reservations.Include(x => x.Equipment).AsNoTracking().OrderByDescending(x => x.CreatedOn).ToListAsync();
        Maintenance = await db.MaintenanceRecords.Include(x => x.Equipment).AsNoTracking().Where(x => x.Status != MaintenanceStatus.Resolved).OrderByDescending(x => x.ReportedOn).ToListAsync();
    }
}
