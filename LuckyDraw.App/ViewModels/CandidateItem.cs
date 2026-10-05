using LuckyDraw.App.Infrastructure;
using LuckyDraw.Core.Models;

namespace LuckyDraw.App.ViewModels;

/// <summary>
/// 待確定名單的一列。把 <see cref="Participant"/> 包起來只為了多帶一個「本輪是否勾選缺席」的 UI 狀態,
/// 這個勾選狀態不屬於 Model,勾了也還沒寫入任何抽獎狀態,要按「重抽」才會生效。
/// </summary>
public sealed class CandidateItem(Participant participant) : ObservableObject
{
    private bool _isAbsent;

    public Participant Participant { get; } = participant;

    public string Name => Participant.Name;

    public string Department => Participant.Department;

    public bool IsAbsent
    {
        get => _isAbsent;
        set => SetProperty(ref _isAbsent, value);
    }
}
