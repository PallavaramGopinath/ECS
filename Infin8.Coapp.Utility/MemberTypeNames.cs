namespace Infin8.Coapp.Utility
{
    /// <summary>Display names of mem_master.membertype, worded as on the member form.</summary>
    public static class MemberTypeNames
    {
        public static string GetDisplayName(int memberType) => memberType switch
        {
            1 => "A-Class Member",
            2 => "Associate Member",
            3 => "Non-Member",
            4 => "Staff",
            _ => "Not set"
        };
    }
}
