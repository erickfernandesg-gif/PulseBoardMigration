using PulseBoardMigration.Models;
using Xunit;

namespace PulseBoardMigration.Tests;

public class BoardDetailsFilterTests
{
    [Theory]
    [InlineData(null, null, "Atribuída,Colaboração")]
    [InlineData("inbox", "", "Sem ciclo")]
    [InlineData("", "", "Atribuída,Colaboração,Outra pessoa,Sem ciclo,Ciclo anterior")]
    [InlineData("", "other", "Colaboração,Outra pessoa,Ciclo anterior")]
    [InlineData("2099-01", "unknown", "Atribuída,Colaboração")]
    public void InitialTasksRespectTheSelectedCycleAndPerson(string? month, string? user, string expected)
    {
        const string currentMonth = "2026-12";
        var currentUser = Guid.NewGuid();
        var otherUser = Guid.NewGuid();
        var tasks = new List<PulseTask>
        {
            new() { Id = Guid.NewGuid(), Title = "Atribuída", AssignedTo = currentUser, TargetMonth = currentMonth },
            new() { Id = Guid.NewGuid(), Title = "Colaboração", AssignedTo = otherUser, TargetMonth = currentMonth },
            new() { Id = Guid.NewGuid(), Title = "Outra pessoa", AssignedTo = otherUser, TargetMonth = currentMonth },
            new() { Id = Guid.NewGuid(), Title = "Sem ciclo", AssignedTo = currentUser },
            new() { Id = Guid.NewGuid(), Title = "Ciclo anterior", AssignedTo = otherUser, TargetMonth = "2026-11" }
        };
        var model = new BoardDetailsViewModel
        {
            CurrentUserId = currentUser,
            Tasks = tasks,
            Profiles = new() { new() { Id = currentUser }, new() { Id = otherUser } },
            Collaborators = new() { new() { TaskId = tasks[1].Id, UserId = currentUser } }
        };

        model.InitializeFilters(currentMonth, month, user == "other" ? otherUser.ToString() : user);

        Assert.Equal(expected.Split(','),
            tasks.Where(task => model.InitiallyVisibleTasks.Contains(task.Id)).Select(task => task.Title));
    }
}
