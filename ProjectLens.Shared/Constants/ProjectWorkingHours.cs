namespace ProjectLens.Shared.Constants;

public static class ProjectWorkingHours
{
    public const decimal Default = 7.5m;

    public static string? Validate(decimal? value) => value switch
    {
        null => "Enter working hours per day.",
        <= 0 or > 24 => "Working hours per day must be greater than 0 and no more than 24.",
        _ when decimal.Round(value.Value, 2) != value.Value => "Use no more than two decimal places.",
        _ => null
    };
}
