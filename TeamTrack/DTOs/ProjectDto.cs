namespace TeamTrack.DTOs
{
    public class CreateProjectRequestDto
    {
        public string Name { get; set; } = string.Empty;
        public string? Description { get; set; }
        public List<int> AssignedEmployeeIds { get; set; } = [];
        public int? ClientId { get; set; }
    }

    public class ProjectResponseDto
    {
        public int Id { get; set; }
        public string ProjectNumber { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? Description { get; set; }
        public string Status { get; set; } = string.Empty;
        public string CreatedBy { get; set; } = string.Empty;
        public int? ClientId { get; set; }
        public string? ClientName { get; set; }
        public DateTime CreatedAt { get; set; }
        public List<WorkItemResponseDto> WorkItems { get; set; } = [];
        public List<EmployeeDropdownDto> AssignedEmployees { get; set; } = [];
    }

    public class CreateWorkItemRequestDto
    {
        public string Title { get; set; } = string.Empty;
        public string? Description { get; set; }
        public string Priority { get; set; } = "medium";
        public string? Status { get; set; }
        public string? WorkType { get; set; }
        public DateTime? StartDate { get; set; }
        public int? ParentId { get; set; }
        public string? Labels { get; set; }
        public string? Team { get; set; }
        public string? AttachmentUrls { get; set; }
        public int? AssignedToUserId { get; set; }
        public DateTime? DueDate { get; set; }
        public int? ModuleId { get; set; }
        public int? ClientModuleId { get; set; }
        public int? ProductId { get; set; }
        public int? ProjectId { get; set; }
        public string? Severity { get; set; }
        public string? EpicName { get; set; }
        public string? EpicColor { get; set; }
        public string? IssueType { get; set; }
        public string? FixedBillNumber { get; set; }
        public string? RaisedBillNumber { get; set; }
        public bool DeveloperBillLock { get; set; } = false;
        public string? RaisedBuild { get; set; }
        public string? FixedBuild { get; set; }
    }

    public class WorkItemResponseDto
    {
        public int Id { get; set; }
        public string WorkNumber { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string? Description { get; set; }
        public string Status { get; set; } = string.Empty;
        public string Priority { get; set; } = string.Empty;
        public string WorkType { get; set; } = string.Empty;
        public DateTime? StartDate { get; set; }
        public int? ParentId { get; set; }
        public string? ParentWorkNumber { get; set; }
        public string? ParentTitle { get; set; }
        public string? Labels { get; set; }
        public string? Team { get; set; }
        public string? AttachmentUrls { get; set; }
        public string? ProjectName { get; set; }
        public string? ProjectNumber { get; set; }
        public string? AssignedTo { get; set; }
        public string CreatedBy { get; set; } = string.Empty;
        public int? ModuleId { get; set; }
        public string? ModuleName { get; set; }
        public int? ClientModuleId { get; set; }
        public string? ClientModuleName { get; set; }
        public int? ProductId { get; set; }
        public string? ProductName { get; set; }
        public int? ClientId { get; set; }
        public string? ClientName { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public DateTime? DueDate { get; set; }
        public int? ProjectId { get; set; }
        public string? Severity { get; set; }
        public string? EpicName { get; set; }
        public string? EpicColor { get; set; }
        public string? ParentEpicName { get; set; }
        public string? ParentEpicColor { get; set; }
        public string? IssueType { get; set; }
        public int? AssignedToUserId { get; set; }
        public string? FixedBillNumber { get; set; }
        public string? RaisedBillNumber { get; set; }
        public bool DeveloperBillLock { get; set; }
        public int CreatedByUserId { get; set; }
        public string? RaisedBuild { get; set; }
        public string? FixedBuild { get; set; }
        public string? FutureReleaseReason { get; set; }
        public string? TargetRelease { get; set; }
    }

    public class UpdateWorkItemLabelsRequestDto
    {
        public string? Labels { get; set; }
    }

    public class UpdateWorkItemDueDateRequestDto
    {
        public DateTime? DueDate { get; set; }
    }

    public class EmployeeDropdownDto
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
    }

    public class UpdateWorkItemStatusRequestDto
    {
        public string Status { get; set; } = string.Empty; // pending, in_progress, completed, testing, bug_found, closed
        public string? FixedBillNumber { get; set; }
        public string? RaisedBillNumber { get; set; }
        public bool? DeveloperBillLock { get; set; }
        public string? FixedBuild { get; set; }
        /// <summary>Optional. Only used when moving to future_release.</summary>
        public string? Reason { get; set; }
        /// <summary>Optional. Only used when moving to future_release.</summary>
        public string? TargetRelease { get; set; }
    }

    public class ReassignWorkItemRequestDto
    {
        public int? AssignedToUserId { get; set; }
        /// <summary>Assign to a team instead of a person. Only "Marketing Team" is supported; it clears the individual assignee. Null/other = no team.</summary>
        public string? AssignedTeam { get; set; }
    }

    public class UpdateWorkItemDescriptionRequestDto
    {
        public string? Description { get; set; }
    }

    public class EmployeeFullDto
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string? Mobile { get; set; }
        public bool IsActive { get; set; }
        public DateTime CreatedAt { get; set; }
        public string UserType { get; set; } = string.Empty;
    }

    public class UpdateProjectMembersRequestDto
    {
        public List<int> AssignedEmployeeIds { get; set; } = [];
    }

    public class WorkItemActivityLogDto
    {
        public int Id { get; set; }
        public string Action { get; set; } = string.Empty;
        public string? FromUser { get; set; }
        public string? ToUser { get; set; }
        public string? FromStatus { get; set; }
        public string? ToStatus { get; set; }
        public string? FieldName { get; set; }
        public string? OldValue { get; set; }
        public string? NewValue { get; set; }
        public string ByUser { get; set; } = string.Empty;
        public string? Note { get; set; }
        public DateTime Timestamp { get; set; }
    }

    public class UpdateProjectRequestDto
    {
        public string Name { get; set; } = string.Empty;
        public string? Description { get; set; }
        public string Status { get; set; } = "active";
        public int? ClientId { get; set; }
    }
}
