using System.Windows.Controls;

namespace CharacterStudio.App;

/// <summary>Active palette index swatch, the full palette popup and the recent indices.</summary>
public partial class PaletteSelectorView : UserControl
{
    public PaletteSelectorView() { InitializeComponent(); }
    // A click in the full palette chooses the index and closes the popup.
    void PaletteChosen(object sender, SelectionChangedEventArgs e) { if (PaletteList.IsKeyboardFocusWithin || PaletteList.IsMouseOver) PaletteToggle.IsChecked = false; }
}
