namespace Infin8.Coapp.Utility;

/// <summary>A template maintenance refusal that may be displayed to the user.</summary>
public class RoiTemplateMaintenanceException(string message) : Exception(message);
