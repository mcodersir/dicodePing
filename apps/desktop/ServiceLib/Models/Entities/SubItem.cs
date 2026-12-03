namespace ServiceLib.Models.Entities;

[Serializable]
public class SubItem : EditorBindableModel
{
    [PrimaryKey]
    public string Id { get; set; }

    public string Remarks { get => field; set => SetEditorProperty(ref field, value); }

    public string Url { get => field; set => SetEditorProperty(ref field, value); }

    public string MoreUrl { get => field; set => SetEditorProperty(ref field, value); }

    public bool Enabled { get => field; set => SetEditorProperty(ref field, value); } = true;

    public string UserAgent { get => field; set => SetEditorProperty(ref field, value); } = string.Empty;

    public string? RequestHeaders { get; set; }

    public int Sort { get => field; set => SetEditorProperty(ref field, value); }

    public string? Filter { get => field; set => SetEditorProperty(ref field, value); }

    public int AutoUpdateInterval { get => field; set => SetEditorProperty(ref field, value); }

    public long UpdateTime { get; set; }

    public string? ConvertTarget { get => field; set => SetEditorProperty(ref field, value); }

    public string? PrevProfile { get; set; }

    public string? NextProfile { get; set; }

    public int? PreSocksPort { get => field; set => SetEditorProperty(ref field, value); }

    public string? Memo { get => field; set => SetEditorProperty(ref field, value); }

    public ECoreType? CustomCoreType { get; set; }

    public string? OverrideAddress { get; set; }
    public int? OverridePort { get; set; }

    public long UploadBytes { get; set; }
    public long DownloadBytes { get; set; }
    public long TotalBytes { get; set; }
    public long ExpireUnix { get; set; }
}
