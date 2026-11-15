namespace ProjectLens.Domain.Entities;

// Section access is separate from the actions available inside each section.
public static class ProjectDetailPermissions
{
    public const string Phases = "projects.phases";
    public const string History = "projects.history";

    public static bool IsSection(string key) => key is Phases or History;
}
