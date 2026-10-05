using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace LuckyDraw.App.Infrastructure;

/// <summary>
/// 最小可用的 INotifyPropertyChanged 基底。
/// 刻意手寫而不引入 MVVM 套件,避免為了幾十行程式碼多帶一個相依。
/// </summary>
public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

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
}
