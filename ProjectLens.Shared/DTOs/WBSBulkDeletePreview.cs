namespace ProjectLens.Shared.DTOs;

public sealed record WBSBulkDeletePreview(int ProjectId, string ProjectName, int Tasks,
    int PhaseDetails, int CustomValues, int Reviews, string Fingerprint);

public enum WBSBulkDeleteStep
{
    Checking,
    Reviews,
    CustomValues,
    PhaseDetails,
    Tasks,
    RecordingAudit
}

public sealed record WBSBulkDeleteProgress(WBSBulkDeleteStep Step, int Percent);
