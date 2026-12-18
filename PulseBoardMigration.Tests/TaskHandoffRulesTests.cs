using PulseBoardMigration.Domain;
using PulseBoardMigration.Models;
using Xunit;

namespace PulseBoardMigration.Tests;

public class TaskHandoffRulesTests
{
    private readonly Guid _sender = Guid.NewGuid();
    private readonly Guid _recipient = Guid.NewGuid();

    [Fact]
    public void TransferChoosesLatestOpenAssignmentForCurrentExecutor()
    {
        var task = new PulseTask { Id = Guid.NewGuid(), AssignedTo = _sender, Status = "todo" };
        var previous = Assignment(task.Id, _sender, "accepted", 2);
        var history = new[]
        {
            previous, Assignment(task.Id, _sender, "accepted", 1),
            Assignment(task.Id, _sender, "completed", 3), Assignment(task.Id, _recipient, "accepted", 4)
        };

        var plan = TaskHandoffRules.Plan(task, history,
            new(TaskHandoffKind.Handoff, _recipient, " review ", null, 20, " Revisar ", " Confirmar "), _sender, false);

        Assert.Equal(previous.Id, plan.PreviousAssignmentId);
        Assert.Equal("review", plan.Stage);
        Assert.Equal("Revisar", plan.Notes);
        Assert.Equal("Confirmar", plan.Criteria);
        Assert.Equal(20, plan.EstimatedMinutes);
    }

    [Fact]
    public void TestRequiresCurrentExecutorAndPreservesOriginAndInstructions()
    {
        var task = new PulseTask { Id = Guid.NewGuid(), AssignedTo = _sender, Status = "review" };
        var request = new TaskHandoffRequest(TaskHandoffKind.Test, _recipient, "testing", DateTime.UtcNow, 30, "Teste", "Cenário");

        Assert.Throws<InvalidOperationException>(() => TaskHandoffRules.Plan(task, Array.Empty<TaskAssignment>(), request, _recipient, true));
        var plan = TaskHandoffRules.Plan(task, Array.Empty<TaskAssignment>(), request, _sender, false);

        Assert.Equal("review", plan.TestOriginStage);
        Assert.Equal("testing", plan.Stage);
        Assert.Equal("Teste\n\nCenário", plan.Notes);
        Assert.Null(plan.DueDate);
        Assert.Equal(0, plan.EstimatedMinutes);
    }

    [Fact]
    public void QuestionStaysInCurrentStageAndRequiresExecutorOrManager()
    {
        var task = new PulseTask { Id = Guid.NewGuid(), AssignedTo = _sender, Status = "review", EstimatedMinutes = 40 };
        var request = new TaskHandoffRequest(TaskHandoffKind.Question, _recipient, "done", null, 0, " Qual valor? ", null);

        Assert.Throws<InvalidOperationException>(() => TaskHandoffRules.Plan(task, Array.Empty<TaskAssignment>(), request, _recipient, false));
        var plan = TaskHandoffRules.Plan(task, Array.Empty<TaskAssignment>(), request, _recipient, true);

        Assert.Equal("review", plan.Stage);
        Assert.Equal(40, plan.EstimatedMinutes);
        Assert.Equal("Qual valor?", plan.Notes);
    }

    [Theory]
    [InlineData("approve", null, "in_progress")]
    [InlineData("return", "Conferir total", "changes_requested")]
    public void FinishingTestUsesHistoricalAssignmentAndOrigin(string result, string? note, string expectedState)
    {
        var task = new PulseTask { Id = Guid.NewGuid(), AssignedTo = _recipient, Status = "testing" };
        var prior = Assignment(task.Id, _sender, "completed", 2);
        var round = Assignment(task.Id, _recipient, "accepted", 3);
        round.FromUserId = _sender;
        var history = new[] { Assignment(task.Id, _sender, "completed", 1), prior, round };

        var plan = TaskTestingRules.PlanReturn(task, round, _recipient, round.Id, "review", history, result, note);

        Assert.Equal(prior.Id, plan.PreviousAssignmentId);
        Assert.Equal(_sender, plan.ReturnTo);
        Assert.Equal("review", plan.OriginStage);
        Assert.Equal(expectedState, plan.Outcome.WorkflowState);
        Assert.Throws<InvalidOperationException>(() =>
            TaskTestingRules.PlanReturn(task, round, _sender, round.Id, "review", history, result, note));
        Assert.Throws<InvalidOperationException>(() =>
            TaskTestingRules.PlanReturn(task, round, _recipient, Guid.NewGuid(), "review", history, result, note));
    }

    private static TaskAssignment Assignment(Guid task, Guid recipient, string status, int day) =>
        new() { Id = Guid.NewGuid(), TaskId = task, ToUserId = recipient, Status = status,
            CreatedAt = new DateTime(2026, 12, day, 0, 0, 0, DateTimeKind.Utc) };
}
