using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace CharacterStudio.App;

/// <summary>
/// Keeps a selector's highlighted item in step with its bound <see cref="Selector.SelectedItem"/> when the view model refuses a choice.
/// When the user picks an item and the source setter restores the previous value (a refused package edit), WPF re-reads the source while
/// the selection change is still in progress: SelectedItem returns to the previous value but SelectedIndex keeps the refused item, so the
/// control keeps showing it. After the selection change has finished, this re-selects the item that SelectedItem names.
/// </summary>
public static class SelectorResync
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(SelectorResync), new PropertyMetadata(false, OnIsEnabledChanged));

    public static bool GetIsEnabled(DependencyObject d) => (bool)d.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject d, bool value) => d.SetValue(IsEnabledProperty, value);

    static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Selector selector) return;
        selector.SelectionChanged -= OnSelectionChanged;
        if ((bool)e.NewValue) selector.SelectionChanged += OnSelectionChanged;
    }

    static void OnSelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        var selector = (Selector)sender;
        selector.Dispatcher.BeginInvoke(() => Resync(selector), DispatcherPriority.DataBind);
    }

    /// <summary>Re-selects the item <see cref="Selector.SelectedItem"/> names when the highlighted index points at another item.</summary>
    public static void Resync(Selector selector)
    {
        int index = selector.SelectedIndex;
        object? shown = index >= 0 && index < selector.Items.Count ? selector.Items[index] : null;
        if (Equals(shown, selector.SelectedItem)) return;
        selector.SelectedIndex = selector.SelectedItem is null ? -1 : selector.Items.IndexOf(selector.SelectedItem);
    }
}
