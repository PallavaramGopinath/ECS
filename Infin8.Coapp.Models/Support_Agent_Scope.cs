using System.ComponentModel.DataAnnotations;
namespace Infin8.Coapp.Models;
public class Support_Agent_Scope
{
    public decimal User_Id { get; set; }
    public string BrCode { get; set; } = "";
    public decimal Granted_By_User_Id { get; set; }
    public DateTime Granted_At { get; set; }
    public DateTime? Revoked_At { get; set; }
}
