using Weltgleis.Core.Variables;

namespace Weltgleis.Core.Timetables;

/// <summary>Publishes the timetable in the variable registry. Without one the times are -1 and the texts empty.</summary>
public static class TimetableVariables
{
    private const double Day = 24 * 3600;

    public static void Register(VariableRegistry registry, Func<Journey?> journey)
    {
        void Time(string name, Func<Journey, double?> read) =>
            registry.Add(new Variable(name, VariableKind.Number, "s", () => journey() is { } j && read(j) is { } time ? time % Day : -1));

        registry.Add(new Variable("timetable.task", VariableKind.Integer, "", () => (int)(journey()?.Task ?? JourneyTask.None)));
        registry.Add(new Variable("timetable.delay", VariableKind.Number, "s", () => journey()?.Delay ?? 0));
        registry.Add(new Variable("timetable.points", VariableKind.Integer, "", () => journey()?.Points ?? 0));
        registry.Add(new Variable("timetable.here.name", () => journey()?.Here?.Plan.Name ?? ""));
        Time("timetable.here.departure", j => j.Here?.Plan.Departure);
        registry.Add(new Variable("timetable.next.name", () => journey()?.Next?.Plan.Name ?? ""));
        Time("timetable.next.arrival", j => j.Next?.Plan.Arrival);
        Time("timetable.next.departure", j => j.Next?.Plan.Departure);
    }
}
