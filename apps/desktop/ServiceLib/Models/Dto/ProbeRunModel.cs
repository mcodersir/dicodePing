namespace ServiceLib.Models.Dto;

public partial class ProbeRunModel : ReactiveObject
{
    private readonly HashSet<string> _completedIds = new(StringComparer.Ordinal);
    public string Name { get; init; } = "";
    public int Total { get; init; }
    public bool StopRequested { get; set; }
    [Reactive] public partial bool IsRunning { get; set; } = true;
    [Reactive] public partial int Completed { get; set; }
    [Reactive] public partial double Percent { get; set; }
    [Reactive] public partial string Summary { get; set; }
    public ProbeRunModel()
    {
        PropertyChanged += (_, change) =>
        {
            if (change.PropertyName is nameof(IsRunning) or nameof(Completed))
                this.RaisePropertyChanged(nameof(ShowProgress));
        };
    }

    // A row may report a result while the probe still saves results or retries
    // failed routes. Do not leave a full progress bar covering the list.
    public bool ShowProgress => IsRunning && Completed < Total;
    public string Counter => $"{Completed} / {Total}";
    public void Complete(string id)
    {
        if (!_completedIds.Add(id)) return;
        Completed = Math.Min(Total, _completedIds.Count);
        Percent = Total == 0 ? 0 : 100d * Completed / Total;
        this.RaisePropertyChanged(nameof(Counter));
        UpdateSummary(ResUI.DicodeProbeRunning);
    }
    public void UpdateSummary(string state) => Summary = $"{Name} · {state}";
}
