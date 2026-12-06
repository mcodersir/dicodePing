namespace ServiceLib.Models.Entities;

[Serializable]
public class RoutingItem : EditorBindableModel
{
    [PrimaryKey]
    public string Id { get; set; }

    public string Remarks { get => field; set => SetEditorProperty(ref field, value); }
    public string Url { get => field; set => SetEditorProperty(ref field, value); }
    public string RuleSet { get; set; }
    public int RuleNum { get; set; }
    public bool Enabled { get; set; } = true;
    public bool Locked { get; set; }
    public string CustomIcon { get; set; }
    public string CustomRulesetPath4Singbox { get => field; set => SetEditorProperty(ref field, value); }
    public string DomainStrategy { get => field; set => SetEditorProperty(ref field, value); }
    public string DomainStrategy4Singbox { get => field; set => SetEditorProperty(ref field, value); }
    public int Sort { get => field; set => SetEditorProperty(ref field, value); }
    public bool IsActive { get; set; }
}
