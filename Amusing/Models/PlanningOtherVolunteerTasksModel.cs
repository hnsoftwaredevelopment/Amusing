namespace Amusing.Models;

public class PlanningOtherVolunteerTasksModel
{
    public int PersonId { get; set; }
    public string TaskName { get; set; }
    public string Volunteer { get; set; }
    public TimeOnly? StartTime { get; set; }
    public TimeOnly? EndTime { get; set; }
}
