namespace Infin8.Coapp.Utility;

/// <summary>
/// Locker status codes the code depends on. They are rows of the global <c>locker_status_master</c> table:
/// the allotment screen offers only <see cref="Vacant"/> lockers, and approving an allotment sets <see cref="Allotted"/>.
/// </summary>
public static class LockerStatuses
{
    public const string Vacant = "Vacant";
    public const string Allotted = "Allotted";

    /// <summary><c>locker_allotments.status</c> of an allotment that has not been closed.</summary>
    public const string ActiveAllotment = "Active";

    /// <summary><c>account_transactions.acc_id</c> of a locker allotment staging line.</summary>
    public const int AllotmentAccountId = 55;
}
