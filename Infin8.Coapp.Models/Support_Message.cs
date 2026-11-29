using System.ComponentModel.DataAnnotations;
namespace Infin8.Coapp.Models;
public class Support_Message
{
    [Key] public decimal Id { get; set; }
    public decimal Ticket_Id { get; set; }
    public string BrCode { get; set; } = "";
    public decimal Author_User_Id { get; set; }
    public string Author_Name_Snapshot { get; set; } = "";
    public string Visibility { get; set; } = "Public";
    public string Body { get; set; } = "";
    public DateTime Created_At { get; set; }
    public bool Message_Delete { get; set; }
}
