using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;

namespace CharacterStudio.App;

public sealed class NewProjectLocationViewModel : INotifyPropertyChanged
{
    string parent,name;
    public NewProjectLocationViewModel(string parentDirectory,string projectName){parent=parentDirectory;name=projectName;}
    public event PropertyChangedEventHandler? PropertyChanged;
    public string ParentDirectory {get=>parent;set{parent=value;Refresh();}}
    public string ProjectName {get=>name;set{name=value;Refresh();}}
    public string Destination {get{try{return Path.GetFullPath(Path.Combine(parent,name));}catch(ArgumentException){return "";}}}
    public string Error
    {
        get
        {
            if(!Directory.Exists(parent))return "Choose an existing parent folder.";
            if(string.IsNullOrWhiteSpace(name)||name!=name.Trim()||name is "." or ".."||name.IndexOfAny(Path.GetInvalidFileNameChars())>=0||name.EndsWith('.')||name.Contains('/')||name.Contains('\\'))
                return "Enter a new folder name without slashes or trailing spaces/dots.";
            string stem=name.Split('.')[0].ToUpperInvariant();
            if(new[]{"CON","PRN","AUX","NUL","COM1","COM2","COM3","COM4","COM5","COM6","COM7","COM8","COM9","LPT1","LPT2","LPT3","LPT4","LPT5","LPT6","LPT7","LPT8","LPT9"}.Contains(stem))return "Choose a non-reserved folder name.";
            if(Directory.Exists(Destination)||File.Exists(Destination))return "That folder already exists. Choose a new name.";
            return "";
        }
    }
    public bool CanCreate=>Error.Length==0;
    void Refresh(){foreach(string property in new[]{nameof(ParentDirectory),nameof(ProjectName),nameof(Destination),nameof(Error),nameof(CanCreate)})PropertyChanged?.Invoke(this,new(property));}
}
