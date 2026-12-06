using System.Runtime.CompilerServices;

namespace v2rayN.Desktop.Common;

/// <summary>Styles stock selection controls without touching custom picker templates or Classic.</summary>
internal static class GlassSelectionAppearance
{
    private static readonly ConditionalWeakTable<ComboBox, IDisposable> Observers = new();
    private static bool _registered;

    internal static void Register()
    {
        if (_registered) return;
        _registered = true;
        Control.LoadedEvent.AddClassHandler<ComboBox>((combo, args) =>
        {
            if (combo.GetType() != typeof(ComboBox) || combo.Theme is not null ||
                combo.ItemTemplate is not null || combo.Classes.Contains("DicodeOwnSelectionAppearance") ||
                Observers.TryGetValue(combo, out _))
                return;
            Observers.Add(combo, combo.GetResourceObservable("DicodeGlassEnabled").Subscribe(value =>
                combo.Classes.Set("DicodeSelectionGlass", value is true)));
        });
        Control.UnloadedEvent.AddClassHandler<ComboBox>((combo, args) =>
        {
            if (Observers.TryGetValue(combo, out var observer))
            {
                Observers.Remove(combo);
                observer.Dispose();
                combo.Classes.Remove("DicodeSelectionGlass");
            }
        });
    }
}
