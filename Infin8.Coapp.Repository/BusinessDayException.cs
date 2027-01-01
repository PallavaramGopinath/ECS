namespace Infin8.Coapp.Repository;

/// <summary>The branch's business day does not allow this posting (spec 46). The message is meant for the user.</summary>
public sealed class BusinessDayException(string message) : InvalidOperationException(message);
