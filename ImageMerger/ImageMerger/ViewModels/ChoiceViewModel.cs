using ImageMerger.Helpers;

namespace ImageMerger.ViewModels;

/// <summary>Single-select chip option bound TwoWay to a <c>RadioButton.IsChecked</c>.</summary>
public sealed partial class ChoiceViewModel : BindableBase
{
    private readonly Action<ChoiceViewModel> _onSelected;
    private bool _isSelected;

    public ChoiceViewModel(int index, string label, Action<ChoiceViewModel> onSelected)
    {
        Index = index;
        Label = label;
        _onSelected = onSelected;
    }

    public int Index { get; }

    public string Label { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value) && value) _onSelected(this);
        }
    }

    /// <summary>Updates selection state programmatically without invoking the callback.</summary>
    public void SetSelected(bool isSelected)
    {
        if (_isSelected == isSelected) return;
        _isSelected = isSelected;
        OnPropertyChanged(nameof(IsSelected));
    }
}
