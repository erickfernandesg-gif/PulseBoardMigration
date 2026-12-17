namespace PulseBoardMigration.Models;

public record ActivityGrid(List<PulseTask> Tasks, List<Board> Boards, List<Team> Teams,
    List<Profile> People, List<ClientAccount> Clients, Guid UserId, string Tab, int Year, string Month)
{
    public static readonly string[] Projects = { "Advanced", "Mensal", "Orçamentos", "Projeto Advanced",
        "Projeto Escopo", "Refatoração", "Suporte", "Metas", "Melhoria", "Ajuste" };
    public string? TeamOf(PulseTask task) => task.CustomFields.TryGetValue("activity_team", out var team)
        ? team?.ToString() : People.FirstOrDefault(p => p.Id == task.AssignedTo)?.TeamId?.ToString();
}
