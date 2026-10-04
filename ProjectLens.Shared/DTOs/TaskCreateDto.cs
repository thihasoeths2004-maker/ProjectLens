namespace ProjectLens.Shared.DTOs
{
    public class TaskCreateDto
    {
        public int ProjectId { get; set; }

        public string Name { get; set; } = string.Empty;

        public List<TaskPhaseCreateDto> Phases { get; set; } = new();
    }
}