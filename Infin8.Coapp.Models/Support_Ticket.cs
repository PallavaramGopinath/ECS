using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Infin8.Coapp.Models;

public class Support_Ticket
{
    [Key] public decimal Id { get; set; }
    public string BrCode { get; set; } = "";
    public decimal Reporter_User_Id { get; set; }
    public Guid Client_Request_Id { get; set; }
    public string Reporter_Name_Snapshot { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Description { get; set; } = "";
    public string Category { get; set; } = "";
    public string Module { get; set; } = "";
    public string? Steps { get; set; }
    public string? Expected_Result { get; set; }
    public string? Actual_Result { get; set; }
    public string? Impact { get; set; }
    public string? Record_Reference { get; set; }
    public string Status { get; set; } = "New";
    public string Priority { get; set; } = "P3";
    public decimal? Assignee_User_Id { get; set; }
    public decimal? Duplicate_Of_Ticket_Id { get; set; }
    public string? Resolution_Summary { get; set; }
    public DateTime? Resolution_At { get; set; }
    public DateTime? Closed_At { get; set; }
    public DateTime Created_At { get; set; }
    public DateTime Updated_At { get; set; }
    public DateTime? First_Response_At { get; set; }
    public DateTime? Due_First_Response_At { get; set; }
    public DateTime? Due_Resolution_At { get; set; }
    public int Version { get; set; } = 1;
    public bool Ticket_Delete { get; set; }
    [NotMapped] public DateTime? LastPublicReplyAt { get; set; }
}
