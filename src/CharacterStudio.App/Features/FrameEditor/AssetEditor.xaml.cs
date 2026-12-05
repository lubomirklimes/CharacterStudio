using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace CharacterStudio.App;

public partial class AssetEditor : UserControl
{
    public AssetEditor()=>InitializeComponent();
    async void ReplacePcmClick(object sender,RoutedEventArgs e)
    {
        if(DataContext is not CharacterEditorViewModel vm||!vm.CanReplaceSoundAsset)return;
        string id=vm.ReplacementSoundId;
        var dialog=new OpenFileDialog{Title="Replace shared sound "+id,Filter="WAVE sound (*.wav)|*.wav",CheckFileExists=true};
        if(dialog.ShowDialog(Window.GetWindow(this))!=true)return;
        try
        {
            using var input=new FileStream(dialog.FileName,FileMode.Open,FileAccess.Read,FileShare.Read);
            if(input.Length>1024*1024)throw new ArgumentException("Sound import is limited to 1 MiB in this editor.");
            byte[] bytes=new byte[(int)input.Length];input.ReadExactly(bytes);await vm.ReplaceSoundAssetAsync(id,bytes);
        }
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or ArgumentException)
        {MessageBox.Show(Window.GetWindow(this),ex.Message,"Sound replacement",MessageBoxButton.OK,MessageBoxImage.Information);}
    }
}
