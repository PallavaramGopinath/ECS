using System.ComponentModel.DataAnnotations;
namespace Infin8.Coapp.Models;
public class Support_Event
{
    [Key] public decimal Id { get; set; }
    public decimal Ticket_Id { get; set; }
    public string BrCode { get; set; } = "";
    public decimal? Actor_User_Id { get; set; }
    public string? Actor_Name_Snapshot { get; set; }
    public string Event_Type { get; set; } = "";
    public string? Old_Value { get; set; }
    public string? New_Value { get; set; }
    public DateTime Occurred_At { get; set; }
}
