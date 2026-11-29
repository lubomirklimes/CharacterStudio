using System.Windows;
using Microsoft.Win32;

namespace CharacterStudio.App;

public partial class NewProjectDialog : Window
{
    readonly NewProjectLocationViewModel model;
    public string Destination=>model.Destination;
    /// <param name="purpose">Optional texts (title, heading, folder label, accept button) for other new-folder outputs such as the ACD export.</param>
    public NewProjectDialog(string parent,string name,(string Title,string Heading,string Label,string Accept)? purpose=null)
    {
        InitializeComponent();model=new(parent,name);DataContext=model;
        if(purpose is {} p){Title=p.Title;HeadingText.Text=p.Heading;NameLabel.Text=p.Label;AcceptButton.Content=p.Accept;}
        Loaded+=(_,_)=>{NameInput.Focus();NameInput.SelectAll();};
    }
    void Browse(object sender,RoutedEventArgs e)
    {
        var dialog=new OpenFolderDialog {Title="Choose parent folder for the new project",InitialDirectory=model.ParentDirectory,Multiselect=false};
        if(dialog.ShowDialog(this)==true)model.ParentDirectory=dialog.FolderName;
    }
    void Accept(object sender,RoutedEventArgs e){if(model.CanCreate)DialogResult=true;}
}
