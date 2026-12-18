namespace Infin8.Coapp.Utility;

/// <summary>
/// Locker status codes the code depends on. They are rows of the global <c>locker_status_master</c> table:
/// the allotment screen offers only <see cref="Vacant"/> lockers, approving an allotment sets <see cref="Allotted"/>,
/// and approving its closure sets <see cref="Vacant"/> again.
/// </summary>
public static class LockerStatuses
{
    public const string Vacant = "Vacant";
    public const string Allotted = "Allotted";

    /// <summary><c>locker_allotments.status</c> of an allotment that has not been closed.</summary>
    public const string ActiveAllotment = "Active";

    /// <summary><c>locker_allotments.status</c> once its closure (acc 57) is approved. The table's check allows only these two.</summary>
    public const string ClosedAllotment = "Closed";

    /// <summary><c>account_transactions.acc_id</c> of a locker allotment staging line.</summary>
    public const int AllotmentAccountId = 55;

    /// <summary><c>account_transactions.acc_id</c> of a locker rent receipt staging line.</summary>
    public const int RentReceiptAccountId = 56;

    /// <summary><c>account_transactions.acc_id</c> of a locker closure staging line.</summary>
    public const int ClosureAccountId = 57;
}
