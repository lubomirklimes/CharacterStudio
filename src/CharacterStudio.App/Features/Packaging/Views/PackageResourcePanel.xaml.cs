using System.ComponentModel;
using System.IO;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using CharacterStudio.Core.Packaging;

namespace CharacterStudio.App;

/// <summary>Centre panel of the Package editor for a resource: the text editor of a text resource, the image of an image resource, the
/// play and stop commands of an audio resource. The image is decoded here from the selected item's bytes.</summary>
public partial class PackageResourcePanel : UserControl
{
    PackageWorkspaceViewModel? model;

    public PackageResourcePanel()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach(DataContext as PackageWorkspaceViewModel);
    }

    void Attach(PackageWorkspaceViewModel? next)
    {
        if (model is not null) model.PropertyChanged -= OnModelChanged;
        model = next;
        if (model is not null) model.PropertyChanged += OnModelChanged;
        ShowImage();
    }

    void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PackageWorkspaceViewModel.SelectedItem) or nameof(PackageWorkspaceViewModel.SelectedBytes) or nameof(PackageWorkspaceViewModel.HasDocument)) ShowImage();
    }

    void ShowImage()
    {
        ResourceImage.Source = null;
        if (model?.SelectedItem is not PackageResource r || !PackageAssets.IsImage(r.Type)) return;
        try
        {
            var image = new BitmapImage();
            image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad; image.StreamSource = new MemoryStream(r.Bytes.ToArray()); image.EndInit(); image.Freeze();
            ResourceImage.Source = image;
        }
        catch (Exception ex) when (ex is NotSupportedException or FileFormatException or IOException or InvalidOperationException) { model.Status = "The image cannot be shown: " + ex.Message; }
    }
}
