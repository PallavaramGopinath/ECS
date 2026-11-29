using System.ComponentModel.DataAnnotations;
namespace Infin8.Coapp.Models;
public class Support_Notification
{
    [Key] public decimal Id { get; set; }
    public decimal Ticket_Id { get; set; }
    public string BrCode { get; set; } = "";
    public decimal Recipient_User_Id { get; set; }
    public decimal Event_Id { get; set; }
    public string Kind { get; set; } = "";
    public DateTime Created_At { get; set; }
    public DateTime? Read_At { get; set; }
    public string Email_Status { get; set; } = "NotQueued";
    public int Email_Attempts { get; set; }
    public DateTime? Email_Last_Attempt_At { get; set; }
    public string? Email_Error_Code { get; set; }
}
