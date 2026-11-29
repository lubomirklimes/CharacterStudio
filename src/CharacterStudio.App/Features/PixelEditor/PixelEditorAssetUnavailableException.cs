namespace CharacterStudio.App;

/// <summary>The exact image identity held by a pixel dialog was removed by global history.</summary>
public sealed class PixelEditorAssetUnavailableException : InvalidOperationException
{
    public string ImageId {get;}
    public PixelEditorAssetUnavailableException(string imageId)
        :base($"Image '{imageId}' is no longer present in this project. Redo its creation in the Images library to restore it.")=>ImageId=imageId;
}
