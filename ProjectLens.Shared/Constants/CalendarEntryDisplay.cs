namespace ProjectLens.Shared.Constants;

// Presentation only: the existing day-off checkbox determines the view and color.
public static class CalendarEntryDisplay
{
    public static string Label(bool nonWorking) => nonWorking ? "Holiday" : "Event";
    public static string CssClass(bool nonWorking) => nonWorking ? "public-holiday" : "office-event";
    public static string Icon(bool nonWorking) => nonWorking ? "celebration" : "groups";
}
