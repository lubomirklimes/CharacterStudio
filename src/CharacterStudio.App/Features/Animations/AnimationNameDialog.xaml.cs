using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace CharacterStudio.App;

public partial class AnimationNameDialog : Window
{
    readonly AnimationNameRequest request;

    public AnimationNameDialog(AnimationNameRequest request)
    {
        this.request = request;
        InitializeComponent();
        Title = request.Title; AcceptButton.Content = request.ActionText;
        AutomationProperties.SetName(NameText, request.FieldName); AutomationProperties.SetName(ErrorText, request.FieldName + " validation");
        NameText.Text = request.InitialName;
        Loaded += (_, _) => { NameText.Focus(); NameText.SelectAll(); };
        Validate();
    }

    public string? AcceptedName { get; private set; }

    void NameChanged(object sender, TextChangedEventArgs e) => Validate();

    void Validate()
    {
        string? error = request.Validate(NameText.Text);
        ErrorText.Text = error ?? ""; AcceptButton.IsEnabled = error == null;
    }

    void AcceptClick(object sender, RoutedEventArgs e)
    {
        if (request.Validate(NameText.Text) != null) return;
        AcceptedName = NameText.Text.Trim(); DialogResult = true;
    }
}
