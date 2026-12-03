using ImageMerger.Helpers;

namespace ImageMerger.ViewModels;

/// <summary>
/// Một lựa chọn trong nhóm chọn-một (chip "2 MB / 5 MB…", "Gốc / Cân bằng…").
/// View hiện mỗi lựa chọn bằng một RadioButton có IsChecked bind TwoWay vào <see cref="IsSelected"/>:
/// người dùng bấm thì báo về ViewModel cha qua callback; ViewModel cha đổi lựa chọn thì gọi <see cref="SetSelected"/>.
/// </summary>
public sealed class ChoiceViewModel : BindableBase
{
    private readonly Action<ChoiceViewModel> _onSelected;
    private bool _isSelected;

    /// <param name="index">Vị trí trong nhóm.</param>
    /// <param name="label">Chữ trên chip.</param>
    /// <param name="onSelected">Gọi khi người dùng chọn lựa chọn này.</param>
    public ChoiceViewModel(int index, string label, Action<ChoiceViewModel> onSelected)
    {
        Index = index;
        Label = label;
        _onSelected = onSelected;
    }

    /// <summary>Vị trí trong nhóm.</summary>
    public int Index { get; }

    /// <summary>Chữ trên chip.</summary>
    public string Label { get; }

    /// <summary>
    /// TwoWay với RadioButton.IsChecked. Các RadioButton cùng GroupName tự bỏ chọn lẫn nhau,
    /// nên chỉ cần báo cho ViewModel cha khi một lựa chọn được bật.
    /// </summary>
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value) && value) _onSelected(this);
        }
    }

    /// <summary>ViewModel cha đổi lựa chọn bằng code: cập nhật giao diện, không gọi lại callback.</summary>
    public void SetSelected(bool isSelected)
    {
        if (_isSelected == isSelected) return;
        _isSelected = isSelected;
        OnPropertyChanged(nameof(IsSelected));
    }
}
