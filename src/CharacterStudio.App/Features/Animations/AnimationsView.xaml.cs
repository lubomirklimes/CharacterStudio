using System.Windows;
using System.Windows.Controls;

namespace CharacterStudio.App;

public partial class AnimationsView : UserControl
{
    readonly Func<AnimationNameRequest, Task<string?>> prompt;
    AnimationsViewModel? model;

    public AnimationsView()
    {
        prompt = PromptAsync;
        InitializeComponent();
        DataContextChanged += (_, _) => Attach(DataContext as AnimationsViewModel);
        Unloaded += (_, _) => Attach(null);
        Loaded += (_, _) => Attach(DataContext as AnimationsViewModel);
    }

    void Attach(AnimationsViewModel? next)
    {
        if (ReferenceEquals(model, next)) return;
        if (model != null && ReferenceEquals(model.NamePrompt, prompt)) model.NamePrompt = null;
        model = next;
        if (model != null) model.NamePrompt = prompt;
    }

    Task<string?> PromptAsync(AnimationNameRequest request)
    {
        var dialog = new AnimationNameDialog(request) { Owner = Window.GetWindow(this) };
        string? result = dialog.ShowDialog() == true ? dialog.AcceptedName : null;
        Dispatcher.BeginInvoke(() => { if (AnimationList.SelectedItem != null) AnimationList.ScrollIntoView(AnimationList.SelectedItem); AnimationList.Focus(); });
        return Task.FromResult(result);
    }

    void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AnimationList.SelectedItem != null) AnimationList.ScrollIntoView(AnimationList.SelectedItem);
    }
}
