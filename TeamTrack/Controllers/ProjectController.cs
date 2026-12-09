using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeamTrack.DTOs;
using TeamTrack.Services;
using Microsoft.EntityFrameworkCore;
using TeamTrack.Data;
using TeamTrack.Models;
using TeamTrack.Repositories;

namespace TeamTrack.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class ProjectController : ControllerBase
    {
        private readonly IProjectService _projectService;
        private readonly IBugService _bugService;
        private readonly ICommentService _commentService;
        private readonly IAuthService _authService;
        private readonly IFileService _fileService;

        public ProjectController(
            IProjectService projectService, 
            IBugService bugService, 
            ICommentService commentService, 
            IAuthService authService, 
            IFileService fileService)
        {
            _projectService = projectService;
            _bugService = bugService;
            _commentService = commentService;
            _authService = authService;
            _fileService = fileService;
        }

        // ==================== PROJECT ====================

        [HttpPost]
        [Authorize(Roles = "ProductManager")]
        public async Task<IActionResult> CreateProject([FromBody] CreateProjectRequestDto request)
        {
            if (string.IsNullOrEmpty(request.Name))
                return BadRequest(ApiResponse<string>.FailureResponse("Project name is required"));

            var userId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var result = await _projectService.CreateProjectAsync(request, userId);
            return Ok(ApiResponse<ProjectResponseDto>.SuccessResponse(result, "Project created successfully"));
        }

        [HttpGet]
        public async Task<IActionResult> GetAllProjects()
        {
            var userId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var userRole = User.FindFirstValue(ClaimTypes.Role) ?? "Employee";
            var result = await _projectService.GetAllProjectsAsync(userId, userRole);
            return Ok(ApiResponse<List<ProjectResponseDto>>.SuccessResponse(result, "Projects fetched successfully"));
        }

        [HttpGet("paged")]
        public async Task<IActionResult> GetAllProjectsPaged(
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 10,
            [FromQuery] string? search = null)
        {
            var userId   = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var userRole = User.FindFirstValue(ClaimTypes.Role) ?? "Employee";
            var result   = await _projectService.GetAllProjectsPagedAsync(userId, userRole, page, pageSize, search);
            return Ok(ApiResponse<PagedResult<ProjectResponseDto>>.SuccessResponse(result, "Projects fetched successfully"));
        }

        [HttpGet("{projectId}")]
        public async Task<IActionResult> GetProjectById(int projectId)
        {
            var result = await _projectService.GetProjectByIdAsync(projectId);
            if (result == null)
                return NotFound(ApiResponse<string>.FailureResponse("Project not found"));

            return Ok(ApiResponse<ProjectResponseDto>.SuccessResponse(result, "Project fetched successfully"));
        }

        [HttpPut("{projectId}/members")]
        [Authorize(Roles = "ProductManager")]
        public async Task<IActionResult> UpdateProjectMembers(int projectId, [FromBody] UpdateProjectMembersRequestDto request)
        {
            var result = await _projectService.UpdateProjectMembersAsync(projectId, request);
            if (result == null)
                return NotFound(ApiResponse<string>.FailureResponse("Project not found"));

            return Ok(ApiResponse<ProjectResponseDto>.SuccessResponse(result, "Project members updated successfully"));
        }

        [HttpPut("{projectId}")]
        [Authorize(Roles = "ProductManager")]
        public async Task<IActionResult> UpdateProject(int projectId, [FromBody] UpdateProjectRequestDto request)
        {
            if (string.IsNullOrEmpty(request.Name))
                return BadRequest(ApiResponse<string>.FailureResponse("Project name is required"));

            var result = await _projectService.UpdateProjectAsync(projectId, request);
            if (result == null)
                return NotFound(ApiResponse<string>.FailureResponse("Project not found"));

            return Ok(ApiResponse<ProjectResponseDto>.SuccessResponse(result, "Project updated successfully"));
        }

        // ==================== WORK ITEMS ====================

        public const string FunctionalRequirementType = "Functional Requirements";

        /// <summary>Projects a Marketing user can raise a requirement against (id, name, number only).</summary>
        [HttpGet("requirements/projects")]
        [Authorize(Roles = "Employee,ProductManager,Marketing")]
        public async Task<IActionResult> GetRequirementProjects([FromServices] AppDbContext context)
        {
            var projects = await context.Projects
                .OrderBy(p => p.Name)
                .Select(p => new RequirementProjectDto { Id = p.Id, Name = p.Name, ProjectNumber = p.ProjectNumber })
                .ToListAsync();
            return Ok(ApiResponse<List<RequirementProjectDto>>.SuccessResponse(projects, "Projects fetched successfully"));
        }

        /// <summary>Functional requirements I raised (newest first). Optional status and search filters.</summary>
        [HttpGet("requirements/mine")]
        [Authorize(Roles = "Employee,ProductManager,Marketing")]
        public async Task<IActionResult> GetMyRequirements([FromQuery] string? status, [FromQuery] string? search, [FromServices] AppDbContext context)
        {
            var userId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var isMarketing = User.IsInRole("Marketing");
            var q = context.WorkItems.AsNoTracking()
                .Where(w => w.WorkType == FunctionalRequirementType
                    && (w.CreatedByUserId == userId || (isMarketing && w.Team == ProjectService.MarketingTeamName)));
            if (!string.IsNullOrWhiteSpace(status) && status != "all")
                q = q.Where(w => w.Status == status);
            if (!string.IsNullOrWhiteSpace(search))
                q = q.Where(w => w.Title.Contains(search) || w.WorkNumber.Contains(search));

            var items = await q.OrderByDescending(w => w.CreatedAt)
                .Select(w => new MyRequirementDto
                {
                    Id = w.Id,
                    WorkNumber = w.WorkNumber,
                    Title = w.Title,
                    Description = w.Description,
                    Status = w.Status,
                    Priority = w.Priority,
                    ProjectId = w.ProjectId,
                    ProjectName = w.Project != null ? w.Project.Name : null,
                    AssignedToName = w.AssignedTo != null ? w.AssignedTo.Name : (w.Team == ProjectService.MarketingTeamName ? ProjectService.MarketingTeamName : null),
                    AssignedTeam = w.Team == ProjectService.MarketingTeamName ? w.Team : null,
                    DueDate = w.DueDate,
                    CreatedAt = w.CreatedAt,
                    AttachmentUrls = w.AttachmentUrls
                })
                .ToListAsync();
            return Ok(ApiResponse<List<MyRequirementDto>>.SuccessResponse(items, "Requirements fetched successfully"));
        }

        [HttpPost("{projectId}/workitems")]
        [Authorize(Roles = "Employee,ProductManager,Marketing")]
        public async Task<IActionResult> CreateWorkItem
            (int projectId, [FromBody] CreateWorkItemRequestDto request)
        {
            if (string.IsNullOrEmpty(request.Title))
                return BadRequest(ApiResponse<string>.FailureResponse("Title is required"));

            // Marketing can only raise functional requirements; the product manager triages and assigns them.
            // (A Marketing token also carries the Employee role, so test Marketing, not "not Employee".)
            if (User.IsInRole("Marketing") && !User.IsInRole("ProductManager"))
            {
                if (projectId <= 0)
                    return BadRequest(ApiResponse<string>.FailureResponse("Project is required"));
                request.WorkType = FunctionalRequirementType;
                request.AssignedToUserId = null;
                request.ParentId = null;
            }

            var userId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            try
            {
                var result = await _projectService.CreateWorkItemAsync(projectId, request, userId);
                return Ok(ApiResponse<WorkItemResponseDto>.SuccessResponse(result, $"{result.WorkNumber} created successfully"));
            }
            catch (Exception ex)
            {
                var messages = new List<string>();
                Exception? current = ex;
                while (current != null)
                {
                    if (!string.IsNullOrWhiteSpace(current.Message))
                    {
                        messages.Add(current.Message);
                    }
                    current = current.InnerException;
                }
                var detail = string.Join(" -> ", messages.Distinct());
                return StatusCode(500, ApiResponse<string>.FailureResponse(detail));
            }
        }

        [HttpPost("workitems/upload-attachment")]
        public async Task<IActionResult> UploadAttachment(IFormFile file)
        {
            if (file == null || file.Length == 0)
                return BadRequest(ApiResponse<string>.FailureResponse("No file uploaded"));

            try
            {
                var fileUrl = await _fileService.UploadScreenshotAsync(file);
                return Ok(ApiResponse<string>.SuccessResponse(fileUrl, "File uploaded successfully"));
            }
            catch (Exception ex)
            {
                return BadRequest(ApiResponse<string>.FailureResponse(ex.Message));
            }
        }

        [HttpGet("{projectId}/workitems")]
        public async Task<IActionResult> GetWorkItemsByProject(int projectId)
        {
            var userId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var userRole = User.FindFirstValue(ClaimTypes.Role) ?? "Employee";
            var result = await _projectService.GetWorkItemsByProjectAsync(projectId, userId, userRole);
            if (result == null)
                return StatusCode(403, ApiResponse<string>.FailureResponse("You don't have access to this project"));

            return Ok(ApiResponse<List<WorkItemResponseDto>>.SuccessResponse(result, "Work items fetched successfully"));
        }

        [HttpGet("{projectId}/workitems/paged")]
        public async Task<IActionResult> GetWorkItemsByProjectPaged(
            int projectId,
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 10,
            [FromQuery] string? status = null,
            [FromQuery] string? search = null,
            [FromQuery] string? assignedTo = null,
            [FromQuery] string? dueDate = null)
        {
            var result = await _projectService.GetWorkItemsByProjectPagedAsync(projectId, page, pageSize, status, search, assignedTo, dueDate);
            return Ok(ApiResponse<PagedResult<WorkItemResponseDto>>.SuccessResponse(result, "Work items fetched successfully"));
        }


        [HttpGet("workitems/myworks/paged")]
        [Authorize(Roles = "Employee")]
        public async Task<IActionResult> GetMyWorkItemsPaged(
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 10,
            [FromQuery] string? status = null,
            [FromQuery] string? dueDate = null,
            [FromQuery] string? search = null,
            [FromQuery] string? workType = null,
            [FromQuery] string? priority = null)
        {
            var userId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var result = await _projectService.GetWorkItemsByEmployeePagedAsync(userId, page, pageSize, status, dueDate, search, workType, priority);
            return Ok(ApiResponse<PagedResult<WorkItemResponseDto>>.SuccessResponse(result, "Work items fetched successfully"));
        }

        [HttpGet("workitems/myworks/involved")]
        [Authorize(Roles = "Employee,ProductManager")]
        public async Task<IActionResult> GetInvolvedWorkItems()
        {
            var userId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var result = await _projectService.GetInvolvedWorkItemsAsync(userId);
            return Ok(ApiResponse<List<WorkItemResponseDto>>.SuccessResponse(result, "Involved work items fetched successfully"));
        }

        [HttpGet("employees/dropdown")]
        [Authorize(Roles = "Employee,ProductManager,Marketing")]
        public async Task<IActionResult> GetEmployeesDropdown()
        {
            var result = await _projectService.GetAllEmployeesAsync();
            return Ok(ApiResponse<List<EmployeeDropdownDto>>.SuccessResponse(result, "Employees fetched successfully"));
        }

        // ==================== BUGS ====================

        [HttpPost("workitems/bugs")]
        [Authorize(Roles = "Employee")]
        public async Task<IActionResult> CreateBug([FromForm] CreateBugRequestDto request, IFormFile? screenshot)
        {
            if (string.IsNullOrEmpty(request.Title))
                return BadRequest(ApiResponse<string>.FailureResponse("Title is required"));

            var userId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            try
            {
                var result = await _bugService.CreateBugWithScreenshotAsync(request, screenshot, userId);
                return Ok(ApiResponse<BugResponseDto>.SuccessResponse(result, $"{result.BugNumber} created successfully"));
            }
            catch (Exception ex)
            {
                var messages = new List<string>();
                Exception? current = ex;
                while (current != null)
                {
                    if (!string.IsNullOrWhiteSpace(current.Message))
                    {
                        messages.Add(current.Message);
                    }
                    current = current.InnerException;
                }
                var detail = string.Join(" -> ", messages.Distinct());
                return StatusCode(500, ApiResponse<string>.FailureResponse(detail));
            }
        }

        [HttpGet("workitems/{workItemId}/bugs")]
        public async Task<IActionResult> GetBugsByWorkItem(int workItemId)
        {
            var result = await _bugService.GetBugsByWorkItemAsync(workItemId);
            return Ok(ApiResponse<List<BugResponseDto>>.SuccessResponse(result, "Bugs fetched successfully"));
        }

        [HttpGet("workitems/bugs/mybugs")]
        [Authorize(Roles = "Employee")]
        public async Task<IActionResult> GetMyBugs()
        {
            var userId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var result = await _bugService.GetBugsByAssignedEmployeeAsync(userId);
            return Ok(ApiResponse<List<BugResponseDto>>.SuccessResponse(result, "Bugs fetched successfully"));
        }


        [HttpGet("workitems/bugs/all/paged")]
        [Authorize(Roles = "ProductManager")]
        public async Task<IActionResult> GetAllBugsPaged(
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 10,
            [FromQuery] string? status = null,
            [FromQuery] string? date = null,
            [FromQuery] string? search = null)
        {
            var result = await _bugService.GetAllBugsPagedAsync(page, pageSize, status, date, search);
            return Ok(ApiResponse<PagedResult<BugResponseDto>>.SuccessResponse(result, "Bugs fetched successfully"));
        }


        [HttpPut("workitems/bugs/{bugId}/status")]
        [Authorize(Roles = "Employee")]
        public async Task<IActionResult> UpdateBugStatus(int bugId, [FromBody] UpdateBugStatusRequestDto request)
        {
            if (string.IsNullOrEmpty(request.Status))
                return BadRequest(ApiResponse<string>.FailureResponse("Status is required"));

            var result = await _bugService.UpdateBugStatusAsync(bugId, request);
            if (result == null)
                return NotFound(ApiResponse<string>.FailureResponse("Bug not found"));

            return Ok(ApiResponse<BugResponseDto>.SuccessResponse(result, "Bug status updated successfully"));
        }

        [HttpPut("workitems/bugs/{bugId}/reassign")]
        [Authorize(Roles = "Employee,ProductManager")]
        public async Task<IActionResult> ReassignBug(int bugId, [FromBody] ReassignBugRequestDto request)
        {
            var result = await _bugService.ReassignBugAsync(bugId, request);
            if (result == null)
                return NotFound(ApiResponse<string>.FailureResponse("Bug not found"));

            return Ok(ApiResponse<BugResponseDto>.SuccessResponse(result, "Bug reassigned successfully"));
        }

        [HttpPut("workitems/{workItemId}/status")]
        [Authorize(Roles = "Employee,ProductManager")]
        public async Task<IActionResult> UpdateWorkItemStatus(
            int workItemId,
            [FromBody] UpdateWorkItemStatusRequestDto request,
            [FromServices] IRepository<SoftwareBuild> buildRepo,
            [FromServices] IRepository<WorkItem> workItemRepo)
        {
            if (string.IsNullOrEmpty(request.Status))
                return BadRequest(ApiResponse<string>.FailureResponse("Status is required"));

            var userId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var userRole = User.FindFirstValue(ClaimTypes.Role) ?? "Employee";

            if (userRole != "ProductManager")
            {
                var wi = await workItemRepo.GetAsync(w => w.Id == workItemId);
                if (wi != null)
                {
                    var dbCtx = HttpContext.RequestServices.GetRequiredService<AppDbContext>();
                    var isMember = await dbCtx.Projects
                        .Where(p => p.Id == wi.ProjectId)
                        .AnyAsync(p => p.AssignedEmployees.Any(e => e.Id == userId));
                    if (!isMember)
                        return StatusCode(403, ApiResponse<string>.FailureResponse("You must be a member of this project to change status"));
                }
            }

            // Auto-save custom FixedBuild to software_builds table if not already present

            // Auto-save custom FixedBuild to software_builds table if not already present
            if (!string.IsNullOrWhiteSpace(request.FixedBuild))
            {
                var workItem = await workItemRepo.GetAsync(w => w.Id == workItemId);
                if (workItem != null && workItem.ProjectId.HasValue)
                {
                    var alreadyExists = await buildRepo.Query()
                        .AnyAsync(b => b.ProjectId == workItem.ProjectId.Value &&
                                       b.BuildNumber.ToLower() == request.FixedBuild.Trim().ToLower());
                    if (!alreadyExists)
                    {
                        var newBuild = new SoftwareBuild
                        {
                            BuildNumber = request.FixedBuild.Trim(),
                            ProjectId = workItem.ProjectId.Value,
                            IsActive = true,
                            CreatedAt = DateTime.UtcNow
                        };
                        await buildRepo.AddAsync(newBuild);
                        await buildRepo.SaveAsync();
                    }
                }
            }

            var result = await _projectService.UpdateWorkItemStatusAsync(workItemId, request, userId);
            if (result == null)
                return NotFound(ApiResponse<string>.FailureResponse("WorkItem not found"));

            return Ok(ApiResponse<WorkItemResponseDto>.SuccessResponse(result, "WorkItem status updated successfully"));
        }

        [HttpPut("workitems/{workItemId}/reassign")]
        [Authorize(Roles = "Employee,ProductManager")]
        public async Task<IActionResult> ReassignWorkItem(int workItemId, [FromBody] ReassignWorkItemRequestDto request)
        {
            var userId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var userRole = User.FindFirstValue(ClaimTypes.Role) ?? "Employee";

            if (userRole != "ProductManager")
            {
                var dbCtx = HttpContext.RequestServices.GetRequiredService<AppDbContext>();
                var workItem = await dbCtx.WorkItems.FindAsync(workItemId);
                if (workItem != null)
                {
                    var isMember = await dbCtx.Projects
                        .Where(p => p.Id == workItem.ProjectId)
                        .AnyAsync(p => p.AssignedEmployees.Any(e => e.Id == userId));
                    if (!isMember)
                        return StatusCode(403, ApiResponse<string>.FailureResponse("You must be a member of this project to reassign tasks"));
                }
            }

            var result = await _projectService.ReassignWorkItemAsync(workItemId, request, userId);
            if (result == null)
                return NotFound(ApiResponse<string>.FailureResponse("WorkItem not found"));

            return Ok(ApiResponse<WorkItemResponseDto>.SuccessResponse(result, "WorkItem reassigned successfully"));
        }

        [HttpGet("workitems/{workItemId}/activity")]
        [Authorize(Roles = "Employee,ProductManager")]
        public async Task<IActionResult> GetWorkItemActivity(int workItemId)
        {
            var logs = await _projectService.GetWorkItemActivityAsync(workItemId);
            return Ok(ApiResponse<List<WorkItemActivityLogDto>>.SuccessResponse(logs, "Activity log fetched"));
        }

        [HttpPut("workitems/{workItemId}/duedate")]
        [Authorize(Roles = "Employee,ProductManager")]
        public async Task<IActionResult> UpdateWorkItemDueDate(int workItemId, [FromBody] UpdateWorkItemDueDateRequestDto request)
        {
            var userId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var userRole = User.FindFirstValue(ClaimTypes.Role) ?? "Employee";

            if (userRole != "ProductManager")
            {
                var dbCtx = HttpContext.RequestServices.GetRequiredService<AppDbContext>();
                var workItem = await dbCtx.WorkItems.FindAsync(workItemId);
                if (workItem != null)
                {
                    var isMember = await dbCtx.Projects
                        .Where(p => p.Id == workItem.ProjectId)
                        .AnyAsync(p => p.AssignedEmployees.Any(e => e.Id == userId));
                    if (!isMember)
                        return StatusCode(403, ApiResponse<string>.FailureResponse("You must be a member of this project to update due date"));
                }
            }

            var result = await _projectService.UpdateWorkItemDueDateAsync(workItemId, request);
            if (result == null)
                return NotFound(ApiResponse<string>.FailureResponse("WorkItem not found"));

            return Ok(ApiResponse<WorkItemResponseDto>.SuccessResponse(result, "WorkItem due date updated successfully"));
        }

        [HttpPut("workitems/{workItemId}")]
        [Authorize(Roles = "Employee,ProductManager")]
        public async Task<IActionResult> UpdateWorkItem(int workItemId, [FromBody] CreateWorkItemRequestDto request, [FromServices] IRepository<WorkItem> workItemRepo)
        {
            var workItem = await workItemRepo.GetAsync(w => w.Id == workItemId);
            if (workItem == null)
                return NotFound(ApiResponse<string>.FailureResponse("Task not found"));

            if (string.IsNullOrEmpty(request.Title) && string.IsNullOrEmpty(workItem.Title))
                return BadRequest(ApiResponse<string>.FailureResponse("Title is required"));

            var userId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var userRole = User.FindFirstValue(ClaimTypes.Role) ?? "Employee";

            if (userRole != "ProductManager")
            {
                var dbContext = HttpContext.RequestServices.GetRequiredService<AppDbContext>();
                var isMember = (workItem.AssignedToUserId == userId || workItem.CreatedByUserId == userId) ||
                    await dbContext.Projects
                        .Where(p => p.Id == workItem.ProjectId)
                        .AnyAsync(p => p.AssignedEmployees.Any(e => e.Id == userId));

                if (!isMember)
                    return StatusCode(403, ApiResponse<string>.FailureResponse("You must be a member of this project to edit tasks"));
            }

            // Capture old values for audit trail
            var oldValues = new Dictionary<string, string?>
            {
                { "Title", workItem.Title },
                { "Description", workItem.Description },
                { "Priority", workItem.Priority },
                { "Status", workItem.Status },
                { "ModuleId", workItem.ModuleId?.ToString() },
                { "StartDate", workItem.StartDate?.ToString("dd/MM/yyyy") },
                { "DueDate", workItem.DueDate?.ToString("dd/MM/yyyy") },
                { "Labels", workItem.Labels },
                { "Team", workItem.Team },
                { "ParentId", workItem.ParentId?.ToString() },
                { "EpicName", workItem.EpicName },
                { "EpicColor", workItem.EpicColor },
                { "RaisedBuild", workItem.RaisedBuild },
                { "FixedBuild", workItem.FixedBuild },
                { "AssignedToUserId", workItem.AssignedToUserId?.ToString() },
                { "AttachmentUrls", workItem.AttachmentUrls },
                { "FixedBillNumber", workItem.FixedBillNumber },
                { "RaisedBillNumber", workItem.RaisedBillNumber }
            };

            if (!string.IsNullOrWhiteSpace(request.Title))
                workItem.Title = request.Title.Trim();

            if (request.Description != null)
                workItem.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();

            if (!string.IsNullOrWhiteSpace(request.Status))
            {
                var isBugItem = workItem.WorkType.Equals("Bug", StringComparison.OrdinalIgnoreCase);
                workItem.Status = ProjectService.ResolveWorkItemStatus(request.Status, isBugItem);
            }

            if (!string.IsNullOrWhiteSpace(request.Priority))
                workItem.Priority = request.Priority;

            if (request.ModuleId.HasValue)
                workItem.ModuleId = request.ModuleId.Value > 0 ? request.ModuleId : null;

            if (request.ClientModuleId.HasValue)
                workItem.ClientModuleId = request.ClientModuleId.Value > 0 ? request.ClientModuleId : null;

            if (request.StartDate.HasValue)
                workItem.StartDate = request.StartDate;

            if (request.DueDate.HasValue)
                workItem.DueDate = request.DueDate;

            if (request.Labels != null)
                workItem.Labels = request.Labels;

            if (request.Team != null)
                workItem.Team = request.Team;

            if (request.ParentId.HasValue)
                workItem.ParentId = request.ParentId.Value > 0 ? request.ParentId : null;

            if (request.EpicName != null)
                workItem.EpicName = request.EpicName;

            if (request.EpicColor != null)
                workItem.EpicColor = request.EpicColor;

            if (request.RaisedBuild != null)
                workItem.RaisedBuild = request.RaisedBuild;

            if (request.FixedBuild != null)
                workItem.FixedBuild = request.FixedBuild;

            // Handle unassign or assign: null or <= 0 unassigns, > 0 assigns
            if (request.AssignedToUserId.HasValue)
                workItem.AssignedToUserId = request.AssignedToUserId.Value > 0 ? request.AssignedToUserId : null;

            // Marketing Team and an individual assignee are mutually exclusive.
            if (request.AssignedToUserId > 0 && string.Equals(workItem.Team, ProjectService.MarketingTeamName, StringComparison.OrdinalIgnoreCase)
                && request.Team == null)
                workItem.Team = null;
            else if (string.Equals(request.Team?.Trim(), ProjectService.MarketingTeamName, StringComparison.OrdinalIgnoreCase)
                && !(request.AssignedToUserId > 0))
                workItem.AssignedToUserId = null;

            if (request.AttachmentUrls != null)
                workItem.AttachmentUrls = string.IsNullOrWhiteSpace(request.AttachmentUrls) ? null : request.AttachmentUrls.Trim();

            if (request.FixedBillNumber != null)
                workItem.FixedBillNumber = request.FixedBillNumber;

            if (request.RaisedBillNumber != null)
                workItem.RaisedBillNumber = request.RaisedBillNumber;

            if (request.DeveloperBillLock)
                workItem.DeveloperBillLock = request.DeveloperBillLock;

            workItem.UpdatedAt = DateTime.UtcNow;

            await workItemRepo.SaveAsync();

            // ?? Write audit trail for every changed field ??
            var newValues = new Dictionary<string, string?>
            {
                { "Title", workItem.Title },
                { "Description", workItem.Description },
                { "Priority", workItem.Priority },
                { "Status", workItem.Status },
                { "ModuleId", workItem.ModuleId?.ToString() },
                { "StartDate", workItem.StartDate?.ToString("dd/MM/yyyy") },
                { "DueDate", workItem.DueDate?.ToString("dd/MM/yyyy") },
                { "Labels", workItem.Labels },
                { "Team", workItem.Team },
                { "ParentId", workItem.ParentId?.ToString() },
                { "EpicName", workItem.EpicName },
                { "EpicColor", workItem.EpicColor },
                { "RaisedBuild", workItem.RaisedBuild },
                { "FixedBuild", workItem.FixedBuild },
                { "AssignedToUserId", workItem.AssignedToUserId?.ToString() },
                { "AttachmentUrls", workItem.AttachmentUrls },
                { "FixedBillNumber", workItem.FixedBillNumber },
                { "RaisedBillNumber", workItem.RaisedBillNumber }
            };

            var activityRepo = HttpContext.RequestServices.GetRequiredService<IRepository<WorkItemActivityLog>>();
            foreach (var field in oldValues.Keys)
            {
                var oldVal = oldValues[field];
                var newVal = newValues[field];

                if ((oldVal ?? "") != (newVal ?? ""))
                {
                    await activityRepo.AddAsync(new WorkItemActivityLog
                    {
                        WorkItemId = workItem.Id,
                        Action = "FieldChanged",
                        FieldName = field,
                        OldValue = oldVal ?? "",
                        NewValue = newVal ?? "",
                        ByUserId = userId,
                        Timestamp = DateTime.UtcNow
                    });
                }
            }
            await activityRepo.SaveAsync();

            var bugRepo = HttpContext.RequestServices.GetRequiredService<IRepository<Bug>>();
            var bug = await bugRepo.GetAsync(b => b.WorkItemId == workItemId);
            if (bug != null)
            {
                bug.Title = workItem.Title;
                bug.Description = workItem.Description;
                bug.Severity = request.Severity ?? bug.Severity;
                bug.IssueType = request.IssueType ?? bug.IssueType;
                bug.RaisedBuild = request.RaisedBuild;
                bug.FixedBuild = request.FixedBuild;
                bug.UpdatedAt = DateTime.UtcNow;
                await bugRepo.SaveAsync();
            }
            else if (!string.IsNullOrEmpty(request.RaisedBuild) || !string.IsNullOrEmpty(request.FixedBuild))
            {
                bug = new Bug
                {
                    BugNumber = workItem.WorkNumber,
                    Title = workItem.Title,
                    Description = workItem.Description,
                    Status = "New",
                    WorkItemId = workItem.Id,
                    RaisedByUserId = userId,
                    AssignedToUserId = workItem.AssignedToUserId,
                    Severity = request.Severity ?? "3",
                    IssueType = request.IssueType ?? "New",
                    RaisedBuild = request.RaisedBuild,
                    FixedBuild = request.FixedBuild,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                };
                await bugRepo.AddAsync(bug);
                await bugRepo.SaveAsync();
            }

            var result = await _projectService.GetWorkItemByIdAsync(workItemId);
            return Ok(ApiResponse<WorkItemResponseDto>.SuccessResponse(result!, "Task updated successfully"));
        }

        [HttpPut("workitems/{workItemId}/description")]
        [Authorize(Roles = "Employee,ProductManager")]
        public async Task<IActionResult> UpdateWorkItemDescription(
            int workItemId,
            [FromBody] UpdateWorkItemDescriptionRequestDto request,
            [FromServices] IRepository<WorkItem> workItemRepo,
            [FromServices] IRepository<WorkItemActivityLog> activityRepo)
        {
            var userId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var userRole = User.FindFirstValue(ClaimTypes.Role) ?? "Employee";

            var workItem = await workItemRepo.GetAsync(w => w.Id == workItemId);
            if (workItem == null)
                return NotFound(ApiResponse<string>.FailureResponse("Task not found"));

            if (userRole != "ProductManager")
            {
                var dbContext = HttpContext.RequestServices.GetRequiredService<AppDbContext>();
                var isMember = (workItem.AssignedToUserId == userId || workItem.CreatedByUserId == userId) ||
                    await dbContext.Projects
                        .Where(p => p.Id == workItem.ProjectId)
                        .AnyAsync(p => p.AssignedEmployees.Any(e => e.Id == userId));

                if (!isMember)
                    return StatusCode(403, ApiResponse<string>.FailureResponse("You must be a member of this project to edit tasks"));
            }

            var oldDesc = workItem.Description;
            var newDesc = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();

            workItem.Description = newDesc;
            workItem.UpdatedAt = DateTime.UtcNow;
            await workItemRepo.SaveAsync();

            if ((oldDesc ?? "") != (newDesc ?? ""))
            {
                await activityRepo.AddAsync(new WorkItemActivityLog
                {
                    WorkItemId = workItem.Id,
                    Action = "FieldChanged",
                    FieldName = "Description",
                    OldValue = oldDesc ?? "",
                    NewValue = newDesc ?? "",
                    ByUserId = userId,
                    Timestamp = DateTime.UtcNow
                });
                await activityRepo.SaveAsync();
            }

            // Sync with bug if linked
            var bugRepo = HttpContext.RequestServices.GetRequiredService<IRepository<Bug>>();
            var bug = await bugRepo.GetAsync(b => b.WorkItemId == workItemId);
            if (bug != null)
            {
                bug.Description = newDesc;
                bug.UpdatedAt = DateTime.UtcNow;
                await bugRepo.SaveAsync();
            }

            var result = await _projectService.GetWorkItemByIdAsync(workItemId);
            return Ok(ApiResponse<WorkItemResponseDto>.SuccessResponse(result!, "Description updated successfully"));
        }

        [HttpPut("workitems/{workItemId}/labels")]
        [Authorize(Roles = "Employee,ProductManager")]
        public async Task<IActionResult> UpdateWorkItemLabels(
            int workItemId,
            [FromBody] UpdateWorkItemLabelsRequestDto request,
            [FromServices] IRepository<WorkItem> workItemRepo,
            [FromServices] IRepository<WorkItemActivityLog> activityRepo)
        {
            var userId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var userRole = User.FindFirstValue(ClaimTypes.Role) ?? "Employee";

            var workItem = await workItemRepo.GetAsync(w => w.Id == workItemId);
            if (workItem == null)
                return NotFound(ApiResponse<string>.FailureResponse("Task not found"));

            if (userRole != "ProductManager")
            {
                var dbContext = HttpContext.RequestServices.GetRequiredService<AppDbContext>();
                var isMember = (workItem.AssignedToUserId == userId || workItem.CreatedByUserId == userId) ||
                    await dbContext.Projects
                        .Where(p => p.Id == workItem.ProjectId)
                        .AnyAsync(p => p.AssignedEmployees.Any(e => e.Id == userId));

                if (!isMember)
                    return StatusCode(403, ApiResponse<string>.FailureResponse("You must be a member of this project to edit tasks"));
            }

            var oldLabels = workItem.Labels;
            var newLabels = string.IsNullOrWhiteSpace(request.Labels) ? null : request.Labels.Trim();
            if (newLabels != null && newLabels.Length > 200)
                return BadRequest(ApiResponse<string>.FailureResponse("Labels must be 200 characters or fewer"));

            workItem.Labels = newLabels;
            workItem.UpdatedAt = DateTime.UtcNow;
            await workItemRepo.SaveAsync();

            if ((oldLabels ?? "") != (newLabels ?? ""))
            {
                await activityRepo.AddAsync(new WorkItemActivityLog
                {
                    WorkItemId = workItem.Id,
                    Action = "FieldChanged",
                    FieldName = "Labels",
                    OldValue = oldLabels ?? "",
                    NewValue = newLabels ?? "",
                    ByUserId = userId,
                    Timestamp = DateTime.UtcNow
                });
                await activityRepo.SaveAsync();
            }

            var result = await _projectService.GetWorkItemByIdAsync(workItemId);
            return Ok(ApiResponse<WorkItemResponseDto>.SuccessResponse(result!, "Labels updated successfully"));
        }

        [HttpPost("workitems/{workItemId}/attachments")]
        [Authorize(Roles = "Employee,ProductManager")]
        public async Task<IActionResult> AddWorkItemAttachment(
            int workItemId,
            IFormFile file,
            [FromServices] IRepository<WorkItem> workItemRepo,
            [FromServices] IRepository<WorkItemActivityLog> activityRepo)
        {
            if (file == null || file.Length == 0)
                return BadRequest(ApiResponse<string>.FailureResponse("No file selected"));

            var userId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var userRole = User.FindFirstValue(ClaimTypes.Role) ?? "Employee";

            var workItem = await workItemRepo.GetAsync(w => w.Id == workItemId);
            if (workItem == null)
                return NotFound(ApiResponse<string>.FailureResponse("Task not found"));

            if (userRole != "ProductManager")
            {
                var dbContext = HttpContext.RequestServices.GetRequiredService<AppDbContext>();
                var isMember = (workItem.AssignedToUserId == userId || workItem.CreatedByUserId == userId) ||
                    await dbContext.Projects
                        .Where(p => p.Id == workItem.ProjectId)
                        .AnyAsync(p => p.AssignedEmployees.Any(e => e.Id == userId));

                if (!isMember)
                    return StatusCode(403, ApiResponse<string>.FailureResponse("You must be a member of this project to attach files"));
            }

            var fileUrl = await _fileService.UploadScreenshotAsync(file);

            var existingUrls = string.IsNullOrEmpty(workItem.AttachmentUrls)
                ? new List<string>()
                : workItem.AttachmentUrls.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(u => u.Trim()).ToList();

            existingUrls.Add(fileUrl);
            workItem.AttachmentUrls = string.Join(",", existingUrls);
            workItem.UpdatedAt = DateTime.UtcNow;

            await workItemRepo.SaveAsync();

            await activityRepo.AddAsync(new WorkItemActivityLog
            {
                WorkItemId = workItem.Id,
                Action = "AttachmentAdded",
                FieldName = "AttachmentUrls",
                OldValue = "",
                NewValue = fileUrl,
                ByUserId = userId,
                Timestamp = DateTime.UtcNow
            });
            await activityRepo.SaveAsync();

            var result = await _projectService.GetWorkItemByIdAsync(workItemId);
            return Ok(ApiResponse<WorkItemResponseDto>.SuccessResponse(result!, "Attachment added successfully"));
        }

        [HttpDelete("workitems/{workItemId}/attachments")]
        [Authorize(Roles = "Employee,ProductManager")]
        public async Task<IActionResult> DeleteWorkItemAttachment(
            int workItemId,
            [FromQuery] string fileUrl,
            [FromServices] IRepository<WorkItem> workItemRepo,
            [FromServices] IRepository<WorkItemActivityLog> activityRepo)
        {
            if (string.IsNullOrWhiteSpace(fileUrl))
                return BadRequest(ApiResponse<string>.FailureResponse("File URL is required"));

            var userId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var userRole = User.FindFirstValue(ClaimTypes.Role) ?? "Employee";

            var workItem = await workItemRepo.GetAsync(w => w.Id == workItemId);
            if (workItem == null)
                return NotFound(ApiResponse<string>.FailureResponse("Task not found"));

            if (userRole != "ProductManager")
            {
                var dbContext = HttpContext.RequestServices.GetRequiredService<AppDbContext>();
                var isMember = (workItem.AssignedToUserId == userId || workItem.CreatedByUserId == userId) ||
                    await dbContext.Projects
                        .Where(p => p.Id == workItem.ProjectId)
                        .AnyAsync(p => p.AssignedEmployees.Any(e => e.Id == userId));

                if (!isMember)
                    return StatusCode(403, ApiResponse<string>.FailureResponse("You must be a member of this project to delete attachments"));
            }

            if (!string.IsNullOrEmpty(workItem.AttachmentUrls))
            {
                var list = workItem.AttachmentUrls
                    .Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Select(u => u.Trim())
                    .Where(u => !u.Equals(fileUrl.Trim(), StringComparison.OrdinalIgnoreCase))
                    .ToList();

                workItem.AttachmentUrls = list.Count > 0 ? string.Join(",", list) : null;
                workItem.UpdatedAt = DateTime.UtcNow;
                await workItemRepo.SaveAsync();

                await activityRepo.AddAsync(new WorkItemActivityLog
                {
                    WorkItemId = workItem.Id,
                    Action = "AttachmentRemoved",
                    FieldName = "AttachmentUrls",
                    OldValue = fileUrl,
                    NewValue = "",
                    ByUserId = userId,
                    Timestamp = DateTime.UtcNow
                });
                await activityRepo.SaveAsync();
            }

            var result = await _projectService.GetWorkItemByIdAsync(workItemId);
            return Ok(ApiResponse<WorkItemResponseDto>.SuccessResponse(result!, "Attachment deleted successfully"));
        }

        [HttpDelete("workitems/{workItemId}")]
        [Authorize(Roles = "Employee,ProductManager")]
        public async Task<IActionResult> DeleteWorkItem(int workItemId, [FromServices] IRepository<WorkItem> workItemRepo)
        {
            var userId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var userRole = User.FindFirstValue(ClaimTypes.Role) ?? "Employee";

            var workItem = await workItemRepo.GetAsync(w => w.Id == workItemId);
            if (workItem == null)
                return NotFound(ApiResponse<string>.FailureResponse("Task not found"));


            if (userRole != "ProductManager")
            {
                var dbContext = HttpContext.RequestServices.GetRequiredService<AppDbContext>();
                var isMember = await dbContext.Projects
                    .Where(p => p.Id == workItem.ProjectId)
                    .AnyAsync(p => p.AssignedEmployees.Any(e => e.Id == userId));

                if (!isMember)
                    return StatusCode(403, ApiResponse<string>.FailureResponse("You must be a member of this project to delete tasks"));
            }

            // Delete attachment files from storage before removing DB record
            // Delete attachment files from storage before removing DB record
            if (!string.IsNullOrEmpty(workItem.AttachmentUrls))
            {
                var urls = workItem.AttachmentUrls.Split(',', StringSplitOptions.RemoveEmptyEntries);
                foreach (var url in urls)
                {
                    try
                    {
                        _fileService.DeleteScreenshot(url.Trim());
                    }
                    catch (Exception) { }
                }
            }

            // If Bug-type, also delete the Bug's screenshot file from storage
            // (Bug DB record will auto-delete via Cascade, but file won't)
            if (workItem.WorkType != null && workItem.WorkType.Equals("Bug", StringComparison.OrdinalIgnoreCase))
            {
                var bugs = await _bugService.GetBugsByWorkItemAsync(workItem.Id);
                foreach (var bug in bugs)
                {
                    if (!string.IsNullOrEmpty(bug.ScreenshotUrl))
                    {
                        try
                        {
                            _fileService.DeleteScreenshot(bug.ScreenshotUrl);
                        }
                        catch (Exception) { }
                    }
                }
            }

            workItemRepo.Remove(workItem);
            await workItemRepo.SaveAsync();

            return Ok(ApiResponse<string>.SuccessResponse("Deleted", "Task deleted successfully"));
        }

        // ==================== COMMENTS ====================

        [HttpPost("workitems/comments")]
        [Authorize(Roles = "Employee,ProductManager")]
        public async Task<IActionResult> AddComment([FromBody] CreateCommentRequestDto request)
        {
            if (string.IsNullOrEmpty(request.Message))
                return BadRequest(ApiResponse<string>.FailureResponse("Message is required"));

            var userId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var result = await _commentService.AddCommentAsync(request, userId);
            return Ok(ApiResponse<CommentResponseDto>.SuccessResponse(result, "Comment added successfully"));
        }

        [HttpGet("workitems/{workItemId}/comments")]
        [Authorize(Roles = "Employee,ProductManager")]
        public async Task<IActionResult> GetCommentsByWorkItem(int workItemId)
        {
            var isProductManager = User.IsInRole("ProductManager");
            var result = await _commentService.GetCommentsByWorkItemAsync(workItemId, isProductManager);
            return Ok(ApiResponse<List<CommentResponseDto>>.SuccessResponse(result, "Comments fetched successfully"));
        }

        /// <summary>Looks a work item up by its issue number (e.g. PRJ-014-002), so the details page can use it in the URL.</summary>
        [HttpGet("workitems/by-number/{workNumber}")]
        [Authorize(Roles = "Employee,ProductManager")]
        public async Task<IActionResult> GetWorkItemByNumber(string workNumber, [FromServices] IRepository<WorkItem> workItemRepo)
        {
            var key = (workNumber ?? string.Empty).Trim().ToLower();
            var id = await workItemRepo.Query()
                .Where(w => w.WorkNumber.ToLower() == key)
                .Select(w => (int?)w.Id)
                .FirstOrDefaultAsync();
            if (id == null)
                return NotFound(ApiResponse<string>.FailureResponse("WorkItem not found"));

            var result = await _projectService.GetWorkItemByIdAsync(id.Value);
            if (result == null)
                return NotFound(ApiResponse<string>.FailureResponse("WorkItem not found"));

            return Ok(ApiResponse<WorkItemResponseDto>.SuccessResponse(result, "WorkItem fetched successfully"));
        }

        [HttpGet("workitems/{workItemId}")]
        [Authorize(Roles = "Employee,ProductManager")]
        public async Task<IActionResult> GetWorkItemById(int workItemId)
        {
            var result = await _projectService.GetWorkItemByIdAsync(workItemId);
            if (result == null)
                return NotFound(ApiResponse<string>.FailureResponse("WorkItem not found"));

            return Ok(ApiResponse<WorkItemResponseDto>.SuccessResponse(result, "WorkItem fetched successfully"));
        }

        // ==================== EMPLOYEES MANAGEMENT ====================

        [HttpGet("employees")]
        [Authorize(Roles = "ProductManager")]
        public async Task<IActionResult> GetAllEmployeesFull()
        {
            var result = await _projectService.GetAllEmployeesFullAsync();
            return Ok(ApiResponse<List<EmployeeFullDto>>.SuccessResponse(result, "Employees fetched successfully"));
        }

        [HttpPut("employees/{userId}/deactivate")]
        [Authorize(Roles = "ProductManager")]
        public async Task<IActionResult> DeactivateEmployee(int userId)
        {
            var result = await _authService.DeactivateEmployeeAsync(userId);
            if (!result)
                return NotFound(ApiResponse<string>.FailureResponse("Employee not found"));

            return Ok(ApiResponse<string>.SuccessResponse("Deactivated", "Employee deactivated successfully"));
        }

        [HttpPost("employees/{userId}/reset-password")]
        [Authorize(Roles = "ProductManager")]
        public async Task<IActionResult> AdminResetPassword(int userId, [FromBody] AdminResetPasswordRequestDto request)
        {
            if (string.IsNullOrEmpty(request.NewPassword))
            {
                return BadRequest(ApiResponse<string>.FailureResponse("New password is required"));
            }

            var success = await _authService.AdminResetPasswordAsync(userId, request.NewPassword);
            if (!success)
            {
                return NotFound(ApiResponse<string>.FailureResponse("Employee not found"));
            }

            return Ok(ApiResponse<string>.SuccessResponse("Success", "Employee password reset successfully"));
        }

        [HttpPut("employees/{userId}/update-email")]
        [Authorize(Roles = "ProductManager")]
        public async Task<IActionResult> AdminUpdateEmail(int userId, [FromBody] AdminUpdateEmailRequestDto request, [FromServices] IRepository<User> userRepo)
        {
            if (string.IsNullOrEmpty(request.NewEmail))
                return BadRequest(ApiResponse<string>.FailureResponse("New email is required"));

            var emailLower = request.NewEmail.Trim().ToLower();

            // Check duplicate email
            var existing = await userRepo.GetAsync(u => u.Email.ToLower() == emailLower && u.Id != userId);
            if (existing != null)
                return Conflict(ApiResponse<string>.FailureResponse("This email is already in use by another user"));

            var user = await userRepo.GetAsync(u => u.Id == userId);
            if (user == null)
                return NotFound(ApiResponse<string>.FailureResponse("Employee not found"));

            user.Email = emailLower;
            await userRepo.SaveAsync();

            return Ok(ApiResponse<string>.SuccessResponse(emailLower, "Email updated successfully"));
        }

        [HttpDelete("{projectId}")]
        [Authorize(Roles = "ProductManager")]
        public async Task<IActionResult> DeleteProject(int projectId)
        {
            var result = await _projectService.DeleteProjectAsync(projectId);
            if (!result)
                return NotFound(ApiResponse<string>.FailureResponse("Project not found"));

            return Ok(ApiResponse<string>.SuccessResponse("Deleted", "Project deleted successfully"));
        }

        // ==================== PERSONAL NOTES ====================

        [HttpGet("personalnotes")]
        public async Task<IActionResult> GetPersonalNotes([FromQuery] string? date, [FromServices] AppDbContext context)
        {
            var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier);
            if (userIdClaim == null) return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized."));
            int userId = int.Parse(userIdClaim.Value);

            var query = context.PersonalNotes
                .Include(n => n.AssignedTo)
                .Include(n => n.User)
                .Where(n => n.UserId == userId || n.AssignedToUserId == userId);

            if (!string.IsNullOrEmpty(date) && DateTime.TryParse(date, out var parsedDate))
            {
                var targetDateUtc = parsedDate.Date.ToUniversalTime();
                query = query.Where(n => n.NoteDate.Date == targetDateUtc.Date);
            }

            var notes = await query
                .OrderBy(n => n.Priority == "critical" ? 1 :
                              n.Priority == "high" ? 2 :
                              n.Priority == "medium" ? 3 : 4)
                .ThenBy(n => n.NoteDate)
                .ThenBy(n => n.CreatedAt)
                .Select(n => new PersonalNoteDto
                {
                    Id = n.Id,
                    Content = n.Content,
                    CreatedAt = n.CreatedAt,
                    NoteDate = n.NoteDate,
                    Priority = n.Priority,
                    AssignedToUserId = n.AssignedToUserId,
                    AssignedToUserName = n.AssignedTo != null ? n.AssignedTo.Name : null,
                    CreatorUserId = n.UserId,
                    CreatorUserName = n.User != null ? n.User.Name : null,
                    IsNew = n.AssignedToUserId == userId && n.UserId != userId && !n.AssigneeSeen
                })
                .ToListAsync();

            return Ok(ApiResponse<List<PersonalNoteDto>>.SuccessResponse(notes, "Personal notes fetched successfully."));
        }

        /// <summary>Notes other people assigned to me that I have not opened yet. Drives the My Notes badge in the sidebar.</summary>
        [HttpGet("personalnotes/unread-count")]
        public async Task<IActionResult> GetPersonalNotesUnreadCount([FromServices] AppDbContext context)
        {
            var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier);
            if (userIdClaim == null) return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized."));
            int userId = int.Parse(userIdClaim.Value);

            var count = await context.PersonalNotes
                .CountAsync(n => n.AssignedToUserId == userId && n.UserId != userId && !n.AssigneeSeen);
            return Ok(ApiResponse<int>.SuccessResponse(count, "Unread notes count fetched successfully."));
        }

        /// <summary>Call when the user opens My Notes: clears the badge for notes assigned to them.</summary>
        [HttpPost("personalnotes/mark-seen")]
        public async Task<IActionResult> MarkPersonalNotesSeen([FromServices] AppDbContext context)
        {
            var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier);
            if (userIdClaim == null) return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized."));
            int userId = int.Parse(userIdClaim.Value);

            var unseen = await context.PersonalNotes
                .Where(n => n.AssignedToUserId == userId && !n.AssigneeSeen)
                .ToListAsync();
            foreach (var n in unseen) n.AssigneeSeen = true;
            await context.SaveChangesAsync();
            return Ok(ApiResponse<int>.SuccessResponse(unseen.Count, "Notes marked as seen."));
        }

        /// <summary>
        /// Tells the assignee (bell notification + unread badge) that a note was assigned to them.
        /// The bell lives in the Workspace feature; when that is off, only the badge works. Never fails the note save.
        /// </summary>
        private async Task NotifyNoteAssigneeAsync(PersonalNote note, int actorId)
        {
            try
            {
                var notifications = HttpContext.RequestServices.GetService<Workspace.Services.INotificationService>();
                var wsDb = HttpContext.RequestServices.GetService<Workspace.Data.WorkspaceDbContext>();
                if (notifications == null || wsDb == null || note.AssignedToUserId == null) return;

                var actorName = User.Identity?.Name ?? "Someone";
                var preview = note.Content.Length > 80 ? note.Content[..80] + "…" : note.Content;
                notifications.Queue([note.AssignedToUserId.Value], "note_assigned",
                    $"{actorName} assigned you a note: \"{preview}\"", "/notes");
                await wsDb.SaveChangesAsync();
            }
            catch { /* notification is best-effort */ }
        }

        [HttpPost("personalnotes")]
        public async Task<IActionResult> CreatePersonalNote([FromBody] CreatePersonalNoteRequest request, [FromServices] AppDbContext context)
        {
            if (string.IsNullOrWhiteSpace(request.Content))
            {
                return BadRequest(ApiResponse<object>.FailureResponse("Note content cannot be empty."));
            }

            var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier);
            if (userIdClaim == null) return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized."));
            int userId = int.Parse(userIdClaim.Value);

            var noteDate = request.NoteDate ?? DateTime.UtcNow.Date;
            var priority = request.Priority ?? "medium";

            var validPriorities = new[] { "low", "medium", "high", "critical" };
            if (!validPriorities.Contains(priority.ToLower()))
            {
                priority = "medium";
            }

            var note = new PersonalNote
            {
                UserId = userId,
                Content = request.Content,
                CreatedAt = DateTime.UtcNow,
                NoteDate = noteDate.Date.ToUniversalTime(),
                Priority = priority.ToLower(),
                AssignedToUserId = request.AssignedToUserId
            };

            var assignedToOther = note.AssignedToUserId.HasValue && note.AssignedToUserId.Value != userId;
            if (assignedToOther)
            {
                if (!await context.Users.AnyAsync(u => u.Id == note.AssignedToUserId!.Value && u.IsActive))
                    return BadRequest(ApiResponse<object>.FailureResponse("Assigned user not found."));
                note.AssigneeSeen = false;
            }

            context.PersonalNotes.Add(note);
            await context.SaveChangesAsync();
            if (assignedToOther) await NotifyNoteAssigneeAsync(note, userId);

            // Load assignee name if set
            string? assignedToName = null;
            if (note.AssignedToUserId.HasValue)
            {
                var assignedUser = await context.Users.FindAsync(note.AssignedToUserId.Value);
                assignedToName = assignedUser?.Name;
            }

            var creatorUser = await context.Users.FindAsync(note.UserId);
            var dto = new PersonalNoteDto
            {
                Id = note.Id,
                Content = note.Content,
                CreatedAt = note.CreatedAt,
                NoteDate = note.NoteDate,
                Priority = note.Priority,
                AssignedToUserId = note.AssignedToUserId,
                AssignedToUserName = assignedToName,
                CreatorUserId = note.UserId,
                CreatorUserName = creatorUser?.Name
            };

            return Ok(ApiResponse<PersonalNoteDto>.SuccessResponse(dto, "Personal note created successfully."));
        }

        [HttpPut("personalnotes/{id}")]
        public async Task<IActionResult> UpdatePersonalNote(int id, [FromBody] CreatePersonalNoteRequest request, [FromServices] AppDbContext context)
        {
            if (string.IsNullOrWhiteSpace(request.Content))
            {
                return BadRequest(ApiResponse<object>.FailureResponse("Note content cannot be empty."));
            }

            var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier);
            if (userIdClaim == null) return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized."));
            int userId = int.Parse(userIdClaim.Value);

            var note = await context.PersonalNotes.FirstOrDefaultAsync(n => n.Id == id && n.UserId == userId);
            if (note == null)
            {
                return NotFound(ApiResponse<object>.FailureResponse("Note not found."));
            }

            var noteDate = request.NoteDate ?? note.NoteDate;
            var priority = request.Priority ?? note.Priority;

            var validPriorities = new[] { "low", "medium", "high", "critical" };
            if (!validPriorities.Contains(priority.ToLower()))
            {
                priority = "medium";
            }

            note.Content = request.Content;
            note.NoteDate = noteDate.Date.ToUniversalTime();
            note.Priority = priority.ToLower();
            var previousAssignee = note.AssignedToUserId;
            note.AssignedToUserId = request.AssignedToUserId;

            var newlyAssignedToOther = note.AssignedToUserId.HasValue
                && note.AssignedToUserId.Value != userId
                && note.AssignedToUserId != previousAssignee;
            if (newlyAssignedToOther)
            {
                if (!await context.Users.AnyAsync(u => u.Id == note.AssignedToUserId!.Value && u.IsActive))
                    return BadRequest(ApiResponse<object>.FailureResponse("Assigned user not found."));
                note.AssigneeSeen = false;
            }

            await context.SaveChangesAsync();
            if (newlyAssignedToOther) await NotifyNoteAssigneeAsync(note, userId);

            // Load assignee name if set
            string? assignedToName = null;
            if (note.AssignedToUserId.HasValue)
            {
                var assignedUser = await context.Users.FindAsync(note.AssignedToUserId.Value);
                assignedToName = assignedUser?.Name;
            }

            var creatorUserObj = await context.Users.FindAsync(note.UserId);
            var dtoUpdate = new PersonalNoteDto
            {
                Id = note.Id,
                Content = note.Content,
                CreatedAt = note.CreatedAt,
                NoteDate = note.NoteDate,
                Priority = note.Priority,
                AssignedToUserId = note.AssignedToUserId,
                AssignedToUserName = assignedToName,
                CreatorUserId = note.UserId,
                CreatorUserName = creatorUserObj?.Name
            };

            return Ok(ApiResponse<PersonalNoteDto>.SuccessResponse(dtoUpdate, "Personal note updated successfully."));
        }

        [HttpDelete("personalnotes/{id}")]
        public async Task<IActionResult> DeletePersonalNote(int id, [FromServices] AppDbContext context)
        {
            var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier);
            if (userIdClaim == null) return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized."));
            int userId = int.Parse(userIdClaim.Value);

            var note = await context.PersonalNotes.FirstOrDefaultAsync(n => n.Id == id && n.UserId == userId);
            if (note == null)
            {
                return NotFound(ApiResponse<object>.FailureResponse("Note not found."));
            }

            context.PersonalNotes.Remove(note);
            await context.SaveChangesAsync();

            return Ok(ApiResponse<string>.SuccessResponse("Note deleted successfully."));
        }

        // ==================== HIERARCHY MANAGEMENT (CLIENT - PRODUCT - MODULE) ====================

        [HttpGet("clients")]
        public async Task<IActionResult> GetClients([FromQuery] int? productId, [FromServices] IRepository<Client> clientRepo)
        {
            var query = clientRepo.Query().Include(c => c.Product).AsQueryable();
            if (productId.HasValue && productId.Value > 0)
            {
                query = query.Where(c => c.ProductId == productId.Value);
            }

            var clients = await query
                .OrderBy(c => c.Name)
                .Select(c => new ClientDto
                {
                    Id = c.Id,
                    ClientNumber = c.ClientNumber,
                    Name = c.Name,
                    Description = c.Description,
                    ProductId = c.ProductId,
                    ProductName = c.Product != null ? c.Product.Name : null,
                    CreatedAt = c.CreatedAt
                })
                .ToListAsync();

            return Ok(ApiResponse<List<ClientDto>>.SuccessResponse(clients, "Clients fetched successfully"));
        }

        [HttpGet("products/{productId}/clients")]
        public async Task<IActionResult> GetClientsByProduct(int productId, [FromServices] IRepository<Client> clientRepo)
        {
            var clients = await clientRepo.Query()
                .Include(c => c.Product)
                .Where(c => c.ProductId == productId)
                .OrderBy(c => c.Name)
                .Select(c => new ClientDto
                {
                    Id = c.Id,
                    ClientNumber = c.ClientNumber,
                    Name = c.Name,
                    Description = c.Description,
                    ProductId = c.ProductId,
                    ProductName = c.Product != null ? c.Product.Name : null,
                    CreatedAt = c.CreatedAt
                })
                .ToListAsync();

            return Ok(ApiResponse<List<ClientDto>>.SuccessResponse(clients, "Clients fetched successfully"));
        }

        [HttpPost("clients")]
        [Authorize(Roles = "ProductManager")]
        public async Task<IActionResult> CreateClient([FromBody] CreateClientRequestDto request, [FromServices] IRepository<Client> clientRepo)
        {
            if (string.IsNullOrWhiteSpace(request.Name))
                return BadRequest(ApiResponse<string>.FailureResponse("Client name is required"));

            const int maxRetries = 10;
            for (int attempt = 0; attempt < maxRetries; attempt++)
            {
                var existingNumbers = await clientRepo.Query().Select(c => c.ClientNumber).ToListAsync();
                var clientNumber = SequenceHelper.GenerateNextNumber(existingNumbers, "CLT");

                var client = new Client
                {
                    ClientNumber = clientNumber,
                    Name = request.Name.Trim(),
                    Description = request.Description?.Trim(),
                    ProductId = request.ProductId,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                };

                try
                {
                    await clientRepo.AddAsync(client);
                    await clientRepo.SaveAsync();

                    var created = await clientRepo.Query().Include(c => c.Product).FirstOrDefaultAsync(c => c.Id == client.Id);

                    var dto = new ClientDto
                    {
                        Id = client.Id,
                        ClientNumber = client.ClientNumber,
                        Name = client.Name,
                        Description = client.Description,
                        ProductId = client.ProductId,
                        ProductName = created?.Product?.Name,
                        CreatedAt = client.CreatedAt
                    };

                    return Ok(ApiResponse<ClientDto>.SuccessResponse(dto, "Client created successfully"));
                }
                catch (DbUpdateException) when (attempt < maxRetries - 1)
                {
                    clientRepo.Detach(client);
                }
            }

            return StatusCode(500, ApiResponse<string>.FailureResponse("Failed to generate a unique client code. Please try again."));
        }

        [HttpGet("products")]
        public async Task<IActionResult> GetAllProducts([FromServices] IRepository<Product> productRepo)
        {
            var products = await productRepo.Query()
                .Include(p => p.Project)
                .OrderBy(p => p.Name)
                .Select(p => new ProductDto
                {
                    Id = p.Id,
                    ProductNumber = p.ProductNumber,
                    Name = p.Name,
                    Description = p.Description,
                    ProjectId = p.ProjectId,
                    ProjectName = p.Project != null ? p.Project.Name : string.Empty,
                    CreatedByUserId = p.CreatedByUserId,
                    CreatedByName = p.CreatedBy != null ? p.CreatedBy.Name : null,
                    CreatedAt = p.CreatedAt
                })
                .ToListAsync();

            return Ok(ApiResponse<List<ProductDto>>.SuccessResponse(products, "Products fetched successfully"));
        }

        [HttpGet("{projectId}/products")]
        public async Task<IActionResult> GetProducts(int projectId, [FromServices] IRepository<Product> productRepo)
        {
            var products = await productRepo.Query()
                .Include(p => p.Project)
                .Where(p => p.ProjectId == projectId)
                .OrderBy(p => p.Name)
                .Select(p => new ProductDto
                {
                    Id = p.Id,
                    ProductNumber = p.ProductNumber,
                    Name = p.Name,
                    Description = p.Description,
                    ProjectId = p.ProjectId,
                    ProjectName = p.Project != null ? p.Project.Name : string.Empty,
                    CreatedByUserId = p.CreatedByUserId,
                    CreatedByName = p.CreatedBy != null ? p.CreatedBy.Name : null,
                    CreatedAt = p.CreatedAt
                })
                .ToListAsync();

            return Ok(ApiResponse<List<ProductDto>>.SuccessResponse(products, "Products fetched successfully"));
        }

        [HttpPost("products")]
        [Authorize(Roles = "ProductManager")]
        public async Task<IActionResult> CreateProduct([FromBody] CreateProductRequestDto request, [FromServices] IRepository<Product> productRepo, [FromServices] IRepository<Project> projectRepo)
        {
            if (string.IsNullOrWhiteSpace(request.Name))
                return BadRequest(ApiResponse<string>.FailureResponse("Product name is required"));

            if (request.ProjectId.HasValue && request.ProjectId.Value > 0)
            {
                var projectExists = await projectRepo.Query().AnyAsync(p => p.Id == request.ProjectId.Value);
                if (!projectExists)
                    return NotFound(ApiResponse<string>.FailureResponse("Project not found"));
            }

            int? linkedProjectId = request.ProjectId.HasValue && request.ProjectId.Value > 0 ? request.ProjectId : null;
            if (!linkedProjectId.HasValue)
            {
                var existingPrjNumbers = await projectRepo.Query().Select(p => p.ProjectNumber).ToListAsync();
                var prjNumber = SequenceHelper.GenerateNextNumber(existingPrjNumbers, "PRJ");
                var currentUserIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
                var creatorUserId = !string.IsNullOrEmpty(currentUserIdClaim) ? int.Parse(currentUserIdClaim) : 1;
                var backingProject = new Project
                {
                    ProjectNumber = prjNumber,
                    Name = request.Name.Trim(),
                    Description = request.Description?.Trim(),
                    Status = "active",
                    CreatedByUserId = creatorUserId,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                };
                await projectRepo.AddAsync(backingProject);
                await projectRepo.SaveAsync();
                linkedProjectId = backingProject.Id;
            }

            const int maxRetries = 10;
            for (int attempt = 0; attempt < maxRetries; attempt++)
            {
                var existingNumbers = await productRepo.Query().Select(p => p.ProductNumber).ToListAsync();
                var productNumber = SequenceHelper.GenerateNextNumber(existingNumbers, "PRD");

                var product = new Product
                {
                    ProductNumber = productNumber,
                    Name = request.Name.Trim(),
                    Description = request.Description?.Trim(),
                    ProjectId = linkedProjectId,
                    CreatedByUserId = int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var productCreatorId) ? productCreatorId : null,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                };

                try
                {
                    await productRepo.AddAsync(product);
                    await productRepo.SaveAsync();

                    var created = await productRepo.Query()
                        .Include(p => p.Project)
                        .Include(p => p.CreatedBy)
                        .FirstOrDefaultAsync(p => p.Id == product.Id);

                    var dto = new ProductDto
                    {
                        Id = created!.Id,
                        ProductNumber = created.ProductNumber,
                        Name = created.Name,
                        Description = created.Description,
                        ProjectId = created.ProjectId,
                        ProjectName = created.Project?.Name ?? string.Empty,
                        CreatedByUserId = created.CreatedByUserId,
                        CreatedByName = created.CreatedBy?.Name,
                        CreatedAt = created.CreatedAt
                    };

                    return Ok(ApiResponse<ProductDto>.SuccessResponse(dto, "Product created successfully"));
                }
                catch (DbUpdateException) when (attempt < maxRetries - 1)
                {
                    productRepo.Detach(product);
                }
            }

            return StatusCode(500, ApiResponse<string>.FailureResponse("Failed to generate a unique product code. Please try again."));
        }

        [HttpGet("products/{productId}/modules")]
        public async Task<IActionResult> GetModules(int productId, [FromServices] IRepository<Module> moduleRepo)
        {
            var modules = await moduleRepo.Query()
                .Include(m => m.Product)
                .Where(m => m.ProductId == productId)
                .OrderBy(m => m.Name)
                .Select(m => new ModuleDto
                {
                    Id = m.Id,
                    ModuleNumber = m.ModuleNumber,
                    Name = m.Name,
                    Description = m.Description,
                    ProductId = m.ProductId,
                    ProductName = m.Product != null ? m.Product.Name : string.Empty,
                    CreatedAt = m.CreatedAt
                })
                .ToListAsync();

            return Ok(ApiResponse<List<ModuleDto>>.SuccessResponse(modules, "Modules fetched successfully"));
        }

        [HttpPost("modules")]
        [Authorize(Roles = "ProductManager")]
        public async Task<IActionResult> CreateModule([FromBody] CreateModuleRequestDto request, [FromServices] IRepository<Module> moduleRepo, [FromServices] IRepository<Product> productRepo)
        {
            if (string.IsNullOrWhiteSpace(request.Name))
                return BadRequest(ApiResponse<string>.FailureResponse("Module name is required"));

            var productExists = await productRepo.Query().AnyAsync(p => p.Id == request.ProductId);
            if (!productExists)
                return NotFound(ApiResponse<string>.FailureResponse("Product not found"));

            const int maxRetries = 10;
            for (int attempt = 0; attempt < maxRetries; attempt++)
            {
                var existingNumbers = await moduleRepo.Query().Select(m => m.ModuleNumber).ToListAsync();
                var moduleNumber = SequenceHelper.GenerateNextNumber(existingNumbers, "MDL");

                var module = new Module
                {
                    ModuleNumber = moduleNumber,
                    Name = request.Name.Trim(),
                    Description = request.Description?.Trim(),
                    ProductId = request.ProductId,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                };

                try
                {
                    await moduleRepo.AddAsync(module);
                    await moduleRepo.SaveAsync();

                    var created = await moduleRepo.Query()
                        .Include(m => m.Product)
                        .FirstOrDefaultAsync(m => m.Id == module.Id);

                    var dto = new ModuleDto
                    {
                        Id = created!.Id,
                        ModuleNumber = created.ModuleNumber,
                        Name = created.Name,
                        Description = created.Description,
                        ProductId = created.ProductId,
                        ProductName = created.Product != null ? created.Product.Name : string.Empty,
                        CreatedAt = created.CreatedAt
                    };

                    return Ok(ApiResponse<ModuleDto>.SuccessResponse(dto, "Module created successfully"));
                }
                catch (DbUpdateException) when (attempt < maxRetries - 1)
                {
                    moduleRepo.Detach(module);
                }
            }

            return StatusCode(500, ApiResponse<string>.FailureResponse("Failed to generate a unique module code. Please try again."));
        }

        [HttpGet("{projectId}/builds")]
        public async Task<IActionResult> GetBuilds(int projectId, [FromServices] IRepository<SoftwareBuild> buildRepo)
        {
            var builds = await buildRepo.Query()
                .Include(b => b.Project)
                .Where(b => b.ProjectId == projectId && b.IsActive)
                .OrderBy(b => b.CreatedAt)
                .Select(b => new SoftwareBuildDto
                {
                    Id = b.Id,
                    BuildNumber = b.BuildNumber,
                    ProjectId = b.ProjectId,
                    ProjectName = b.Project != null ? b.Project.Name : string.Empty,
                    IsActive = b.IsActive,
                    CreatedAt = b.CreatedAt
                })
                .ToListAsync();

            return Ok(ApiResponse<List<SoftwareBuildDto>>.SuccessResponse(builds, "Builds fetched successfully"));
        }

        [HttpPost("builds")]
        [Authorize(Roles = "ProductManager")]
        public async Task<IActionResult> CreateBuild([FromBody] CreateSoftwareBuildRequestDto request, [FromServices] IRepository<SoftwareBuild> buildRepo, [FromServices] IRepository<Project> projectRepo)
        {
            if (string.IsNullOrWhiteSpace(request.BuildNumber))
                return BadRequest(ApiResponse<string>.FailureResponse("Build number is required"));

            var projectExists = await projectRepo.Query().AnyAsync(p => p.Id == request.ProjectId);
            if (!projectExists)
                return NotFound(ApiResponse<string>.FailureResponse("Project not found"));

            var exists = await buildRepo.Query().AnyAsync(b => b.ProjectId == request.ProjectId && b.BuildNumber.ToLower() == request.BuildNumber.Trim().ToLower());
            if (exists)
                return BadRequest(ApiResponse<string>.FailureResponse("Build number already exists for this project"));

            var build = new SoftwareBuild
            {
                BuildNumber = request.BuildNumber.Trim(),
                ProjectId = request.ProjectId,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };

            await buildRepo.AddAsync(build);
            await buildRepo.SaveAsync();

            var created = await buildRepo.Query()
                .Include(b => b.Project)
                .FirstOrDefaultAsync(b => b.Id == build.Id);

            var dto = new SoftwareBuildDto
            {
                Id = created!.Id,
                BuildNumber = created.BuildNumber,
                ProjectId = created.ProjectId,
                ProjectName = created.Project?.Name ?? string.Empty,
                IsActive = created.IsActive,
                CreatedAt = created.CreatedAt
            };

            return Ok(ApiResponse<SoftwareBuildDto>.SuccessResponse(dto, "Build created successfully"));
        }

        [HttpDelete("builds/{buildId}")]
        [Authorize(Roles = "ProductManager")]
        public async Task<IActionResult> DeleteBuild(int buildId, [FromServices] IRepository<SoftwareBuild> buildRepo)
        {
            var build = await buildRepo.GetAsync(b => b.Id == buildId);
            if (build == null)
                return NotFound(ApiResponse<string>.FailureResponse("Build not found"));

            buildRepo.Remove(build);
            await buildRepo.SaveAsync();

            return Ok(ApiResponse<string>.SuccessResponse("Build deleted successfully", "Build deleted successfully"));
        }

        [HttpDelete("clients/{clientId}")]
        [Authorize(Roles = "ProductManager")]
        public async Task<IActionResult> DeleteClient(int clientId, [FromServices] IRepository<Client> clientRepo)
        {
            var client = await clientRepo.GetAsync(c => c.Id == clientId);
            if (client == null)
                return NotFound(ApiResponse<string>.FailureResponse("Client not found"));

            clientRepo.Remove(client);
            await clientRepo.SaveAsync();

            return Ok(ApiResponse<string>.SuccessResponse("Client deleted successfully", "Client deleted successfully"));
        }

        [HttpDelete("products/{productId}")]
        [Authorize(Roles = "ProductManager")]
        public async Task<IActionResult> DeleteProduct(int productId, [FromServices] IRepository<Product> productRepo)
        {
            var product = await productRepo.GetAsync(p => p.Id == productId);
            if (product == null)
                return NotFound(ApiResponse<string>.FailureResponse("Product not found"));

            productRepo.Remove(product);
            await productRepo.SaveAsync();

            return Ok(ApiResponse<string>.SuccessResponse("Product deleted successfully", "Product deleted successfully"));
        }

        [HttpDelete("modules/{moduleId}")]
        [Authorize(Roles = "ProductManager")]
        public async Task<IActionResult> DeleteModule(int moduleId, [FromServices] IRepository<Module> moduleRepo)
        {
            var module = await moduleRepo.GetAsync(m => m.Id == moduleId);
            if (module == null)
                return NotFound(ApiResponse<string>.FailureResponse("Module not found"));

            moduleRepo.Remove(module);
            await moduleRepo.SaveAsync();

            return Ok(ApiResponse<string>.SuccessResponse("Module deleted successfully", "Module deleted successfully"));
        }

        [HttpPut("clients/{clientId}")]
        [Authorize(Roles = "ProductManager")]
        public async Task<IActionResult> UpdateClient(int clientId, [FromBody] UpdateClientRequestDto request, [FromServices] IRepository<Client> clientRepo)
        {
            if (string.IsNullOrWhiteSpace(request.Name))
                return BadRequest(ApiResponse<string>.FailureResponse("Client name is required"));

            var client = await clientRepo.GetAsync(c => c.Id == clientId);
            if (client == null)
                return NotFound(ApiResponse<string>.FailureResponse("Client not found"));

            var exists = await clientRepo.Query().AnyAsync(c => c.Id != clientId && c.Name.ToLower() == request.Name.Trim().ToLower());
            if (exists)
                return BadRequest(ApiResponse<string>.FailureResponse("Client name already exists"));

            client.Name = request.Name.Trim();
            client.Description = request.Description?.Trim();
            if (request.ProductId.HasValue)
            {
                client.ProductId = request.ProductId.Value > 0 ? request.ProductId : null;
            }
            client.UpdatedAt = DateTime.UtcNow;

            await clientRepo.SaveAsync();

            var updated = await clientRepo.Query().Include(c => c.Product).FirstOrDefaultAsync(c => c.Id == client.Id);

            var dto = new ClientDto
            {
                Id = client.Id,
                ClientNumber = client.ClientNumber,
                Name = client.Name,
                Description = client.Description,
                ProductId = client.ProductId,
                ProductName = updated?.Product?.Name,
                CreatedAt = client.CreatedAt
            };

            return Ok(ApiResponse<ClientDto>.SuccessResponse(dto, "Client updated successfully"));
        }

        [HttpPut("products/{productId}")]
        [Authorize(Roles = "ProductManager")]
        public async Task<IActionResult> UpdateProduct(int productId, [FromBody] UpdateProductRequestDto request, [FromServices] IRepository<Product> productRepo, [FromServices] IRepository<Project> projectRepo)
        {
            if (string.IsNullOrWhiteSpace(request.Name))
                return BadRequest(ApiResponse<string>.FailureResponse("Product name is required"));

            var product = await productRepo.GetAsync(p => p.Id == productId);
            if (product == null)
                return NotFound(ApiResponse<string>.FailureResponse("Product not found"));

            if (request.ProjectId.HasValue && request.ProjectId.Value > 0)
            {
                var projectExists = await projectRepo.Query().AnyAsync(p => p.Id == request.ProjectId.Value);
                if (!projectExists)
                    return NotFound(ApiResponse<string>.FailureResponse("Project not found"));
            }

            var exists = await productRepo.Query().AnyAsync(p => p.Id != productId && p.Name.ToLower() == request.Name.Trim().ToLower());
            if (exists)
                return BadRequest(ApiResponse<string>.FailureResponse("Product name already exists"));

            product.Name = request.Name.Trim();
            product.Description = request.Description?.Trim();
            product.ProjectId = request.ProjectId.HasValue && request.ProjectId.Value > 0 ? request.ProjectId : null;
            product.UpdatedAt = DateTime.UtcNow;

            await productRepo.SaveAsync();

            var created = await productRepo.Query()
                .Include(p => p.Project)
                        .Include(p => p.CreatedBy)
                .FirstOrDefaultAsync(p => p.Id == product.Id);

            var dto = new ProductDto
            {
                Id = created!.Id,
                ProductNumber = created.ProductNumber,
                Name = created.Name,
                Description = created.Description,
                ProjectId = created.ProjectId,
                ProjectName = created.Project?.Name ?? string.Empty,
                        CreatedByUserId = created.CreatedByUserId,
                        CreatedByName = created.CreatedBy?.Name,
                CreatedAt = created.CreatedAt
            };

            return Ok(ApiResponse<ProductDto>.SuccessResponse(dto, "Product updated successfully"));
        }

        [HttpPut("modules/{moduleId}")]
        [Authorize(Roles = "ProductManager")]
        public async Task<IActionResult> UpdateModule(int moduleId, [FromBody] UpdateModuleRequestDto request, [FromServices] IRepository<Module> moduleRepo, [FromServices] IRepository<Product> productRepo)
        {
            if (string.IsNullOrWhiteSpace(request.Name))
                return BadRequest(ApiResponse<string>.FailureResponse("Module name is required"));

            var module = await moduleRepo.GetAsync(m => m.Id == moduleId);
            if (module == null)
                return NotFound(ApiResponse<string>.FailureResponse("Module not found"));

            var productExists = await productRepo.Query().AnyAsync(p => p.Id == request.ProductId);
            if (!productExists)
                return NotFound(ApiResponse<string>.FailureResponse("Product not found"));

            var exists = await moduleRepo.Query().AnyAsync(m => m.Id != moduleId && m.ProductId == request.ProductId && m.Name.ToLower() == request.Name.Trim().ToLower());
            if (exists)
                return BadRequest(ApiResponse<string>.FailureResponse("Module name already exists for this product"));

            module.Name = request.Name.Trim();
            module.Description = request.Description?.Trim();
            module.ProductId = request.ProductId;
            module.UpdatedAt = DateTime.UtcNow;

            await moduleRepo.SaveAsync();

            var created = await moduleRepo.Query()
                .Include(m => m.Product)
                .FirstOrDefaultAsync(m => m.Id == module.Id);

            var dto = new ModuleDto
            {
                Id = created!.Id,
                ModuleNumber = created.ModuleNumber,
                Name = created.Name,
                Description = created.Description,
                ProductId = created.ProductId,
                ProductName = created.Product?.Name ?? string.Empty,
                CreatedAt = created.CreatedAt
            };

            return Ok(ApiResponse<ModuleDto>.SuccessResponse(dto, "Module updated successfully"));
        }

        [HttpPut("builds/{buildId}")]
        [Authorize(Roles = "ProductManager")]
        public async Task<IActionResult> UpdateBuild(int buildId, [FromBody] UpdateSoftwareBuildRequestDto request, [FromServices] IRepository<SoftwareBuild> buildRepo, [FromServices] IRepository<Project> projectRepo)
        {
            if (string.IsNullOrWhiteSpace(request.BuildNumber))
                return BadRequest(ApiResponse<string>.FailureResponse("Build number is required"));

            var build = await buildRepo.GetAsync(b => b.Id == buildId);
            if (build == null)
                return NotFound(ApiResponse<string>.FailureResponse("Build not found"));

            var projectExists = await projectRepo.Query().AnyAsync(p => p.Id == request.ProjectId);
            if (!projectExists)
                return NotFound(ApiResponse<string>.FailureResponse("Project not found"));

            var exists = await buildRepo.Query().AnyAsync(b => b.Id != buildId && b.ProjectId == request.ProjectId && b.BuildNumber.ToLower() == request.BuildNumber.Trim().ToLower());
            if (exists)
                return BadRequest(ApiResponse<string>.FailureResponse("Build number already exists for this project"));

            build.BuildNumber = request.BuildNumber.Trim();
            build.ProjectId = request.ProjectId;
            build.IsActive = request.IsActive;

            await buildRepo.SaveAsync();

            var created = await buildRepo.Query()
                .Include(b => b.Project)
                .FirstOrDefaultAsync(b => b.Id == build.Id);

            var dto = new SoftwareBuildDto
            {
                Id = created!.Id,
                BuildNumber = created.BuildNumber,
                ProjectId = created.ProjectId,
                ProjectName = created.Project?.Name ?? string.Empty,
                IsActive = created.IsActive,
                CreatedAt = created.CreatedAt
            };

            return Ok(ApiResponse<SoftwareBuildDto>.SuccessResponse(dto, "Build updated successfully"));
        }

        // ==================== CLIENT MODULES ====================

        [HttpGet("clients/{clientId}/modules")]
        public async Task<IActionResult> GetClientModules(int clientId)
        {
            var modules = await _projectService.GetClientModulesByClientAsync(clientId);
            return Ok(ApiResponse<List<ClientModuleDto>>.SuccessResponse(modules, "Client modules fetched successfully"));
        }

        [HttpPost("client-modules")]
        [Authorize(Roles = "ProductManager")]
        public async Task<IActionResult> CreateClientModule([FromBody] CreateClientModuleRequestDto request)
        {
            if (string.IsNullOrWhiteSpace(request.Name))
                return BadRequest(ApiResponse<string>.FailureResponse("Client module name is required"));

            try
            {
                var result = await _projectService.CreateClientModuleAsync(request);
                return Ok(ApiResponse<ClientModuleDto>.SuccessResponse(result, "Client module created successfully"));
            }
            catch (Exception ex)
            {
                return BadRequest(ApiResponse<string>.FailureResponse(ex.Message));
            }
        }

        [HttpPut("client-modules/{clientModuleId}")]
        [Authorize(Roles = "ProductManager")]
        public async Task<IActionResult> UpdateClientModule(int clientModuleId, [FromBody] UpdateClientModuleRequestDto request)
        {
            if (string.IsNullOrWhiteSpace(request.Name))
                return BadRequest(ApiResponse<string>.FailureResponse("Client module name is required"));

            try
            {
                var result = await _projectService.UpdateClientModuleAsync(clientModuleId, request);
                if (result == null)
                    return NotFound(ApiResponse<string>.FailureResponse("Client module not found"));

                return Ok(ApiResponse<ClientModuleDto>.SuccessResponse(result, "Client module updated successfully"));
            }
            catch (Exception ex)
            {
                return BadRequest(ApiResponse<string>.FailureResponse(ex.Message));
            }
        }

        [HttpDelete("client-modules/{clientModuleId}")]
        [Authorize(Roles = "ProductManager")]
        public async Task<IActionResult> DeleteClientModule(int clientModuleId)
        {
            var success = await _projectService.DeleteClientModuleAsync(clientModuleId);
            if (!success)
                return NotFound(ApiResponse<string>.FailureResponse("Client module not found"));

            return Ok(ApiResponse<string>.SuccessResponse("Client module deleted successfully", "Client module deleted successfully"));
        }

        // ==================== PARENT-BASED WORK ITEMS ====================

        [HttpGet("parents/workitems")]
        [Authorize(Roles = "Employee,ProductManager")]
        public async Task<IActionResult> GetWorkItemsByParent([FromQuery] int? moduleId, [FromQuery] int? clientModuleId, [FromQuery] int? productId)
        {
            var userId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var userRole = User.FindFirstValue(ClaimTypes.Role) ?? "Employee";

            var items = await _projectService.GetWorkItemsByParentAsync(moduleId, clientModuleId, productId, userId, userRole);
            return Ok(ApiResponse<List<WorkItemResponseDto>>.SuccessResponse(items, "Work items fetched successfully"));
        }

        [HttpGet("parents/workitems/paged")]
        [Authorize(Roles = "Employee,ProductManager")]
        public async Task<IActionResult> GetWorkItemsByParentPaged(
            [FromQuery] int? moduleId,
            [FromQuery] int? clientModuleId,
            [FromQuery] int? productId,
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 10,
            [FromQuery] string? status = null,
            [FromQuery] string? search = null,
            [FromQuery] string? assignedTo = null,
            [FromQuery] string? dueDate = null)
        {
            var result = await _projectService.GetWorkItemsByParentPagedAsync(moduleId, clientModuleId, productId, page, pageSize, status, search, assignedTo, dueDate);
            return Ok(ApiResponse<PagedResult<WorkItemResponseDto>>.SuccessResponse(result, "Work items fetched successfully"));
        }

        [HttpPost("workitems")]
        [Authorize(Roles = "Employee,ProductManager")]
        public async Task<IActionResult> CreateWorkItemDirect([FromBody] CreateWorkItemRequestDto request)
        {
            if (string.IsNullOrEmpty(request.Title))
                return BadRequest(ApiResponse<string>.FailureResponse("Title is required"));

            var userId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            try
            {
                var projectId = request.ProjectId ?? 0;
                var result = await _projectService.CreateWorkItemAsync(projectId, request, userId);
                return Ok(ApiResponse<WorkItemResponseDto>.SuccessResponse(result, $"{result.WorkNumber} created successfully"));
            }
            catch (Exception ex)
            {
                var messages = new List<string>();
                Exception? current = ex;
                while (current != null)
                {
                    if (!string.IsNullOrWhiteSpace(current.Message))
                    {
                        messages.Add(current.Message);
                    }
                    current = current.InnerException;
                }
                var detail = string.Join(" -> ", messages.Distinct());
                return StatusCode(500, ApiResponse<string>.FailureResponse(detail));
            }
        }
    }

    public class RequirementProjectDto
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string ProjectNumber { get; set; } = string.Empty;
    }

    public class MyRequirementDto
    {
        public int Id { get; set; }
        public string WorkNumber { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string? Description { get; set; }
        public string Status { get; set; } = string.Empty;
        public string Priority { get; set; } = string.Empty;
        public int? ProjectId { get; set; }
        public string? ProjectName { get; set; }
        public string? AssignedToName { get; set; }
        /// <summary>"Marketing Team" when assigned to the team instead of a person; otherwise null.</summary>
        public string? AssignedTeam { get; set; }
        public DateTime? DueDate { get; set; }
        public DateTime CreatedAt { get; set; }
        public string? AttachmentUrls { get; set; }
    }

    public class PersonalNoteDto
    {
        public int Id { get; set; }
        public string Content { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
        public DateTime NoteDate { get; set; }
        public string Priority { get; set; } = "medium";
        public int? AssignedToUserId { get; set; }
        public string? AssignedToUserName { get; set; }
        public int CreatorUserId { get; set; }
        public string? CreatorUserName { get; set; }
        /// <summary>True when someone else assigned this note to me and I have not opened My Notes since.</summary>
        public bool IsNew { get; set; }
    }

    public class CreatePersonalNoteRequest
    {
        public string Content { get; set; } = string.Empty;
        public DateTime? NoteDate { get; set; }
        public string? Priority { get; set; }
        public int? AssignedToUserId { get; set; }
    }
}