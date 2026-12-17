using PulseBoardMigration.Domain;
using PulseBoardMigration.Models;
using Xunit;

namespace PulseBoardMigration.Tests;

public class TaskCompletionRulesTests
{
    [Fact]
    public void OriginalExecutorFinishesActivity()
    {
        var user = Guid.NewGuid();
        var current = new TaskAssignment { Id = Guid.NewGuid(), TaskId = Guid.NewGuid(), ToUserId = user, Status = "accepted" };
        var task = new PulseTask { Id = current.TaskId, AssignedTo = user, Status = "todo" };
        Assert.Equal("finish", TaskCompletionRules.Plan(current, task, new[] { current }).Mode);
    }

    [Fact]
    public void ChainedHandoffReturnsToPreviousExecutorAndPreservesChain()
    {
        var a = Guid.NewGuid(); var b = Guid.NewGuid(); var c = Guid.NewGuid(); var taskId = Guid.NewGuid();
        var root = new TaskAssignment { Id = Guid.NewGuid(), TaskId = taskId, ToUserId = a, Status = "completed" };
        var middle = new TaskAssignment { Id = Guid.NewGuid(), TaskId = taskId, FromUserId = a, ToUserId = b, Status = "completed", ReturnToAssignmentId = root.Id };
        var current = new TaskAssignment { Id = Guid.NewGuid(), TaskId = taskId, FromUserId = b, ToUserId = c, Status = "accepted", ReturnToAssignmentId = middle.Id };
        var plan = TaskCompletionRules.Plan(current, new PulseTask { Id = taskId, AssignedTo = c, Status = "todo" }, new[] { root, middle, current });
        Assert.Equal("return", plan.Mode); Assert.Equal(b, plan.ReturnTo); Assert.Equal(middle.Id, plan.ParentAssignmentId);
        Assert.Equal(a, plan.PreviousSender); Assert.Equal(root.Id, plan.PreviousAssignmentId);
    }

    [Fact]
    public void StaleOrMissingParentIsRejected()
    {
        var a = Guid.NewGuid(); var b = Guid.NewGuid();
        var current = new TaskAssignment { Id = Guid.NewGuid(), TaskId = Guid.NewGuid(), FromUserId = a, ToUserId = b, Status = "accepted", ReturnToAssignmentId = Guid.NewGuid() };
        var task = new PulseTask { Id = current.TaskId, AssignedTo = b, Status = "todo" };
        Assert.Throws<InvalidOperationException>(() => TaskCompletionRules.Plan(current, task, new[] { current }));
    }

    [Fact]
    public void LegacyHandoffSelectsMostRecentCompletedParent()
    {
        var a = Guid.NewGuid(); var b = Guid.NewGuid(); var taskId = Guid.NewGuid(); var now = DateTime.UtcNow;
        var older = new TaskAssignment { Id = Guid.NewGuid(), TaskId = taskId, ToUserId = a, Status = "completed", CreatedAt = now.AddMinutes(-3) };
        var parent = new TaskAssignment { Id = Guid.NewGuid(), TaskId = taskId, ToUserId = a, Status = "completed", CreatedAt = now.AddMinutes(-2) };
        var current = new TaskAssignment { Id = Guid.NewGuid(), TaskId = taskId, FromUserId = a, ToUserId = b, Status = "accepted", CreatedAt = now };
        var plan = TaskCompletionRules.Plan(current, new PulseTask { Id = taskId, AssignedTo = b, Status = "todo" }, new[] { older, current, parent });
        Assert.Equal(parent.Id, plan.ParentAssignmentId);
    }

    [Fact]
    public void TestingRoundCannotBeCompletedAsOrdinaryWork()
    {
        var user = Guid.NewGuid(); var current = new TaskAssignment { TaskId = Guid.NewGuid(), ToUserId = user, Status = "accepted" };
        var task = new PulseTask { Id = current.TaskId, AssignedTo = user, Status = "todo", CustomFields = new() { ["testing"] = true } };
        Assert.Throws<InvalidOperationException>(() => TaskCompletionRules.Plan(current, task, new[] { current }));
    }
}
