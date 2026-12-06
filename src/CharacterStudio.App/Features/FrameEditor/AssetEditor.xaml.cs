using System.IO;
using System.Windows;
using System.Windows.Controls;
using CharacterStudio.Core;
using Microsoft.Win32;

namespace CharacterStudio.App;

public partial class AssetEditor : UserControl
{
    public AssetEditor()=>InitializeComponent();

    /// <summary>The WAV file dialog shared by Add and Replace (Properties › Assets and Frame Editor › Sound): the chosen file's bytes and
    /// name, or null when cancelled or unreadable (reported in a message box). Content is validated by the project, not here.</summary>
    internal static (byte[] Bytes,string Name)? PickWave(Window? owner,string title,string caption)
    {
        var dialog=new OpenFileDialog{Title=title,Filter="WAVE sound (*.wav)|*.wav",CheckFileExists=true};
        if(dialog.ShowDialog(owner)!=true)return null;
        try{return(ReadWave(dialog.FileName),Path.GetFileNameWithoutExtension(dialog.FileName));}
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            if(owner!=null)MessageBox.Show(owner,ex.Message,caption,MessageBoxButton.OK,MessageBoxImage.Information);else MessageBox.Show(ex.Message,caption,MessageBoxButton.OK,MessageBoxImage.Information);
            return null;
        }
    }
    /// <summary>Reads a WAV file within the import limit (larger files are refused before reading).</summary>
    internal static byte[] ReadWave(string path)
    {
        using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(input.Length>ProjectDocument.MaxSoundImportBytes)throw new ArgumentException("Sound import is limited to 1 MiB in this editor.");
        byte[] bytes=new byte[(int)input.Length];input.ReadExactly(bytes);return bytes;
    }
    /// <summary>Shows a refused import (unsupported or malformed WAV) where the user is looking, in addition to the status line.</summary>
    internal static void ShowRefusal(Window? owner,string message,string caption)
    {
        if(owner!=null)MessageBox.Show(owner,message,caption,MessageBoxButton.OK,MessageBoxImage.Information);
    }

    async void AddSoundClick(object sender,RoutedEventArgs e)
    {
        if(DataContext is not CharacterEditorViewModel vm||!vm.CanManageSounds)return;
        var owner=Window.GetWindow(this);
        if(PickWave(owner,"Add a sound from a WAV file","Add sound") is not {} file)return;
        if(await vm.AddSoundAssetAsync(file.Bytes,file.Name,false)==null)ShowRefusal(owner,vm.AssetEditStatus,"Add sound");
    }
    async void ReplacePcmClick(object sender,RoutedEventArgs e)
    {
        if(DataContext is not CharacterEditorViewModel vm||!vm.CanReplaceSoundAsset)return;
        string id=vm.ReplacementSoundId;var owner=Window.GetWindow(this);
        if(PickWave(owner,"Replace shared sound "+id,"Sound replacement") is not {} file)return;
        if(!await vm.ReplaceSoundAssetAsync(id,file.Bytes))ShowRefusal(owner,vm.AssetEditStatus,"Sound replacement");
    }
    async void RemoveSoundClick(object sender,RoutedEventArgs e)
    {
        if(DataContext is not CharacterEditorViewModel vm||!vm.CanRemoveSoundAsset)return;
        await vm.RemoveSoundAssetAsync(vm.ReplacementSoundId);
    }
}
