using Postgrest.Attributes;
using Postgrest.Models;

namespace PulseBoardMigration.Models;

[Table("task_field_history")]
public class TaskFieldHistory : BaseModel
{
    [PrimaryKey("id", false)] public Guid Id { get; set; }
    [Column("task_id")] public Guid TaskId { get; set; }
    [Column("board_id")] public Guid BoardId { get; set; }
    [Column("changed_by")] public Guid? ChangedBy { get; set; }
    [Column("field_name")] public string FieldName { get; set; } = string.Empty;
    [Column("old_value")] public object? OldValue { get; set; }
    [Column("new_value")] public object? NewValue { get; set; }
    [Column("created_at")] public DateTime CreatedAt { get; set; }
}

[Table("task_field_mirrors")]
public class TaskFieldMirror : BaseModel
{
    [PrimaryKey("id", false)] public Guid Id { get; set; }
    [Column("source_task_id")] public Guid SourceTaskId { get; set; }
    [Column("target_task_id")] public Guid TargetTaskId { get; set; }
    [Column("field_name")] public string FieldName { get; set; } = "status";
    [Column("is_active")] public bool IsActive { get; set; } = true;
    [Column("created_by")] public Guid CreatedBy { get; set; }
    [Column("created_at")] public DateTime CreatedAt { get; set; }
}

public class BoardOperationsViewModel
{
    public Board Board { get; set; } = new();
    public List<Board> Boards { get; set; } = new();
    public List<PulseTask> Tasks { get; set; } = new();
    public List<Profile> Profiles { get; set; } = new();
    public List<AutomationRule> Automations { get; set; } = new();
    public List<TaskFieldMirror> Mirrors { get; set; } = new();
    public List<TaskDependency> CrossDependencies { get; set; } = new();
    public List<TaskFieldHistory> FieldHistory { get; set; } = new();
}

public class AutomationEditorViewModel
{
    public Guid? BoardId { get; set; }
    public Board? Board { get; set; }
    public List<AutomationRule> Rules { get; set; } = new();
    public List<Profile> Profiles { get; set; } = new();
}

public class BoardImportPreviewViewModel
{
    public Guid BoardId { get; set; }
    public List<string> Headers { get; set; } = new();
    public List<Dictionary<string, string>> Rows { get; set; } = new();
    public string Payload { get; set; } = string.Empty;
}
