using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace RotoPad.Core.Notifications;

/// <summary>
/// 极简 MVVM 基类（零依赖，替代 CommunityToolkit.Mvvm 的 ObservableObject）。
/// 后续若引入 CommunityToolkit.Mvvm，可平滑替换。
/// </summary>
public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
