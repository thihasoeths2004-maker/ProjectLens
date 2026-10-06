using System.ComponentModel.DataAnnotations;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Components.Features.Holiday.Models;

public sealed class HolidayEditModel
{
    [Required(ErrorMessage = "Date is required.")]
    public DateTime? Date { get; set; }
    [Required(ErrorMessage = "Name is required.")]
    [StringLength(HolidayRules.MaxNameLength)]
    public string Name { get; set; } = "";
    public bool IsNonWorkingDay { get; set; } = true;
    [StringLength(HolidayRules.MaxDescriptionLength)]
    public string? Description { get; set; }
    public HolidayValues Values => new(Date, Name, IsNonWorkingDay, Description);
    public static HolidayEditModel From(HolidayEntry? entry) => entry == null ? new() : new()
    { Date = entry.Date.Date, Name = entry.Name, IsNonWorkingDay = entry.IsNonWorkingDay, Description = entry.Description };
}
