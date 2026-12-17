namespace PulseBoardMigration.Models;

public record CalendarViewModel(DateTime Month, Guid? TeamId, Guid? PersonId,
    List<PulseTask> Tasks, List<Profile> People, List<Team> Teams, List<Board> Boards)
{
    public bool Matches(PulseTask task)
    {
        var team = task.CustomFields.TryGetValue("activity_team", out var value)
            ? value?.ToString()
            : People.FirstOrDefault(p => p.Id == task.AssignedTo)?.TeamId?.ToString();
        return (!TeamId.HasValue || team == TeamId.ToString()) &&
            (!PersonId.HasValue || task.AssignedTo == PersonId);
    }
}
