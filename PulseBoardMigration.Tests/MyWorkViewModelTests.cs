using PulseBoardMigration.Models;
using Xunit;

namespace PulseBoardMigration.Tests;

public class MyWorkViewModelTests
{
    [Fact]
    public void ActiveAssignmentBelongsToCurrentUser()
    {
        var user = Guid.NewGuid();
        var task = Guid.NewGuid();
        var mine = new TaskAssignment { Id = Guid.NewGuid(), TaskId = task, ToUserId = user, Status = "accepted" };
        var model = new MyWorkViewModel
        {
            CurrentUserId = user,
            Assignments = new() { mine, new TaskAssignment { TaskId = task, ToUserId = Guid.NewGuid(), Status = "accepted", CreatedAt = DateTime.UtcNow.AddMinutes(1) } }
        };
        Assert.Equal(mine.Id, model.ActiveAssignment(task)?.Id);
    }

    [Fact]
    public void PendingAssignmentAppearsAsActiveWork()
    {
        var userId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var model = new MyWorkViewModel
        {
            CurrentUserId = userId,
            Tasks = new()
            {
                new PulseTask
                {
                    Id = taskId, AssignedTo = userId, Status = "todo", WorkflowState = "inbox",
                    Title = "Nova atribuição"
                }
            },
            Assignments = new()
            {
                new TaskAssignment
                {
                    Id = Guid.NewGuid(), TaskId = taskId, ToUserId = userId, Status = "pending",
                    CreatedAt = DateTime.UtcNow
                }
            }
        };

        Assert.Single(model.ActiveTasks);
    }

    [Fact]
    public void AttentionCountUsesOneConsistentSetOfRules()
    {
        var userId = Guid.NewGuid();
        var pendingTaskId = Guid.NewGuid();
        var urgentTaskId = Guid.NewGuid();
        var reviewTaskId = Guid.NewGuid();
        var model = new MyWorkViewModel
        {
            CurrentUserId = userId,
            Tasks = new()
            {
                new PulseTask { Id = pendingTaskId, AssignedTo = userId, Status = "todo", WorkflowState = "inbox", Title = "Pendente" },
                new PulseTask { Id = urgentTaskId, AssignedTo = userId, Status = "in-progress", WorkflowState = "in_progress", DueDate = DateTime.UtcNow.Date.AddDays(-1), Title = "Atrasada" },
                new PulseTask { Id = reviewTaskId, AcceptanceBy = userId, AssignedTo = Guid.NewGuid(), Status = "homologation", WorkflowState = "waiting_review", Title = "Revisão" }
            },
            Assignments = new()
            {
                new TaskAssignment { Id = Guid.NewGuid(), TaskId = pendingTaskId, ToUserId = userId, Status = "pending", CreatedAt = DateTime.UtcNow }
            }
        };

        Assert.Single(model.UrgentTasks);
        Assert.Single(model.ActiveTasks, x => x.Id == pendingTaskId);
        Assert.Equal(1, model.AttentionCount);
    }
}
