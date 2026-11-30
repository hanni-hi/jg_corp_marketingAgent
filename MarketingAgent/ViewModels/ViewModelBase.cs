using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace MarketingAgent.ViewModels;

/// <summary>화면에 바인딩된 속성의 변경을 알리는 기본 클래스입니다.</summary>
public abstract class ViewModelBase : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>값이 달라졌을 때 필드를 갱신하고 변경을 알립니다.</summary>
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

    /// <summary>다른 속성에서 계산되는 값의 변경을 알립니다.</summary>
    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
