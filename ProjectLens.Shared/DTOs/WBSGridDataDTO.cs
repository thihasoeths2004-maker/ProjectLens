namespace ProjectLens.Shared.DTOs
{
    // Metadata and rows share the same phase order for one grid load.
    public class WBSGridDataDTO
    {
        public List<WBSPhaseDTO> Phases { get; set; } = new();
        public List<WBSGridRowDTO> Rows { get; set; } = new();
        public bool HasTaskCustomValuesWhenGridEmpty { get; set; }
    }
}
