namespace Infin8.Coapp.Dto
{
    /// <summary>Spec 37 §3: the caller's onboarding session and its steps (api/onboarding/Session).</summary>
    public class OnboardingSessionDto
    {
        public string BrCode { get; set; } = string.Empty;
        public string? SocietyName { get; set; }
        public bool IsOnboardingComplete { get; set; }
        /// <summary>False until the society's Admin has opened the wizard once (the session is created then).</summary>
        public bool HasSession { get; set; }
        public DateTime? CutoverDate { get; set; }
        public DateTime? PositionDate { get; set; }
        /// <summary>INVITED, IN_PROGRESS, VERIFIED or COMPLETE (§3.4).</summary>
        public string Status { get; set; } = "INVITED";
        /// <summary>The caller may download templates and upload: Admin of an ECS society whose onboarding is not complete.</summary>
        public bool CanEdit { get; set; }
        public int Errors { get; set; }
        public int Warnings { get; set; }
        /// <summary>Set when the session cannot be read, for example before 37-onboarding.sql has been run.</summary>
        public string? Message { get; set; }
        public List<OnboardingStepDto> Steps { get; set; } = new();
    }

    /// <summary>One wizard step. <see cref="Status"/> is NOT_STARTED, ERRORS, WARNINGS or OK (§3.4).</summary>
    public class OnboardingStepDto
    {
        public int Step { get; set; }
        /// <summary>The workbook code (SETUP, LEDGERS …); null for steps 7 and 8.</summary>
        public string? Workbook { get; set; }
        public string Title { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        /// <summary>The step is built; steps not yet built show "Not available yet".</summary>
        public bool Available { get; set; }
        /// <summary>The step's prerequisites are met (Ledger openings needs a Setup without errors).</summary>
        public bool Enabled { get; set; }
        public string? BlockedReason { get; set; }
        public string Status { get; set; } = "NOT_STARTED";
        public string? FileName { get; set; }
        public DateTime? UploadedAt { get; set; }
        public string? UploadedBy { get; set; }
        public int Rows { get; set; }
        public int Errors { get; set; }
        public int Warnings { get; set; }
        public List<OnboardingSheetCountDto> Sheets { get; set; } = new();
    }

    public class OnboardingSheetCountDto
    {
        public string Sheet { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public int Rows { get; set; }
        public int Errors { get; set; }
        public int Warnings { get; set; }
    }

    /// <summary>One validation issue (§14). Severity "E" (error) or "W" (warning). ExcelRow null = the whole sheet.</summary>
    public class OnboardingIssueDto
    {
        public string Workbook { get; set; } = string.Empty;
        public string? Sheet { get; set; }
        public int? ExcelRow { get; set; }
        public string? Column { get; set; }
        public string? Value { get; set; }
        public string Severity { get; set; } = "E";
        public string Code { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        public string? HowToFix { get; set; }
    }

    public class OnboardingIssuePageDto
    {
        public int Total { get; set; }
        public List<OnboardingIssueDto> Items { get; set; } = new();
    }

    public class OnboardingUploadResultDto
    {
        public bool Success { get; set; }
        public string? Message { get; set; }
        public OnboardingSessionDto? Session { get; set; }
    }
}
