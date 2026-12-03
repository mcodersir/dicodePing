using System.Runtime.CompilerServices;

namespace ServiceLib.Models;

/// <summary>Notifies live editor bindings without adding state to the persisted model.</summary>
[Serializable]
public abstract class EditorBindableModel : INotifyPropertyChanged
{
    [field: NonSerialized]
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void SetEditorProperty<T>(ref T storage, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(storage, value))
        {
            return;
        }

        storage = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
