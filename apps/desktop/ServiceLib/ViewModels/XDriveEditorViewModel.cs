namespace ServiceLib.ViewModels;

public sealed class XDriveEditorViewModel(ProfileItem? existing = null)
{
    public ProfileItem? Existing { get; } = existing;
}
