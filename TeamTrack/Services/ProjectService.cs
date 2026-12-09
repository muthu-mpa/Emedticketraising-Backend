using Microsoft.EntityFrameworkCore;
using TeamTrack.DTOs;
using TeamTrack.Middleware;
using TeamTrack.Models;
using TeamTrack.Repositories;
using TeamTrack.Workspace.Data;
using TeamTrack.Workspace.Services;

namespace TeamTrack.Services
{
    public class ProjectService : IProjectService
    {
        private readonly IRepository<Project> _projectRepo;
        private readonly IRepository<WorkItem> _workItemRepo;
        private readonly IRepository<User> _userRepo;
        private readonly IRepository<Bug> _bugRepo;
        private readonly IRepository<WorkItemActivityLog> _activityRepo;
        private readonly IRepository<Product> _productRepo;
        private readonly IRepository<Module> _moduleRepo;
        private readonly IRepository<Client> _clientRepo;
        private readonly IRepository<ClientModule> _clientModuleRepo;
        private readonly INotificationService? _notifications;
        private readonly WorkspaceDbContext? _workspaceDb;
        private readonly ILogger<ProjectService>? _logger;

        public ProjectService(
            IRepository<Project> projectRepo,
            IRepository<WorkItem> workItemRepo,
            IRepository<User> userRepo,
            IRepository<Bug> bugRepo,
            IRepository<WorkItemActivityLog> activityRepo,
            IRepository<Product> productRepo,
            IRepository<Module> moduleRepo,
            IRepository<Client> clientRepo,
            IRepository<ClientModule> clientModuleRepo,
            // Optional: only registered when Features:Workspace is on.
            INotificationService? notifications = null,
            WorkspaceDbContext? workspaceDb = null,
            ILogger<ProjectService>? logger = null)
        {
            _notifications = notifications;
            _workspaceDb = workspaceDb;
            _logger = logger;
            _projectRepo = projectRepo;
            _workItemRepo = workItemRepo;
            _userRepo = userRepo;
            _bugRepo = bugRepo;
            _activityRepo = activityRepo;
            _productRepo = productRepo;
            _moduleRepo = moduleRepo;
            _clientRepo = clientRepo;
            _clientModuleRepo = clientModuleRepo;
        }

        public async Task<ProjectResponseDto> CreateProjectAsync(CreateProjectRequestDto request, int userId)
        {
            var nameExists = await _projectRepo.Query()
                .AnyAsync(p => p.Name.ToLower() == request.Name.Trim().ToLower());
            if (nameExists)
            {
                throw new Exception("A project with this name already exists.");
            }

            // Generate short prefix from project name (e.g. "Sigichai" → "SIG")
            var nameLetters = new string(request.Name.Where(char.IsLetter).ToArray());
            var rawPrefix = nameLetters.Length >= 3 ? nameLetters.Substring(0, 3).ToUpper() : nameLetters.ToUpper().PadRight(3, 'X');

            // Ensure uniqueness: if prefix already used, append a number
            var existingWithPrefix = await _projectRepo.Query()
                .CountAsync(p => p.ProjectNumber.StartsWith(rawPrefix));
            var projectNumber = existingWithPrefix == 0 ? rawPrefix : $"{rawPrefix}{existingWithPrefix + 1}";

            var project = new Project
            {
                ProjectNumber = projectNumber,
                Name = request.Name,
                Description = request.Description,
                Status = "active",
                CreatedByUserId = userId,
                ClientId = request.ClientId,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };

            if (request.AssignedEmployeeIds != null && request.AssignedEmployeeIds.Any())
            {
                var employees = await _userRepo.Query()
                    .Where(u => request.AssignedEmployeeIds.Contains(u.Id))
                    .ToListAsync();
                project.AssignedEmployees = employees;
            }

            await _projectRepo.AddAsync(project);
            await _projectRepo.SaveAsync();

            var product = new Product
            {
                ProductNumber = $"PRD-{project.ProjectNumber}",
                Name = project.Name,
                Description = project.Description ?? "Auto-generated product for project",
                ProjectId = project.Id,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            await _productRepo.AddAsync(product);
            await _productRepo.SaveAsync();

            var created = await _projectRepo.Query()
                .Include(p => p.CreatedBy)
                .Include(p => p.AssignedEmployees)
                .Include(p => p.Client)
                .FirstOrDefaultAsync(p => p.Id == project.Id);

            return MapProjectToDto(created!);
        }

        public async Task<List<ProjectResponseDto>> GetAllProjectsAsync(int userId, string userRole)
        {
            var query = _projectRepo.Query()
                .Include(p => p.CreatedBy)
                .Include(p => p.AssignedEmployees)
                .Include(p => p.Client)
                .Include(p => p.WorkItems)
                    .ThenInclude(w => w.AssignedTo);

            List<Project> projects;
            if (userRole == "ProductManager")
            {
                projects = await query.OrderBy(p => p.Id).ToListAsync();
            }
            else
            {
                projects = await query
                    .Where(p => p.AssignedEmployees.Any(e => e.Id == userId))
                    .OrderBy(p => p.Id)
                    .ToListAsync();
            }

            return projects.Select(MapProjectToDto).ToList();
        }

     

        public async Task<PagedResult<ProjectResponseDto>> GetAllProjectsPagedAsync(int userId, string userRole, int page, int pageSize, string? search)
        {
            var query = _projectRepo.Query()
                .Include(p => p.CreatedBy)
                .Include(p => p.AssignedEmployees)
                .Include(p => p.Client)
                .Include(p => p.WorkItems)
                    .ThenInclude(w => w.AssignedTo)
                .AsQueryable();

            if (userRole != "ProductManager")
                query = query.Where(p => p.AssignedEmployees.Any(e => e.Id == userId));

            if (!string.IsNullOrWhiteSpace(search))
            {
                var searchLower = search.ToLower();
                query = query.Where(p =>
                    p.Name.ToLower().Contains(searchLower) ||
                    p.ProjectNumber.ToLower().Contains(searchLower));
            }

            var totalCount = await query.CountAsync();

            var items = await query
                .OrderByDescending(p => p.CreatedAt)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();

            return new PagedResult<ProjectResponseDto>
            {
                Items = items.Select(MapProjectToDto).ToList(),
                TotalCount = totalCount,
                Page = page,
                PageSize = pageSize
            };
        }

        public async Task<ProjectResponseDto?> GetProjectByIdAsync(int projectId)
        {
            var project = await _projectRepo.Query()
                .Include(p => p.CreatedBy)
                .Include(p => p.AssignedEmployees)
                .Include(p => p.Client)
                .Include(p => p.WorkItems)
                    .ThenInclude(w => w.AssignedTo)
                .Include(p => p.WorkItems)
                    .ThenInclude(w => w.CreatedBy)
                .FirstOrDefaultAsync(p => p.Id == projectId);

            if (project == null)
            {
                var product = await _productRepo.Query().FirstOrDefaultAsync(pr => pr.Id == projectId);
                if (product != null && product.ProjectId.HasValue && product.ProjectId.Value > 0)
                {
                    return await GetProjectByIdAsync(product.ProjectId.Value);
                }
            }

            if (project == null) return null;
            return MapProjectToDto(project);
        }

        public async Task<WorkItemResponseDto> CreateWorkItemAsync(int projectId, CreateWorkItemRequestDto request, int userId)
        {
            Project? project = null;
            if (projectId > 0)
            {
                project = await _projectRepo.Query().FirstOrDefaultAsync(p => p.Id == projectId);
            }

            // Sanitize Foreign Keys to prevent FK constraint violations
            int? validModuleId = request.ModuleId;
            Module? linkedModule = null;
            if (validModuleId.HasValue && validModuleId.Value > 0)
            {
                linkedModule = await _moduleRepo.Query().Include(m => m.Product).FirstOrDefaultAsync(m => m.Id == validModuleId.Value);
                if (linkedModule == null) validModuleId = null;
            }

            int? validClientModuleId = request.ClientModuleId;
            ClientModule? linkedClientModule = null;
            if (validClientModuleId.HasValue && validClientModuleId.Value > 0)
            {
                linkedClientModule = await _clientModuleRepo.Query().Include(cm => cm.Client).ThenInclude(c => c.Product).FirstOrDefaultAsync(cm => cm.Id == validClientModuleId.Value);
                if (linkedClientModule == null) validClientModuleId = null;
            }

            int? validAssignedToUserId = request.AssignedToUserId;
            if (validAssignedToUserId.HasValue && validAssignedToUserId.Value > 0)
            {
                var userExists = await _userRepo.Query().AnyAsync(u => u.Id == validAssignedToUserId.Value);
                if (!userExists) validAssignedToUserId = null;
            }

            // Resolve the project first: the one given, else the one behind the module / client module / product.
            // Every item of a product therefore gets the same code prefix (the project's), whichever screen created it.
            Product? requestProduct = null;
            if (request.ProductId.HasValue && request.ProductId.Value > 0)
                requestProduct = await _productRepo.Query().FirstOrDefaultAsync(p => p.Id == request.ProductId.Value);

            int? resolvedProjectId = project?.Id;
            if (!resolvedProjectId.HasValue)
            {
                if (linkedModule?.Product?.ProjectId.HasValue == true) resolvedProjectId = linkedModule.Product.ProjectId;
                else if (linkedClientModule?.Client?.Product?.ProjectId.HasValue == true) resolvedProjectId = linkedClientModule.Client.Product.ProjectId;
                else if (requestProduct?.ProjectId.HasValue == true) resolvedProjectId = requestProduct.ProjectId;
            }
            if (project == null && resolvedProjectId.HasValue)
                project = await _projectRepo.Query().FirstOrDefaultAsync(p => p.Id == resolvedProjectId.Value);

            // Code format: <TYPE>-<N>, e.g. ISS-257, DEU-257, FUR-257, TAS-257. The type decides the prefix and the number
            // comes from one sequence shared by every project/product (Pharmacy, Self Onboarding, ...), so codes no longer
            // depend on which project or module the item belongs to.
            var isBug = request.WorkType != null && request.WorkType.ToLower() == "bug";
            var prefix = ResolveTypePrefix(request.WorkType);

            // Highest trailing number among all existing codes, whatever their prefix (legacy "USE-247", "PHA-105", "USE-BUG-011" included)
            var allNumbers = await _workItemRepo.Query().Select(w => w.WorkNumber).ToListAsync();
            var baseSeq = NextSequenceNumber(allNumbers);

            WorkItem workItem = null!;
            const int maxAttempts = 30;
            for (var attempt = 0; attempt < maxAttempts; attempt++)
            {
                var seq = baseSeq + attempt;
                var workNumber = $"{prefix}-{seq:D3}";

                // Prevent collision before insert
                var existsInDb = await _workItemRepo.Query().AnyAsync(w => w.WorkNumber == workNumber);
                if (existsInDb) continue;

                workItem = new WorkItem
                {
                    WorkNumber = workNumber,
                    Title = request.Title,
                    Description = request.Description,
                    Priority = string.IsNullOrEmpty(request.Priority) ? "medium" : request.Priority,
                    //Status = string.IsNullOrEmpty(request.Status) ? "pending" : request.Status,
                    Status = ResolveWorkItemStatus(request.Status, isBug),
                    WorkType = string.IsNullOrEmpty(request.WorkType) ? "Task" : request.WorkType,
                    StartDate = request.StartDate.HasValue ? DateTime.SpecifyKind(request.StartDate.Value, DateTimeKind.Utc) : null,
                    ParentId = request.ParentId,
                    Labels = request.Labels,
                    Team = request.Team,
                    AttachmentUrls = request.AttachmentUrls,
                    EpicName = request.EpicName,
                    EpicColor = request.EpicColor,
                    ProjectId = resolvedProjectId,
                    ModuleId = validModuleId,
                    ClientModuleId = validClientModuleId,
                    CreatedByUserId = userId,
                    AssignedToUserId = validAssignedToUserId,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow,
                    DueDate = request.DueDate.HasValue ? DateTime.SpecifyKind(request.DueDate.Value, DateTimeKind.Utc) : null,
                    FixedBillNumber = request.FixedBillNumber,
                    RaisedBillNumber = request.RaisedBillNumber,
                    DeveloperBillLock = request.DeveloperBillLock,
                    RaisedBuild = request.RaisedBuild,
                    FixedBuild = request.FixedBuild
                };

                try
                {
                    await _workItemRepo.AddAsync(workItem);
                    await _workItemRepo.SaveAsync();
                    break;
                }
                catch (DbUpdateException ex)
                {
                    _workItemRepo.Detach(workItem);
                    if (attempt == maxAttempts - 1)
                    {
                        var inner = ex.InnerException?.Message ?? ex.Message;
                        throw new Exception($"Error saving WorkItem: {ex.Message} -> {inner}", ex);
                    }
                }
            }

            // ── Activity log: Created ──────────────────────────────────────────
            try
            {
                var createLog = new WorkItemActivityLog
                {
                    WorkItemId = workItem.Id,
                    Action = "Created",
                    ByUserId = userId,
                    ToUserId = validAssignedToUserId,
                    Note = validAssignedToUserId.HasValue ? null : "No assignee at creation",
                    Timestamp = DateTime.UtcNow
                };
                await _activityRepo.AddAsync(createLog);
                await _activityRepo.SaveAsync();
            }
            catch (Exception)
            {
                // Activity log failure should not block work item creation
            }
            // ─────────────────────────────────────────────────────────────────

            // If work type is Bug, automatically create a linked Bug record so it shows up in the bug queues
            if (workItem.WorkType.Equals("Bug", StringComparison.OrdinalIgnoreCase))
            {
                var existingBugNumbers = await _bugRepo.Query().Select(b => b.BugNumber).ToListAsync();
                var bugBaseSeq = NextSequenceNumber(existingBugNumbers);

                for (var attempt = 0; attempt < maxAttempts; attempt++)
                {
                    var seq = bugBaseSeq + attempt;
                    var bugNum = attempt == 0 ? workItem.WorkNumber : $"{prefix}-{seq:D3}";
                    var bugExists = await _bugRepo.Query().AnyAsync(b => b.BugNumber == bugNum);
                    if (bugExists) continue;

                    var bug = new Bug
                    {
                        BugNumber = bugNum,
                        Title = workItem.Title,
                        Description = workItem.Description,
                        Status = MapWorkItemStatusToBugStatus(workItem.Status),
                        WorkItemId = workItem.Id,
                        RaisedByUserId = userId,
                        AssignedToUserId = validAssignedToUserId,
                        Severity = request.Severity,
                        IssueType = request.IssueType ?? "New",
                        RaisedBuild = request.RaisedBuild,
                        FixedBuild = request.FixedBuild,
                        CreatedAt = DateTime.UtcNow,
                        UpdatedAt = DateTime.UtcNow
                    };

                    try
                    {
                        await _bugRepo.AddAsync(bug);
                        await _bugRepo.SaveAsync();
                        break;
                    }
                    catch (DbUpdateException ex)
                    {
                        _bugRepo.Detach(bug);
                        _bugRepo.ClearTracker();
                        if (attempt == maxAttempts - 1)
                        {
                            var inner = ex.InnerException?.Message ?? ex.Message;
                            Console.WriteLine($"Failed to create linked Bug record: {ex.Message} -> {inner}");
                        }
                    }
                }
            }

            var created = await _workItemRepo.Query()
                .Include(w => w.Project)
                    .ThenInclude(p => p.Client)
                .Include(w => w.Module)
                    .ThenInclude(m => m.Product)
                .Include(w => w.ClientModule)
                    .ThenInclude(cm => cm.Client)
                    .ThenInclude(c => c.Product)
                .Include(w => w.AssignedTo)
                .Include(w => w.CreatedBy)
                .FirstOrDefaultAsync(w => w.Id == workItem.Id);

            return MapWorkItemToDto(created!);
        }

        public async Task<List<WorkItemResponseDto>?> GetWorkItemsByProjectAsync(int projectId, int userId, string userRole)
        {
            if (userRole != "ProductManager")
            {
                var hasAccess = await _projectRepo.Query()
                    .AnyAsync(p => p.Id == projectId && p.AssignedEmployees.Any(e => e.Id == userId));
                if (!hasAccess) return null;
            }

            var items = await _workItemRepo.Query()
                .Include(w => w.Project)
                    .ThenInclude(p => p.Client)
                .Include(w => w.Module)
                    .ThenInclude(m => m.Product)
                .Include(w => w.AssignedTo)
                .Include(w => w.CreatedBy)
                .Where(w => w.ProjectId == projectId)
                .OrderByDescending(w => w.CreatedAt)
                .ToListAsync();

            var parentIds = items.Where(w => w.ParentId.HasValue).Select(w => w.ParentId!.Value).Distinct().ToList();
            var parents = await _workItemRepo.Query().Where(p => parentIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id);

            return items.Select(w => MapWorkItemToDto(w, parents)).ToList();
        }

        public async Task<PagedResult<WorkItemResponseDto>> GetWorkItemsByProjectPagedAsync(int projectId, int page, int pageSize, string? status, string? search, string? assignedTo = null, string? dueDate = null)
        {
            var query = _workItemRepo.Query()
                .Include(w => w.Project)
                    .ThenInclude(p => p.Client)
                .Include(w => w.Module)
                    .ThenInclude(m => m.Product)
                .Include(w => w.AssignedTo)
                .Include(w => w.CreatedBy)
                .Where(w => w.ProjectId == projectId)
                .AsQueryable();

            if (!string.IsNullOrWhiteSpace(status) && status != "all")
            {
                var statuses = ResolveStatusFilter(status);
                query = query.Where(w => statuses.Contains(w.Status));
            }

            if (!string.IsNullOrWhiteSpace(assignedTo) && assignedTo != "all")
            {
                if (assignedTo == "unassigned")
                    query = query.Where(w => w.AssignedToUserId == null);
                else
                    query = query.Where(w => w.AssignedTo != null && w.AssignedTo.Name == assignedTo);
            }

            if (!string.IsNullOrWhiteSpace(dueDate) && DateOnly.TryParse(dueDate, out var parsedDueDate))
            {
                var startDate = parsedDueDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
                var endDate = parsedDueDate.ToDateTime(TimeOnly.MaxValue, DateTimeKind.Utc);
                query = query.Where(w => w.DueDate.HasValue && w.DueDate.Value >= startDate && w.DueDate.Value <= endDate);
            }

            if (!string.IsNullOrWhiteSpace(search))
                query = query.Where(w => w.Title.Contains(search) || w.WorkNumber.Contains(search));

            var totalCount = await query.CountAsync();
            var items = await query
                .OrderByDescending(w => w.CreatedAt)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();

            var parentIds = items.Where(w => w.ParentId.HasValue).Select(w => w.ParentId!.Value).Distinct().ToList();
            var parents = await _workItemRepo.Query().Where(p => parentIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id);

            return new PagedResult<WorkItemResponseDto>
            {
                Items      = items.Select(w => MapWorkItemToDto(w, parents)).ToList(),
                TotalCount = totalCount,
                Page       = page,
                PageSize   = pageSize
            };
        }

        public async Task<List<WorkItemResponseDto>> GetWorkItemsByEmployeeAsync(int userId)
        {
            var items = await _workItemRepo.Query()
                .Include(w => w.Project)
                    .ThenInclude(p => p.Client)
                .Include(w => w.Module)
                    .ThenInclude(m => m.Product)
                .Include(w => w.AssignedTo)
                .Include(w => w.CreatedBy)
                .Where(w => w.AssignedToUserId == userId)
                 .OrderByDescending(w => w.CreatedAt)
                .ToListAsync();

            var parentIds = items.Where(w => w.ParentId.HasValue).Select(w => w.ParentId!.Value).Distinct().ToList();
            var parents = await _workItemRepo.Query().Where(p => parentIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id);

            return items.Select(w => MapWorkItemToDto(w, parents)).ToList();
        }

        //public async Task<PagedResult<WorkItemResponseDto>> GetWorkItemsByEmployeePagedAsync(int userId, int page, int pageSize, string? status, string? dueDate, string? search, string? workType = null, string? priority = null)
        //{
        //    var query = _workItemRepo.Query()
        //        .Include(w => w.Project)
        //            .ThenInclude(p => p.Client)
        //        .Include(w => w.Module)
        //            .ThenInclude(m => m.Product)
        //        .Include(w => w.AssignedTo)
        //        .Include(w => w.CreatedBy)
        //        .Where(w => w.AssignedToUserId == userId)
        //        .AsQueryable();

        //    if (!string.IsNullOrWhiteSpace(status) && status != "all")
        //    {
        //        var statuses = status.Split(',').Select(s => s.Trim()).ToList();
        //        query = query.Where(w => statuses.Contains(w.Status));
        //    }

        //    if (!string.IsNullOrWhiteSpace(workType) && workType != "all")
        //        query = query.Where(w => w.WorkType.ToLower() == workType.ToLower());

        //    if (!string.IsNullOrWhiteSpace(priority) && priority != "all")
        //        query = query.Where(w => w.Priority.ToLower() == priority.ToLower());

        //    if (!string.IsNullOrWhiteSpace(dueDate) && DateOnly.TryParse(dueDate, out var parsedDate))
        //    {
        //        var startDate = parsedDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        //        var endDate = parsedDate.ToDateTime(TimeOnly.MaxValue, DateTimeKind.Utc);
        //        query = query.Where(w => w.DueDate.HasValue && w.DueDate.Value >= startDate && w.DueDate.Value <= endDate);
        //    }

        //    if (!string.IsNullOrWhiteSpace(search))
        //        query = query.Where(w => w.Title.Contains(search) || w.WorkNumber.Contains(search));

        //    var totalCount = await query.CountAsync();
        //    var items = await query
        //        .OrderBy(w => w.CreatedAt)
        //        .Skip((page - 1) * pageSize)
        //        .Take(pageSize)
        //        .ToListAsync();

        //    var parentIds = items.Where(w => w.ParentId.HasValue).Select(w => w.ParentId!.Value).Distinct().ToList();
        //    var parents = await _workItemRepo.Query().Where(p => parentIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id);

        //    return new PagedResult<WorkItemResponseDto>
        //    {
        //        Items = items.Select(w => MapWorkItemToDto(w, parents)).ToList(),
        //        TotalCount = totalCount,
        //        Page = page,
        //        PageSize = pageSize
        //    };
        //}


        public async Task<PagedResult<WorkItemResponseDto>> GetWorkItemsByEmployeePagedAsync(int userId, int page, int pageSize, string? status, string? dueDate, string? search, string? workType = null, string? priority = null)
        {
            // Get projects this employee is a member of
            var query = _workItemRepo.Query()
              .Include(w => w.Project)
                  .ThenInclude(p => p.Client)
              .Include(w => w.Module)
                  .ThenInclude(m => m.Product)
              .Include(w => w.AssignedTo)
              .Include(w => w.CreatedBy)
              .Where(w => w.AssignedToUserId == userId)
              .AsQueryable();

            if (!string.IsNullOrWhiteSpace(status) && status != "all")
            {
                var statuses = ResolveStatusFilter(status);
                query = query.Where(w => statuses.Contains(w.Status));
            }

            if (!string.IsNullOrWhiteSpace(workType) && workType != "all")
                query = query.Where(w => w.WorkType.ToLower() == workType.ToLower());

            if (!string.IsNullOrWhiteSpace(priority) && priority != "all")
                query = query.Where(w => w.Priority.ToLower() == priority.ToLower());

            if (!string.IsNullOrWhiteSpace(dueDate) && DateOnly.TryParse(dueDate, out var parsedDate))
            {
                var startDate = parsedDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
                var endDate = parsedDate.ToDateTime(TimeOnly.MaxValue, DateTimeKind.Utc);
                query = query.Where(w => w.DueDate.HasValue && w.DueDate.Value >= startDate && w.DueDate.Value <= endDate);
            }

            if (!string.IsNullOrWhiteSpace(search))
            {
                var s = search.ToLower();
                query = query.Where(w => w.Title.ToLower().Contains(s) || w.WorkNumber.ToLower().Contains(s));
            }

            var totalCount = await query.CountAsync();

            var allItems = await query.ToListAsync();
            var items = allItems
                .OrderByDescending(w => w.CreatedAt)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToList();

            var parentIds = items.Where(w => w.ParentId.HasValue).Select(w => w.ParentId!.Value).Distinct().ToList();
            var parents = await _workItemRepo.Query().Where(p => parentIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id);

            return new PagedResult<WorkItemResponseDto>
            {
                Items = items.Select(w => MapWorkItemToDto(w, parents)).ToList(),
                TotalCount = totalCount,
                Page = page,
                PageSize = pageSize
            };
        }

        private static int GetStatusOrder(string? status) => status?.ToLower() switch
        {
            "pending" => 0,
            "assigned" => 1,
            "in_progress" => 2,
            "completed" => 3,
            "testing_in_progress" => 4,
            "bugs" => 5,
            "open" => 6,
            "fixed" => 7,
            "reopen" or "reopened" => 8,
            "testing_completed" => 9,
            "released" => 10,
            "future_release" => 11,
            "closed" => 12,
            _ => 13
        };

        public async Task<List<EmployeeDropdownDto>> GetAllEmployeesAsync()
        {
            var employees = await _userRepo.Query()
                .Where(u => (u.UserType == "Employee" || u.UserType == "Marketing" || u.UserType == "Both") && u.IsActive)
                .OrderBy(u => u.Name)
                .ToListAsync();

            return employees.Select(e => new EmployeeDropdownDto
            {
                Id = e.Id,
                Name = e.Name,
                Email = e.Email
            }).ToList();
        }

        private ProjectResponseDto MapProjectToDto(Project p)
        {
            var parentIds = p.WorkItems?.Where(w => w.ParentId.HasValue).Select(w => w.ParentId!.Value).Distinct().ToList() ?? [];
            var parentDict = _workItemRepo.Query().Where(parent => parentIds.Contains(parent.Id)).ToDictionary(parent => parent.Id);

            return new ProjectResponseDto
            {
                Id = p.Id,
                ProjectNumber = p.ProjectNumber,
                Name = p.Name,
                Description = p.Description,
                Status = p.Status,
                CreatedBy = p.CreatedBy?.Name ?? string.Empty,
                ClientId = p.ClientId,
                ClientName = p.Client?.Name,
                CreatedAt = p.CreatedAt,
                WorkItems = p.WorkItems?.Select(w => MapWorkItemToDto(w, parentDict)).ToList() ?? [],
                AssignedEmployees = p.AssignedEmployees?.Select(e => new EmployeeDropdownDto
                {
                    Id = e.Id,
                    Name = e.Name,
                    Email = e.Email
                }).ToList() ?? []
            };
        }

        // Work type -> code prefix: Issue/Bug = ISS, Design Update = DEU, Functional Requirement(s) = FUR, anything else (Task, Epic...) = TAS
        private static string ResolveTypePrefix(string? workType)
        {
            var t = (workType ?? "").Trim().ToLowerInvariant();
            if (t == "bug" || t == "issue") return "ISS";
            if (t == "design update") return "DEU";
            if (t.StartsWith("functional requirement")) return "FUR";
            return "TAS";
        }
        // Returns 1 + the highest numeric suffix found among the given "PREFIX-###" style
        // numbers (e.g. "USE-BUG-011" -> 11). Falls back to count+1 only when nothing
        // parses, so a gap anywhere in the sequence can never collide with an existing number.
        private static int NextSequenceNumber(List<string> existingNumbers)
        {
            var max = 0;
            foreach (var number in existingNumbers)
            {
                var lastPart = number.Split('-').LastOrDefault();
                if (lastPart != null && int.TryParse(lastPart, out var seq) && seq > max)
                    max = seq;
            }
            return max > 0 ? max + 1 : existingNumbers.Count + 1;
        }

        private WorkItemResponseDto MapWorkItemToDto(WorkItem w, Dictionary<int, WorkItem>? parentDict = null)
        {
            var dto = new WorkItemResponseDto
            {
                Id = w.Id,
                WorkNumber = w.WorkNumber,
                Title = w.Title,
                Description = w.Description,
                Status = w.Status,
                Priority = w.Priority,
                WorkType = w.WorkType,
                StartDate = w.StartDate,
                ParentId = w.ParentId,
                Labels = w.Labels,
                Team = w.Team,
                AttachmentUrls = w.AttachmentUrls,
                EpicName = w.EpicName,
                EpicColor = w.EpicColor,
                ProjectId = w.ProjectId,
                ProjectName = w.Project?.Name,
                ProjectNumber = w.Project?.ProjectNumber,
                AssignedTo = w.AssignedTo?.Name,
                CreatedBy = w.CreatedBy?.Name ?? string.Empty,
                ModuleId = w.ModuleId,
                ModuleName = w.Module?.Name,
                ClientModuleId = w.ClientModuleId,
                ClientModuleName = w.ClientModule?.Name,
                ProductId = w.Module?.ProductId ?? w.ClientModule?.Client?.ProductId,
                ProductName = w.Module?.Product?.Name ?? w.ClientModule?.Client?.Product?.Name,
                ClientId = w.ClientModule?.ClientId ?? w.Project?.ClientId,
                ClientName = w.ClientModule?.Client?.Name ?? w.Project?.Client?.Name,
                CreatedAt = w.CreatedAt,
                UpdatedAt = w.UpdatedAt,
                DueDate = w.DueDate,
                AssignedToUserId = w.AssignedToUserId,
                FixedBillNumber = w.FixedBillNumber,
                RaisedBillNumber = w.RaisedBillNumber,
                DeveloperBillLock = w.DeveloperBillLock,
                CreatedByUserId = w.CreatedByUserId,
                RaisedBuild = w.RaisedBuild,
                FixedBuild = w.FixedBuild,
                FutureReleaseReason = w.FutureReleaseReason,
                TargetRelease = w.TargetRelease
            };

            if (w.ParentId.HasValue)
            {
                if (parentDict != null && parentDict.TryGetValue(w.ParentId.Value, out var parent))
                {
                    dto.ParentWorkNumber = parent.WorkNumber;
                    dto.ParentTitle = parent.Title;
                    dto.ParentEpicName = parent.EpicName;
                    dto.ParentEpicColor = parent.EpicColor;
                }
                else
                {
                    var parentItem = _workItemRepo.Query().FirstOrDefault(parent => parent.Id == w.ParentId.Value);
                    if (parentItem != null)
                    {
                        dto.ParentWorkNumber = parentItem.WorkNumber;
                        dto.ParentTitle = parentItem.Title;
                        dto.ParentEpicName = parentItem.EpicName;
                        dto.ParentEpicColor = parentItem.EpicColor;
                    }
                }
            }

            var linkedBug = _bugRepo.Query().FirstOrDefault(b => b.WorkItemId == w.Id);
            if (linkedBug != null)
            {
                dto.Severity = linkedBug.Severity;
                dto.IssueType = linkedBug.IssueType;
                // Only override build info from Bug if Bug has values (don't wipe WorkItem's own build data)
                if (!string.IsNullOrEmpty(linkedBug.RaisedBuild))
                    dto.RaisedBuild = linkedBug.RaisedBuild;
                if (!string.IsNullOrEmpty(linkedBug.FixedBuild))
                    dto.FixedBuild = linkedBug.FixedBuild;
            }

            return dto;
        }


        // Official list of WorkItem.Status values matching the 11-step lifecycle workflow (+ legacy fallbacks)
        private static readonly HashSet<string> ValidWorkItemStatuses = new(StringComparer.OrdinalIgnoreCase)
        {
            "assigned", "in_progress", "completed", "testing_in_progress", "bugs", "open", "fixed",
            "reopen", "reopened", "testing_completed", "released", FutureReleaseStatus,
            // Backwards compatibility for existing records
            "pending", "closed", "waiting_customer"
        };

        public const string FutureReleaseStatus = "future_release";

        // Where an item parked in future_release may go when it is re-planned.
        private static readonly HashSet<string> FutureReleaseExitStatuses = new(StringComparer.OrdinalIgnoreCase)
        {
            "assigned", "in_progress", "open"
        };

        /// <summary>
        /// future_release can be reached from any status except released/closed, and can only be left
        /// for assigned, in_progress or open. Both statuses must already be normalized.
        /// </summary>
        public static void ValidateStatusTransition(string? oldStatus, string newStatus)
        {
            var from = oldStatus?.Trim().ToLower();

            if (newStatus == FutureReleaseStatus)
            {
                if (from == "released" || from == "closed")
                    throw new BadRequestException($"A {from} work item cannot be moved to future release.");
            }
            else if (from == FutureReleaseStatus && !FutureReleaseExitStatuses.Contains(newStatus))
            {
                throw new BadRequestException(
                    "A work item moved to future release can only go back to assigned, in_progress or open.");
            }
        }

        /// <summary>
        /// Resolves the status to save on a WorkItem. Normalizes bug statuses and validates allowed values.
        /// </summary>
        public static string ResolveWorkItemStatus(string? requestedStatus, bool isBug)
        {
            // New items start as Open; the assigned team member moves them to Assigned.
            if (string.IsNullOrWhiteSpace(requestedStatus))
                return "open";

            var normalized = requestedStatus.Trim().ToLower();

            if (isBug && normalized == "new")
                return "open";

            if (!ValidWorkItemStatuses.Contains(normalized))
                throw new Exception($"Invalid status '{requestedStatus}'. Allowed values: assigned, in_progress, completed, testing_in_progress, bugs, open, fixed, reopen, testing_completed, released, future_release.");

            return normalized;
        }


        private static readonly Dictionary<string, string> LabelToValueMap = new(StringComparer.OrdinalIgnoreCase)
        {
            { "Assigned", "assigned" },
            { "In Progress", "in_progress" },
            { "In-Progress", "in_progress" },
            { "Completed", "completed" },
            { "Testing-In-Progress", "testing_in_progress" },
            { "Testing In Progress", "testing_in_progress" },
            { "Testing In-Progress", "testing_in_progress" },
            { "Bugs", "bugs" },
            { "Bug", "bugs" },
            { "Open", "open" },
            { "Fixed", "fixed" },
            { "Re-open", "reopen" },
            { "Reopen", "reopen" },
            { "Reopened", "reopen" },
            { "Testing Completed", "testing_completed" },
            { "Released", "released" },
            // Legacy fallbacks
            { "Pending", "assigned" },
            { "Resolved", "completed" },
            { "Moved to future release", "future_release" },
            { "Future Release", "future_release" },
            { "Closed", "released" }
        };

        public static List<string> ResolveStatusFilter(string status)
        {
            return status.Split(',').Select(s =>
            {
                var trimmed = s.Trim();
                return LabelToValueMap.TryGetValue(trimmed, out var mapped) ? mapped : trimmed.ToLower();
            }).ToList();
        }



        private string MapWorkItemStatusToBugStatus(string wStatus)
        {
            return wStatus.ToLower() switch
            {
                "completed" or "resolved" or "testing_completed" or "released" or "closed" => "closed",
                "fixed" => "fixed",
                "in_progress" or "testing_in_progress" => "in_progress",
                "reopen" or "reopened" => "open",
                _ => "open"
            };
        }

        public async Task<WorkItemResponseDto?> UpdateWorkItemStatusAsync(int workItemId, UpdateWorkItemStatusRequestDto request, int byUserId = 0)
        {
            var workItem = await _workItemRepo.GetAsync(w => w.Id == workItemId);
            if (workItem == null) return null;

            var userObj = byUserId > 0 ? await _userRepo.GetAsync(u => u.Id == byUserId) : null;
            var isPM = userObj?.UserType == "ProductManager" || userObj?.UserType == "Both";

            // Validate the move before anything is changed. No build number is needed for future_release.
            var targetStatus = ResolveWorkItemStatus(request.Status, workItem.WorkType.Equals("Bug", StringComparison.OrdinalIgnoreCase));
            ValidateStatusTransition(workItem.Status, targetStatus);
            var movingToFutureRelease = targetStatus == FutureReleaseStatus;

            // Enforce developer lock lock-out
            if (workItem.DeveloperBillLock && !isPM)
            {
                throw new Exception("This work item is locked for billing and cannot be edited further.");
            }

            // Process developer checkbox lock selection
            if (request.DeveloperBillLock.HasValue)
            {
                workItem.DeveloperBillLock = request.DeveloperBillLock.Value;
                if (workItem.DeveloperBillLock)
                {
                    workItem.Status = "completed";
                    workItem.CompletedAt = DateTime.UtcNow;
                }
            }

            // Enforce manager-only billing field updates
            if (request.RaisedBillNumber != null || request.FixedBillNumber != null)
            {
                if (!isPM)
                {
                    throw new Exception("Only managers can set or update billing reference numbers.");
                }
                if (request.RaisedBillNumber != null) workItem.RaisedBillNumber = request.RaisedBillNumber;
                if (request.FixedBillNumber != null) workItem.FixedBillNumber = request.FixedBillNumber;
            }

            //var oldStatus = workItem.Status;
            //workItem.Status = request.Status;
            var oldStatus = workItem.Status;
            var isBugItem = workItem.WorkType.Equals("Bug", StringComparison.OrdinalIgnoreCase);
            workItem.Status = ResolveWorkItemStatus(request.Status, isBugItem);
            workItem.UpdatedAt = DateTime.UtcNow;

            // Reason / target release are only kept while the item sits in future_release.
            string? futureReleaseNote = null;
            if (movingToFutureRelease)
            {
                workItem.FutureReleaseReason = NullIfBlank(request.Reason);
                workItem.TargetRelease = NullIfBlank(request.TargetRelease);
                futureReleaseNote = BuildFutureReleaseNote(workItem.FutureReleaseReason, workItem.TargetRelease);
            }
            else
            {
                workItem.FutureReleaseReason = null;
                workItem.TargetRelease = null;
            }

            // Always save FixedBuild on the WorkItem itself for ALL work types
            if (!string.IsNullOrEmpty(request.FixedBuild))
            {
                workItem.FixedBuild = request.FixedBuild;
            }

            if (request.Status == "completed" || request.Status == "fixed" || request.Status == "testing_completed" || request.Status == "released")
                workItem.CompletedAt = DateTime.UtcNow;

            // Also sync FixedBuild to the linked Bug record if this is a Bug type
            if (workItem.WorkType.Equals("Bug", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(request.FixedBuild))
            {
                var bug = await _bugRepo.GetAsync(b => b.WorkItemId == workItem.Id);
                if (bug != null)
                {
                    bug.FixedBuild = request.FixedBuild;
                    bug.UpdatedAt = DateTime.UtcNow;
                    await _bugRepo.SaveAsync();
                }
            }

            await _workItemRepo.SaveAsync();

            // Status synchronization with parent epic
            if (workItem.ParentId.HasValue)
            {
                var parent = await _workItemRepo.GetAsync(p => p.Id == workItem.ParentId.Value);
                if (parent != null && parent.WorkType.Equals("Epic", StringComparison.OrdinalIgnoreCase))
                {
                    // If child transitions to in_progress, transition parent Epic to in_progress if not already active/resolved
                    if (request.Status.Equals("in_progress", StringComparison.OrdinalIgnoreCase) && 
                        !parent.Status.Equals("in_progress", StringComparison.OrdinalIgnoreCase) && 
                        !parent.Status.Equals("completed", StringComparison.OrdinalIgnoreCase) && 
                        !parent.Status.Equals("closed", StringComparison.OrdinalIgnoreCase))
                    {
                        var oldParentStatus = parent.Status;
                        parent.Status = "in_progress";
                        parent.UpdatedAt = DateTime.UtcNow;
                        await _workItemRepo.SaveAsync();
                        await LogActivityAsync(parent.Id, "StatusChanged", oldParentStatus, "in_progress", byUserId);
                    }
                    // If child transitions to resolved/completed, auto-resolve parent Epic if all children are now resolved/completed
                    else if (request.Status.Equals("completed", StringComparison.OrdinalIgnoreCase) || 
                             request.Status.Equals("closed", StringComparison.OrdinalIgnoreCase))
                    {
                        var siblingWorkItems = await _workItemRepo.Query()
                            .Where(w => w.ParentId == parent.Id && w.Id != workItem.Id)
                            .ToListAsync();

                        var allSiblingsCompleted = siblingWorkItems.All(w => 
                            w.Status.Equals("completed", StringComparison.OrdinalIgnoreCase) || 
                            w.Status.Equals("closed", StringComparison.OrdinalIgnoreCase) || 
                            w.Status.Equals("fixed", StringComparison.OrdinalIgnoreCase));

                        if (allSiblingsCompleted)
                        {
                            var oldParentStatus = parent.Status;
                            parent.Status = "completed";
                            parent.CompletedAt = DateTime.UtcNow;
                            parent.UpdatedAt = DateTime.UtcNow;
                            await _workItemRepo.SaveAsync();
                            await LogActivityAsync(parent.Id, "StatusChanged", oldParentStatus, "completed", byUserId);
                        }
                    }
                }
            }

            // ── Activity log: StatusChanged ───────────────────────────────────
            // A move to future_release is always logged (even if re-saved with a new reason), with the reason as the note.
            if (byUserId > 0 && (oldStatus != request.Status || movingToFutureRelease))
            {
                var statusLog = new WorkItemActivityLog
                {
                    WorkItemId = workItemId,
                    Action = "StatusChanged",
                    FromStatus = oldStatus,
                    ToStatus = movingToFutureRelease ? FutureReleaseStatus : request.Status,
                    ByUserId = byUserId,
                    Note = futureReleaseNote,
                    Timestamp = DateTime.UtcNow
                };
                await _activityRepo.AddAsync(statusLog);
                await _activityRepo.SaveAsync();
            }

            if (movingToFutureRelease)
                await NotifyMovedToFutureReleaseAsync(workItem, userObj, futureReleaseNote!);
            // ─────────────────────────────────────────────────────────────────

            // If it is a Bug, sync status with the corresponding Bug record
            if (workItem.WorkType.Equals("Bug", StringComparison.OrdinalIgnoreCase))
            {
                var bug = await _bugRepo.GetAsync(b => b.WorkItemId == workItemId);
                if (bug != null)
                {
                    bug.Status = MapWorkItemStatusToBugStatus(request.Status);
                    bug.UpdatedAt = DateTime.UtcNow;
                    if (bug.Status == "fixed") bug.FixedAt = DateTime.UtcNow;
                    if (bug.Status == "closed") bug.ClosedAt = DateTime.UtcNow;
                    await _bugRepo.SaveAsync();
                }
            }

            var updated = await _workItemRepo.Query()
                .Include(w => w.Project)
                .Include(w => w.AssignedTo)
                .Include(w => w.CreatedBy)
                .FirstOrDefaultAsync(w => w.Id == workItemId);

            return MapWorkItemToDto(updated!);
        }

        private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        /// <summary>"Moved to future release", then the reason and target release when given.</summary>
        public static string BuildFutureReleaseNote(string? reason, string? targetRelease)
        {
            var note = "Moved to future release";
            if (!string.IsNullOrWhiteSpace(reason)) note += $": {reason.Trim()}";
            if (!string.IsNullOrWhiteSpace(targetRelease)) note += $" (target release: {targetRelease.Trim()})";
            return note;
        }

        /// <summary>
        /// In-app notification (the workspace bell) to the assignee, the reporter and the project's creator, minus
        /// whoever made the change. Only available when the Workspace feature is on. The status change is already
        /// saved by now, so a notification failure is logged and never fails the request.
        /// </summary>
        private async Task NotifyMovedToFutureReleaseAsync(WorkItem workItem, User? actor, string note)
        {
            if (_notifications == null || _workspaceDb == null) return;
            try
            {
                var recipients = new List<int>();
                if (workItem.AssignedToUserId.HasValue) recipients.Add(workItem.AssignedToUserId.Value);
                recipients.Add(workItem.CreatedByUserId);
                if (workItem.ProjectId.HasValue)
                {
                    var projectLead = await _projectRepo.Query()
                        .Where(p => p.Id == workItem.ProjectId.Value)
                        .Select(p => (int?)p.CreatedByUserId)
                        .FirstOrDefaultAsync();
                    if (projectLead.HasValue) recipients.Add(projectLead.Value);
                }
                recipients = recipients.Where(id => id > 0 && id != actor?.Id).Distinct().ToList();
                if (recipients.Count == 0) return;

                var by = actor != null ? $" by {actor.Name}" : "";
                _notifications.Queue(recipients, "work_item_future_release",
                    $"{workItem.WorkNumber} \"{workItem.Title}\" was moved to future release{by}. {note}",
                    null); // no deep link: the work item route lives in the frontend
                await _workspaceDb.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Could not send future-release notification for work item {WorkItemId}", workItem.Id);
            }
        }

        /// <summary>Stored in WorkItem.Team when a requirement is assigned to the Marketing Team.</summary>
        public const string MarketingTeamName = "Marketing Team";

        public async Task<WorkItemResponseDto?> ReassignWorkItemAsync(int workItemId, ReassignWorkItemRequestDto request, int byUserId = 0)
        {
            var workItem = await _workItemRepo.GetAsync(w => w.Id == workItemId);
            if (workItem == null) return null;

            var oldAssigneeId = workItem.AssignedToUserId;
            var newAssigneeId = (request.AssignedToUserId.HasValue && request.AssignedToUserId.Value > 0)
                ? request.AssignedToUserId
                : null;

            // "Marketing Team" is a team assignment: no individual assignee, the team name is kept in Team.
            var toMarketingTeam = !newAssigneeId.HasValue
                && string.Equals(request.AssignedTeam?.Trim(), MarketingTeamName, StringComparison.OrdinalIgnoreCase);
            workItem.AssignedToUserId = newAssigneeId;
            if (toMarketingTeam) workItem.Team = MarketingTeamName;
            else if (string.Equals(workItem.Team, MarketingTeamName, StringComparison.OrdinalIgnoreCase)) workItem.Team = null; // now a person, or unassigned
            workItem.UpdatedAt = DateTime.UtcNow;

            await _workItemRepo.SaveAsync();

            // ── Activity log: Reassigned / Unassigned ─────────────────────────
            var action = !newAssigneeId.HasValue ? "Unassigned" : (oldAssigneeId.HasValue ? "Reassigned" : "Assigned");
            var reassignLog = new WorkItemActivityLog
            {
                WorkItemId = workItemId,
                Action = action,
                FromUserId = oldAssigneeId,
                ToUserId = newAssigneeId,
                ByUserId = byUserId > 0 ? byUserId : (oldAssigneeId ?? 1),
                Timestamp = DateTime.UtcNow
            };
            await _activityRepo.AddAsync(reassignLog);
            await _activityRepo.SaveAsync();
            // ─────────────────────────────────────────────────────────────────

            // If it is a Bug, sync assignee with the corresponding Bug record
            if (workItem.WorkType.Equals("Bug", StringComparison.OrdinalIgnoreCase))
            {
                var bug = await _bugRepo.GetAsync(b => b.WorkItemId == workItemId);
                if (bug != null)
                {
                    bug.AssignedToUserId = newAssigneeId;
                    bug.UpdatedAt = DateTime.UtcNow;
                    await _bugRepo.SaveAsync();
                }
            }

            var updated = await _workItemRepo.Query()
                .Include(w => w.Project)
                .Include(w => w.AssignedTo)
                .Include(w => w.CreatedBy)
                .FirstOrDefaultAsync(w => w.Id == workItemId);

            return MapWorkItemToDto(updated!);
        }

        public async Task<WorkItemResponseDto?> GetWorkItemByIdAsync(int workItemId)
        {
            var workItem = await _workItemRepo.Query()
                .Include(w => w.Project)
                .Include(w => w.AssignedTo)
                .Include(w => w.CreatedBy)
                .FirstOrDefaultAsync(w => w.Id == workItemId);

            if (workItem == null) return null;
            return MapWorkItemToDto(workItem);
        }

        public async Task<WorkItemResponseDto?> UpdateWorkItemDueDateAsync(int workItemId, UpdateWorkItemDueDateRequestDto request)
        {
            var workItem = await _workItemRepo.GetAsync(w => w.Id == workItemId);
            if (workItem == null) return null;

            workItem.DueDate = request.DueDate.HasValue ? DateTime.SpecifyKind(request.DueDate.Value, DateTimeKind.Utc) : null;
            workItem.UpdatedAt = DateTime.UtcNow;

            await _workItemRepo.SaveAsync();

            var updated = await _workItemRepo.Query()
                .Include(w => w.Project)
                .Include(w => w.AssignedTo)
                .Include(w => w.CreatedBy)
                .FirstOrDefaultAsync(w => w.Id == workItemId);

            return MapWorkItemToDto(updated!);
        }

        public async Task<bool> DeleteProjectAsync(int projectId)
        {
            var project = await _projectRepo.GetAsync(p => p.Id == projectId);
            if (project == null) return false;

            _projectRepo.Remove(project);
            await _projectRepo.SaveAsync();
            return true;
        }

        public async Task<List<WorkItemActivityLogDto>> GetWorkItemActivityAsync(int workItemId)
        {
            var logs = await _activityRepo.Query()
                .Include(a => a.ByUser)
                .Include(a => a.FromUser)
                .Include(a => a.ToUser)
                .Where(a => a.WorkItemId == workItemId)
                .OrderBy(a => a.Timestamp)
                .ToListAsync();

            return logs.Select(a => new WorkItemActivityLogDto
            {
                Id        = a.Id,
                Action    = a.Action,
                FromUser  = a.FromUser?.Name,
                ToUser    = a.ToUser?.Name,
                FromStatus = a.FromStatus,
                ToStatus = a.ToStatus,
                FieldName = a.FieldName,
                OldValue = a.OldValue,
                NewValue = a.NewValue,
                ByUser = a.ByUser?.Name ?? "System",
                Note      = a.Note,
                Timestamp = a.Timestamp
            }).ToList();
        }

        /// <summary>
        /// Returns all work items the user was EVER involved in via the activity log
        /// (created, assigned, reassigned from/to) — even after they were reassigned away.
        /// This lets Employee 1 see history of tasks they previously owned.
        /// </summary>
        public async Task<List<WorkItemResponseDto>> GetInvolvedWorkItemsAsync(int userId)
        {
            // Find all workItemIds where this user appears in the activity log
            var involvedWorkItemIds = await _activityRepo.Query()
                .Where(a =>
                    a.FromUserId == userId ||
                    a.ToUserId   == userId ||
                    a.ByUserId   == userId)
                .Select(a => a.WorkItemId)
                .Distinct()
                .ToListAsync();

            if (!involvedWorkItemIds.Any())
                return [];

            // Fetch the full work items (excluding ones currently assigned to this user — those show in MyTasks)
            var items = await _workItemRepo.Query()
                .Include(w => w.Project).ThenInclude(p => p.Client)
                .Include(w => w.Module).ThenInclude(m => m.Product)
                .Include(w => w.AssignedTo)
                .Include(w => w.CreatedBy)
                .Where(w => involvedWorkItemIds.Contains(w.Id) && w.AssignedToUserId != userId)
                .OrderByDescending(w => w.CreatedAt).ThenByDescending(w => w.Id) // not UpdatedAt: editing an item must not move it to the top
                .ToListAsync();

            var parentIds = items.Where(w => w.ParentId.HasValue).Select(w => w.ParentId!.Value).Distinct().ToList();
            var parents = await _workItemRepo.Query().Where(p => parentIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id);

            return items.Select(w => MapWorkItemToDto(w, parents)).ToList();
        }

        public async Task<List<EmployeeFullDto>> GetAllEmployeesFullAsync()
        {
            var employees = await _userRepo.Query()
                .OrderBy(u => u.CreatedAt)
                .ToListAsync();

            return employees.Select(e => new EmployeeFullDto
            {
                Id = e.Id,
                Name = e.Name,
                Email = e.Email,
                Mobile = e.Mobile,
                IsActive = e.IsActive,
                CreatedAt = e.CreatedAt,
                UserType = e.UserType
            }).ToList();
        }

        public async Task<ProjectResponseDto?> UpdateProjectMembersAsync(int projectId, UpdateProjectMembersRequestDto request)
        {
            var project = await _projectRepo.Query()
                .Include(p => p.AssignedEmployees)
                .FirstOrDefaultAsync(p => p.Id == projectId);

            if (project == null)
            {
                var product = await _productRepo.Query()
                    .Include(pr => pr.Project)
                        .ThenInclude(p => p.AssignedEmployees)
                    .FirstOrDefaultAsync(pr => pr.Id == projectId);

                if (product != null)
                {
                    if (product.ProjectId.HasValue && product.ProjectId.Value > 0)
                    {
                        project = await _projectRepo.Query()
                            .Include(p => p.AssignedEmployees)
                            .FirstOrDefaultAsync(p => p.Id == product.ProjectId.Value);
                    }

                    if (project == null)
                    {
                        var projectNumbers = await _projectRepo.Query().Select(p => p.ProjectNumber).ToListAsync();
                        var prjNumber = SequenceHelper.GenerateNextNumber(projectNumbers, "PRJ");
                        project = new Project
                        {
                            ProjectNumber = prjNumber,
                            Name = product.Name,
                            Description = product.Description,
                            Status = "active",
                            CreatedByUserId = 1,
                            CreatedAt = DateTime.UtcNow,
                            UpdatedAt = DateTime.UtcNow
                        };
                        await _projectRepo.AddAsync(project);
                        await _projectRepo.SaveAsync();

                        product.ProjectId = project.Id;
                        await _productRepo.SaveAsync();
                    }
                }
            }

            if (project == null) return null;

            project.AssignedEmployees.Clear();

            if (request.AssignedEmployeeIds != null && request.AssignedEmployeeIds.Any())
            {
                var employees = await _userRepo.Query()
                    .Where(u => request.AssignedEmployeeIds.Contains(u.Id))
                    .ToListAsync();
                project.AssignedEmployees = employees;
            }

            project.UpdatedAt = DateTime.UtcNow;
            await _projectRepo.SaveAsync();

            return MapProjectToDto(project);
        }

        public async Task<ProjectResponseDto?> UpdateProjectAsync(int projectId, UpdateProjectRequestDto request)
        {
            var project = await _projectRepo.Query()
                .Include(p => p.AssignedEmployees)
                .Include(p => p.Client)
                .FirstOrDefaultAsync(p => p.Id == projectId);

            if (project == null) return null;

            var nameExists = await _projectRepo.Query()
                .AnyAsync(p => p.Id != projectId && p.Name.ToLower() == request.Name.Trim().ToLower());
            if (nameExists)
            {
                throw new Exception("A project with this name already exists.");
            }

            project.Name = request.Name;
            project.Description = request.Description;
            project.Status = request.Status;
            project.ClientId = request.ClientId;
            project.UpdatedAt = DateTime.UtcNow;

            await _projectRepo.SaveAsync();

            var product = await _productRepo.GetAsync(p => p.ProjectId == projectId);
            if (product != null)
            {
                product.Name = request.Name;
                product.Description = request.Description ?? "Auto-generated product for project";
                product.UpdatedAt = DateTime.UtcNow;
                await _productRepo.SaveAsync();
            }

            return MapProjectToDto(project);
        }

        private async Task LogActivityAsync(int workItemId, string action, string? oldStatus, string? toStatus, int byUserId)
        {
            if (byUserId <= 0) return;
            var log = new WorkItemActivityLog
            {
                WorkItemId = workItemId,
                Action = action,
                FromStatus = oldStatus,
                ToStatus = toStatus,
                ByUserId = byUserId,
                Timestamp = DateTime.UtcNow
            };
            await _activityRepo.AddAsync(log);
            await _activityRepo.SaveAsync();
        }

        // Client Modules
        public async Task<List<ClientModuleDto>> GetClientModulesByClientAsync(int clientId)
        {
            var modules = await _clientModuleRepo.Query()
                .Include(cm => cm.Client)
                .Where(cm => cm.ClientId == clientId)
                .OrderBy(cm => cm.Name)
                .Select(cm => new ClientModuleDto
                {
                    Id = cm.Id,
                    ClientModuleNumber = cm.ClientModuleNumber,
                    Name = cm.Name,
                    Description = cm.Description,
                    ClientId = cm.ClientId,
                    ClientName = cm.Client != null ? cm.Client.Name : string.Empty,
                    CreatedAt = cm.CreatedAt
                })
                .ToListAsync();

            return modules;
        }

        public async Task<ClientModuleDto> CreateClientModuleAsync(CreateClientModuleRequestDto request)
        {
            if (string.IsNullOrWhiteSpace(request.Name))
                throw new Exception("Client module name is required");

            var clientExists = await _clientRepo.Query().AnyAsync(c => c.Id == request.ClientId);
            if (!clientExists)
                throw new Exception("Client not found");

            const int maxRetries = 10;
            for (int attempt = 0; attempt < maxRetries; attempt++)
            {
                var existingNumbers = await _clientModuleRepo.Query().Select(cm => cm.ClientModuleNumber).ToListAsync();
                var clientModuleNumber = SequenceHelper.GenerateNextNumber(existingNumbers, "CMD");

                var cm = new ClientModule
                {
                    ClientModuleNumber = clientModuleNumber,
                    Name = request.Name.Trim(),
                    Description = request.Description?.Trim(),
                    ClientId = request.ClientId,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                };

                try
                {
                    await _clientModuleRepo.AddAsync(cm);
                    await _clientModuleRepo.SaveAsync();

                    var created = await _clientModuleRepo.Query()
                        .Include(c => c.Client)
                        .FirstOrDefaultAsync(c => c.Id == cm.Id);

                    return new ClientModuleDto
                    {
                        Id = created!.Id,
                        ClientModuleNumber = created.ClientModuleNumber,
                        Name = created.Name,
                        Description = created.Description,
                        ClientId = created.ClientId,
                        ClientName = created.Client?.Name ?? string.Empty,
                        CreatedAt = created.CreatedAt
                    };
                }
                catch (DbUpdateException) when (attempt < maxRetries - 1)
                {
                    _clientModuleRepo.Detach(cm);
                }
            }

            throw new InvalidOperationException("Failed to generate a unique client module code. Please try again.");
        }

        public async Task<ClientModuleDto?> UpdateClientModuleAsync(int clientModuleId, UpdateClientModuleRequestDto request)
        {
            if (string.IsNullOrWhiteSpace(request.Name))
                throw new Exception("Client module name is required");

            var cm = await _clientModuleRepo.GetAsync(c => c.Id == clientModuleId);
            if (cm == null) return null;

            var exists = await _clientModuleRepo.Query().AnyAsync(c => c.Id != clientModuleId && c.ClientId == request.ClientId && c.Name.ToLower() == request.Name.Trim().ToLower());
            if (exists)
                throw new Exception("A client module with this name already exists for this client");

            cm.Name = request.Name.Trim();
            cm.Description = request.Description?.Trim();
            cm.ClientId = request.ClientId;
            cm.UpdatedAt = DateTime.UtcNow;

            await _clientModuleRepo.SaveAsync();

            var updated = await _clientModuleRepo.Query()
                .Include(c => c.Client)
                .FirstOrDefaultAsync(c => c.Id == cm.Id);

            return new ClientModuleDto
            {
                Id = updated!.Id,
                ClientModuleNumber = updated.ClientModuleNumber,
                Name = updated.Name,
                Description = updated.Description,
                ClientId = updated.ClientId,
                ClientName = updated.Client?.Name ?? string.Empty,
                CreatedAt = updated.CreatedAt
            };
        }

        public async Task<bool> DeleteClientModuleAsync(int clientModuleId)
        {
            var cm = await _clientModuleRepo.GetAsync(c => c.Id == clientModuleId);
            if (cm == null) return false;

            _clientModuleRepo.Remove(cm);
            await _clientModuleRepo.SaveAsync();
            return true;
        }

        // Parent-based WorkItem fetching (Structure A: Module / Structure B: Client Module / Product)
        public async Task<List<WorkItemResponseDto>> GetWorkItemsByParentAsync(int? moduleId, int? clientModuleId, int? productId, int userId, string userRole)
        {
            var query = _workItemRepo.Query()
                .Include(w => w.Project)
                    .ThenInclude(p => p.Client)
                .Include(w => w.Module)
                    .ThenInclude(m => m.Product)
                .Include(w => w.ClientModule)
                    .ThenInclude(cm => cm.Client)
                    .ThenInclude(c => c.Product)
                .Include(w => w.AssignedTo)
                .Include(w => w.CreatedBy)
                .AsQueryable();

            if (clientModuleId.HasValue && clientModuleId.Value > 0)
            {
                query = query.Where(w => w.ClientModuleId == clientModuleId.Value);
            }
            else if (moduleId.HasValue && moduleId.Value > 0)
            {
                query = query.Where(w => w.ModuleId == moduleId.Value);
            }
            else if (productId.HasValue && productId.Value > 0)
            {
                var prod = await _productRepo.GetAsync(p => p.Id == productId.Value);
                var linkedProjectId = prod?.ProjectId;
                query = query.Where(w => (w.Module != null && w.Module.ProductId == productId.Value) ||
                                         (w.ClientModule != null && w.ClientModule.Client != null && w.ClientModule.Client.ProductId == productId.Value) ||
                                         (linkedProjectId.HasValue && w.ProjectId == linkedProjectId.Value));
            }

            var items = await query.OrderByDescending(w => w.CreatedAt).ToListAsync();

            var parentIds = items.Where(w => w.ParentId.HasValue).Select(w => w.ParentId!.Value).Distinct().ToList();
            var parents = await _workItemRepo.Query().Where(p => parentIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id);

            return items.Select(w => MapWorkItemToDto(w, parents)).ToList();
        }

        public async Task<PagedResult<WorkItemResponseDto>> GetWorkItemsByParentPagedAsync(int? moduleId, int? clientModuleId, int? productId, int page, int pageSize, string? status, string? search, string? assignedTo = null, string? dueDate = null)
        {
            var query = _workItemRepo.Query()
                .Include(w => w.Project)
                    .ThenInclude(p => p.Client)
                .Include(w => w.Module)
                    .ThenInclude(m => m.Product)
                .Include(w => w.ClientModule)
                    .ThenInclude(cm => cm.Client)
                    .ThenInclude(c => c.Product)
                .Include(w => w.AssignedTo)
                .Include(w => w.CreatedBy)
                .AsQueryable();

            if (clientModuleId.HasValue && clientModuleId.Value > 0)
            {
                query = query.Where(w => w.ClientModuleId == clientModuleId.Value);
            }
            else if (moduleId.HasValue && moduleId.Value > 0)
            {
                query = query.Where(w => w.ModuleId == moduleId.Value);
            }
            else if (productId.HasValue && productId.Value > 0)
            {
                var prod = await _productRepo.GetAsync(p => p.Id == productId.Value);
                var linkedProjectId = prod?.ProjectId;
                query = query.Where(w => (w.Module != null && w.Module.ProductId == productId.Value) ||
                                         (w.ClientModule != null && w.ClientModule.Client != null && w.ClientModule.Client.ProductId == productId.Value) ||
                                         (linkedProjectId.HasValue && w.ProjectId == linkedProjectId.Value));
            }

            if (!string.IsNullOrWhiteSpace(status) && status != "all")
            {
                var statuses = ResolveStatusFilter(status);
                query = query.Where(w => statuses.Contains(w.Status));
            }

            if (!string.IsNullOrWhiteSpace(assignedTo) && assignedTo != "all")
            {
                if (assignedTo == "unassigned")
                    query = query.Where(w => w.AssignedToUserId == null);
                else
                    query = query.Where(w => w.AssignedTo != null && w.AssignedTo.Name == assignedTo);
            }

            if (!string.IsNullOrWhiteSpace(dueDate) && DateOnly.TryParse(dueDate, out var parsedDueDate))
            {
                var startDate = parsedDueDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
                var endDate = parsedDueDate.ToDateTime(TimeOnly.MaxValue, DateTimeKind.Utc);
                query = query.Where(w => w.DueDate.HasValue && w.DueDate.Value >= startDate && w.DueDate.Value <= endDate);
            }

            if (!string.IsNullOrWhiteSpace(search))
                query = query.Where(w => w.Title.Contains(search) || w.WorkNumber.Contains(search));

            var totalCount = await query.CountAsync();
            var items = await query
                .OrderByDescending(w => w.CreatedAt)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();

            var parentIds = items.Where(w => w.ParentId.HasValue).Select(w => w.ParentId!.Value).Distinct().ToList();
            var parents = await _workItemRepo.Query().Where(p => parentIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id);

            return new PagedResult<WorkItemResponseDto>
            {
                Items = items.Select(w => MapWorkItemToDto(w, parents)).ToList(),
                TotalCount = totalCount,
                Page = page,
                PageSize = pageSize
            };
        }
    }
}
