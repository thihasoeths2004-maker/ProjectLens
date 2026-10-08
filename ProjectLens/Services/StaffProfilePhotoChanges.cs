namespace ProjectLens.Services;

// Scoped to the current Blazor circuit, so another signed-in user cannot receive this update.
public sealed class StaffProfilePhotoChanges
{
    public event Action<StaffProfile>? Saved;

    public void NotifySaved(StaffProfile profile) => Saved?.Invoke(profile);
}
