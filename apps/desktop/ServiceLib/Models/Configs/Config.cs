namespace ServiceLib.Models.Configs;

[Serializable]
public class Config
{
    #region property

    // Publish the ID and its process-local revision as one immutable value.
    [Serializable]
    private sealed record SelectionValue(string IndexId, long Revision);

    private SelectionValue _selection = new(null!, 0);

    public string IndexId
    {
        get => Volatile.Read(ref _selection).IndexId;
        set
        {
            while (true)
            {
                var old = Volatile.Read(ref _selection);
                if (string.Equals(old.IndexId, value, StringComparison.Ordinal)) return;

                var next = new SelectionValue(value, checked(old.Revision + 1));
                if (ReferenceEquals(Interlocked.CompareExchange(ref _selection, next, old), old)) return;
            }
        }
    }

    internal DesktopActiveSelection ReadActiveSelection()
    {
        var selection = Volatile.Read(ref _selection);
        return new(this, selection.IndexId, selection.Revision);
    }

    public string SubIndexId { get; set; }

    #endregion property

    #region other entities

    public CoreBasicItem CoreBasicItem { get; set; }
    public TunModeItem TunModeItem { get; set; }
    public KcpItem KcpItem { get; set; }
    public GrpcItem GrpcItem { get; set; }
    public RoutingBasicItem RoutingBasicItem { get; set; }
    public GUIItem GuiItem { get; set; }
    public MsgUIItem MsgUIItem { get; set; }
    public UIItem UiItem { get; set; }
    public ConstItem ConstItem { get; set; }
    public SpeedTestItem SpeedTestItem { get; set; }
    public Mux4RayItem Mux4RayItem { get; set; }
    public Mux4SboxItem Mux4SboxItem { get; set; }
    public HysteriaItem HysteriaItem { get; set; }
    public ClashUIItem ClashUIItem { get; set; }
    public SystemProxyItem SystemProxyItem { get; set; }
    public WebDavItem WebDavItem { get; set; }
    public CheckUpdateItem CheckUpdateItem { get; set; }
    public Fragment4RayItem? Fragment4RayItem { get; set; }
    public List<InItem> Inbound { get; set; }
    public List<KeyEventItem> GlobalHotkeys { get; set; }
    public List<CoreTypeItem> CoreTypeItem { get; set; }
    public SimpleDNSItem SimpleDNSItem { get; set; }
    public HappyEyeballs4RayItem HappyEyeballs4RayItem { get; set; }
    public EntryHopItem EntryHopItem { get; set; } = new();
    public SanctionsItem SanctionsItem { get; set; } = new();

    #endregion other entities

    internal Config DraftWithModulePreferences(DesktopModulePreferenceVersion draft)
    {
        var copy = (Config)MemberwiseClone();
        copy.GuiItem = GuiItem.DraftWithModulePreferences(draft);
        return copy;
    }
}
