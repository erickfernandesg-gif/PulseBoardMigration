namespace PulseBoardMigration.Models;

public record OccupationBucket(DateTime Start, DateTime End, decimal Planned, int Capacity, int Logged = 0)
{
    public string Ratio => Capacity > 0 ? $"{Planned / Capacity:P0}" : Planned > 0 ? "Sem capacidade" : "—";
}
public record OccupationPerson(Profile Person, List<OccupationBucket> Weeks)
{
    public decimal Planned => Weeks.Sum(w => w.Planned);
    public int Capacity => Weeks.Sum(w => w.Capacity);
}
public record OccupationActivity(PulseTask Task, decimal Planned, int Logged);
public record MonthlyOccupation(DateTime Month, List<OccupationBucket> Periods, List<OccupationPerson> People,
    Profile? SelectedPerson, int? SelectedWeek, List<OccupationBucket> Chart, List<OccupationActivity> Activities);
