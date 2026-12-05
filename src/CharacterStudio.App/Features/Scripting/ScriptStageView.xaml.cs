using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CharacterRuntime.Script;

namespace CharacterStudio.App;

/// <summary>
/// Presents a <see cref="ScriptStage"/>: its <see cref="CharacterRuntime.Wpf.AgentStage"/> on a checkered surface (clipped, resizes with the
/// panel, zoom 50–200 % as a layout scale), and a compact header with the logical time T, the run state text supplied by the workspace,
/// zoom and Reset view. A click on a character is reported to the running instance (<c>ReportClick</c>, <c>ReportDoubleClick</c> on the
/// second click) when <see cref="InstanceProvider"/> supplies one; there are no editing gestures.
/// </summary>
public partial class ScriptStageView : UserControl
{
    public static readonly DependencyProperty StageProperty = DependencyProperty.Register(nameof(Stage), typeof(ScriptStage), typeof(ScriptStageView),
        new PropertyMetadata(null, (d, e) => ((ScriptStageView)d).Attach(e.NewValue as ScriptStage)));
    public static readonly DependencyProperty RunStateTextProperty = DependencyProperty.Register(nameof(RunStateText), typeof(string), typeof(ScriptStageView),
        new PropertyMetadata(""));
    public static readonly DependencyProperty InstanceProviderProperty = DependencyProperty.Register(nameof(InstanceProvider), typeof(Func<ScriptHostInstance?>),
        typeof(ScriptStageView), new PropertyMetadata(null));
    public static readonly DependencyProperty ZoomProperty = DependencyProperty.Register(nameof(Zoom), typeof(double), typeof(ScriptStageView),
        new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, e) => ((ScriptStageView)d).ApplyZoom(), (_, v) => Math.Clamp((double)v, MinZoom, MaxZoom)));

    public const double MinZoom = 50, MaxZoom = 200;

    public ScriptStageView() { InitializeComponent(); ApplyZoom(); }

    /// <summary>The stage to present (its AgentStage is hosted by this view; one view per stage).</summary>
    public ScriptStage? Stage { get => (ScriptStage?)GetValue(StageProperty); set => SetValue(StageProperty, value); }
    /// <summary>The run state shown in the header (supplied by the workspace).</summary>
    public string RunStateText { get => (string)GetValue(RunStateTextProperty); set => SetValue(RunStateTextProperty, value); }
    /// <summary>The running instance clicks are reported to, or null (clicks are then ignored).</summary>
    public Func<ScriptHostInstance?>? InstanceProvider { get => (Func<ScriptHostInstance?>?)GetValue(InstanceProviderProperty); set => SetValue(InstanceProviderProperty, value); }
    /// <summary>Zoom in percent (50–200).</summary>
    public double Zoom { get => (double)GetValue(ZoomProperty); set => SetValue(ZoomProperty, value); }

    void Attach(ScriptStage? stage)
    {
        StageHost.Content = null;
        if (stage is null) return;
        if (stage.Stage.Parent is ContentControl previous) previous.Content = null;
        StageHost.Content = stage.Stage;
    }

    void ApplyZoom() { ZoomTransform.ScaleX = ZoomTransform.ScaleY = Zoom / 100; }

    void OnResetView(object sender, RoutedEventArgs e) => ResetView();
    /// <summary>Zoom 100 %.</summary>
    public void ResetView() => Zoom = 100;

    void OnStageMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (Stage is not { } stage) return;
        var point = e.GetPosition(stage.Stage);
        if (ReportClick(point, e.ClickCount)) e.Handled = true;
    }

    /// <summary>Reports a click at <paramref name="stagePoint"/> (stage coordinates) to the running instance when a character is there.
    /// Returns whether a click was reported.</summary>
    public bool ReportClick(Point stagePoint, int clickCount)
    {
        if (Stage is not { } stage || stage.Stage.AgentAt(stagePoint) is not { } agent) return false;
        if (InstanceProvider?.Invoke() is not { IsDisposed: false } instance) return false;
        if (clickCount >= 2) instance.ReportDoubleClick(agent); else instance.ReportClick(agent);
        return true;
    }
}
