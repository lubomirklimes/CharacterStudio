using System.ComponentModel;
using System.Windows.Controls;
using CharacterRuntime.Core;
using CharacterRuntime.Wpf;
using CharacterStudio.Core.Packaging;

namespace CharacterStudio.App;

/// <summary>Centre panel of the Package editor for a character entry. The animation preview is the runtime's own WPF stage, created for
/// the selected character and disposed when the selection changes or the panel unloads.</summary>
public partial class PackageCharacterPanel : UserControl
{
    PackageWorkspaceViewModel? model;
    AgentStage? previewStage;
    CharacterAgent? previewAgent;

    public PackageCharacterPanel()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach(DataContext as PackageWorkspaceViewModel);
        Loaded += (_, _) => ShowPreview();
        Unloaded += (_, _) => ClosePreview();
    }

    /// <summary>The stage of the current preview (null: nothing is previewed).</summary>
    internal AgentStage? PreviewStage => previewStage;

    void Attach(PackageWorkspaceViewModel? next)
    {
        if (model is not null) model.PropertyChanged -= OnModelChanged;
        model = next;
        if (model is not null) model.PropertyChanged += OnModelChanged;
        ShowPreview();
    }

    void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PackageWorkspaceViewModel.SelectedItem) or nameof(PackageWorkspaceViewModel.SelectedBytes) or nameof(PackageWorkspaceViewModel.HasDocument)) ShowPreview();
    }

    void ShowPreview()
    {
        ClosePreview();
        if (!IsLoaded || model?.SelectedItem is not PackageCharacter || model.SelectedCharacterInfo is not { } info) return;
        try
        {
            // the runtime's own WPF stage, scaled down to the panel (the character keeps its canvas size inside it)
            previewStage = new AgentStage { Width = info.Width, Height = info.Height };
            previewAgent = previewStage.Host.Create(info.Source, new AgentOptions { Idle = new IdleOptions(Enabled: false), InitialPosition = new AgentPoint(0, 0) });
            previewStage.Add(previewAgent);
            previewAgent.Show(fast: true);
            PreviewHost.Content = new Viewbox { Child = previewStage, Stretch = System.Windows.Media.Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { ClosePreview(); model.Status = "The character cannot be previewed: " + ex.Message; }
    }

    void OnAnimationSelected(object sender, SelectionChangedEventArgs e)
    {
        if (previewAgent is null || AnimationList.SelectedItem is not string animation) return;
        try { previewAgent.StopAll(); previewAgent.Play(animation); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { if (model is not null) model.Status = $"Cannot play {animation}: {ex.Message}"; }
    }

    void ClosePreview()
    {
        PreviewHost.Content = null;
        previewStage?.Dispose(); previewStage = null; previewAgent = null;
    }
}
