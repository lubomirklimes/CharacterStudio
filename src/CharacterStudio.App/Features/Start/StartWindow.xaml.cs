using System.Windows;
using System.Windows.Input;

namespace CharacterStudio.App;

/// <summary>The Start window: choose an editor, create a document, or open a recent one. It closes after an editor opened.</summary>
public partial class StartWindow : Window
{
    /// <summary>Below this client size the Start window uses its compact layout (smaller header, cards and actions).</summary>
    public static readonly Size CompactBelow = new(1000, 700);

    /// <summary>Inherited by every element of the window: true while the window is smaller than <see cref="CompactBelow"/>.</summary>
    public static readonly DependencyProperty CompactProperty = DependencyProperty.RegisterAttached(
        "Compact", typeof(bool), typeof(StartWindow), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));
    public static bool GetCompact(DependencyObject element) => (bool)element.GetValue(CompactProperty);
    public static void SetCompact(DependencyObject element, bool value) => element.SetValue(CompactProperty, value);

    public StartWindow(StartViewModel model)
    {
        Model = model;
        InitializeComponent();
        DataContext = model;
        model.Owner = this;
        model.CloseRequested += Close;
        Loaded += (_, _) => Keyboard.Focus(Cards.CharacterCard);   // the first editor card is the default choice
        // centered in the working area of the monitor the user works on, in that monitor's pixels (any display scaling)
        SourceInitialized += (_, _) => { if (WindowStartupLocation == WindowStartupLocation.CenterScreen) { WindowStartupLocation = WindowStartupLocation.Manual; WindowPlacement.CenterOnActiveMonitor(this); } };
        // the frameless window moves with its header
        Header.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed && e.ClickCount == 1) DragMove(); };
        SizeChanged += (_, e) => SetCompact(this, e.NewSize.Width < CompactBelow.Width || e.NewSize.Height < CompactBelow.Height);
        Activated += (_, _) => model.Refresh();
        Closed += (_, _) => { model.CloseRequested -= Close; model.Detach(); };
    }

    public StartViewModel Model { get; }
}
