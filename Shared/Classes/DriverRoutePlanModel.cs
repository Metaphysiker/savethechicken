namespace Shared.Classes;

public class DriverRoutePlanModel
{
    public string DriverName { get; set; } = "";
    public List<MeetingLocationScheduleDayGroup> Days { get; set; } = new();
}
