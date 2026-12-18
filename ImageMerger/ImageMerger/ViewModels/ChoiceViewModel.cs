using ImageMerger.Helpers;

namespace ImageMerger.ViewModels;

/// <summary>
/// Single-select chip option: clicks routed through <see cref="SelectCommand"/>.
/// Not TwoWay: writing back from inside the IsChecked change callback re-sets IsChecked on the same
/// RadioButton (and the owner may switch the app theme there), which WinUI can fail with E_FAIL.
/// Bind <c>IsChecked</c> OneWay only from a view that lives as long as these choices. A dialog binds it
/// OneTime: a closed dialog's x:Bind listeners stay subscribed until GC, and a later change would set
/// IsChecked on its detached RadioButtons, which WinUI can also fail with E_FAIL.
/// </summary>
public sealed partial class ChoiceViewModel : BindableBase
{
    private readonly Action<ChoiceViewModel> _onSelected;
    private bool _isSelected;

    public ChoiceViewModel(int index, string label, Action<ChoiceViewModel> onSelected)
    {
        Index = index;
        Label = label;
        _onSelected = onSelected;
        SelectCommand = new RelayCommand(Select);
    }

    public int Index { get; }

    public string Label { get; }

    public bool IsSelected => _isSelected;

    public RelayCommand SelectCommand { get; }

    // Clicking an already checked RadioButton raises Click again; the owner only cares about real changes.
    private void Select()
    {
        if (!_isSelected) _onSelected(this);
    }

    /// <summary>Updates selection state programmatically without invoking the callback.</summary>
    public void SetSelected(bool isSelected)
    {
        if (_isSelected == isSelected) return;
        _isSelected = isSelected;
        OnPropertyChanged(nameof(IsSelected));
    }
}
