namespace ServiceLib.Models.Dto;

public partial class CheckUpdateModel : ReactiveObject
{
    [Reactive] public partial bool? IsSelected { get; set; }
    public bool IsSelectable { get; set; } = true;
    public bool IsCheckPreRelease { get; set; }
    public bool ShowCheckPreRelease { get; set; }
    public ECoreType? CoreType { get; set; }
    [Reactive] public partial string? Remarks { get; set; }
    public string? FileName { get; set; }
    public bool? IsFinished { get; set; }
    public bool IsGeoFile { get; set; }
    public string CoreTypeForStorage => IsGeoFile ? "GeoFiles" : (CoreType?.ToString() ?? "");
    public string DisplayName => IsGeoFile ? "GeoFiles" : CoreType == ECoreType.v2rayN ? Global.AppName : (CoreType?.ToString() ?? "");
}
