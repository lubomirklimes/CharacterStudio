using CharacterRuntime.Acs;
using CharacterRuntime.Core;
namespace CharacterStudio.Core;

/// <summary>Layer instances refer to shared image assets; these commands never mutate image pixels or provenance.</summary>
public static class ProjectLayerEditing
{
    // Match the standalone compositing limit so an applied edit always remains previewable/undoable.
    public const int MaxFrameLayers=1024;
    static ProjectFrame Frame(CharacterProject model,int animation,int frame)=>model.Animations[animation].Frames[frame];
    static short Offset(int value,string name)=>value is >=short.MinValue and <=short.MaxValue?(short)value:
        throw new ArgumentOutOfRangeException(name,"Layer offsets must be -32768..32767.");
    static void Image(CharacterProject model,string imageId)
    {
        if(string.IsNullOrWhiteSpace(imageId)||model.Images.Count(i=>i.Id==imageId)!=1)
            throw new ArgumentException("Select an existing, uniquely identified image asset.",nameof(imageId));
    }
    static void Capacity(CharacterProject model,ProjectFrame frame,ProjectLimits? policy)
    {
        if(frame.Layers.Count>=MaxFrameLayers)throw new InvalidOperationException("The editor supports at most 1024 layers per frame. Remove a layer before adding another.");
        long count=0;
        foreach(var animation in model.Animations)foreach(var item in animation.Frames)count+=item.Layers.Count;
        if(count>=(policy??new()).MaxLayers)throw new InvalidOperationException("Adding a layer would exceed the project layer budget.");
    }
    public static bool SetPlacement(CharacterProject model,ProjectEditHistory history,int animation,int frame,int layer,string imageId,int x,int y)
    {
        history.RequireProject(model);
        Image(model,imageId);short nx=Offset(x,nameof(x)),ny=Offset(y,nameof(y));var target=Frame(model,animation,frame).Layers[layer];
        string beforeImage=target.ImageId;short bx=target.X,by=target.Y;
        if(beforeImage==imageId&&bx==nx&&by==ny)return false;
        return history.ApplyMutation(animation,frame,"Layer placement",()=>{target.ImageId=imageId;target.X=nx;target.Y=ny;},()=>{target.ImageId=beforeImage;target.X=bx;target.Y=by;},true);
    }
    public static bool Add(CharacterProject model,ProjectEditHistory history,int animation,int frame,string imageId,int x=0,int y=0,int? insertAt=null,ProjectLimits? policy=null)
    {
        history.RequireProject(model);
        Image(model,imageId);short nx=Offset(x,nameof(x)),ny=Offset(y,nameof(y));var target=Frame(model,animation,frame);Capacity(model,target,policy);
        int at=insertAt??target.Layers.Count;
        if(at<0||at>target.Layers.Count)throw new ArgumentOutOfRangeException(nameof(insertAt));
        var layer=new ProjectLayer{ImageId=imageId,X=nx,Y=ny};
        return history.ApplyMutation(animation,frame,"Add layer",()=>target.Layers.Insert(at,layer),()=>target.Layers.RemoveAt(at),true);
    }
    public static bool Duplicate(CharacterProject model,ProjectEditHistory history,int animation,int frame,int layer,ProjectLimits? policy=null)
    {
        history.RequireProject(model);
        var target=Frame(model,animation,frame);var source=target.Layers[layer];Image(model,source.ImageId);Capacity(model,target,policy);
        int at=layer+1;var copy=new ProjectLayer{ImageId=source.ImageId,X=source.X,Y=source.Y};
        return history.ApplyMutation(animation,frame,"Duplicate layer",()=>target.Layers.Insert(at,copy),()=>target.Layers.RemoveAt(at),true);
    }
    public static bool Remove(CharacterProject model,ProjectEditHistory history,int animation,int frame,int layer)
    {
        history.RequireProject(model);
        var target=Frame(model,animation,frame);var removed=target.Layers[layer];
        return history.ApplyMutation(animation,frame,"Remove layer",()=>target.Layers.RemoveAt(layer),()=>target.Layers.Insert(layer,removed),true);
    }
    public static bool Move(CharacterProject model,ProjectEditHistory history,int animation,int frame,int layer,int destination)
    {
        history.RequireProject(model);
        var target=Frame(model,animation,frame);var moved=target.Layers[layer];
        if(destination<0||destination>=target.Layers.Count)throw new ArgumentOutOfRangeException(nameof(destination));
        if(layer==destination)return false;
        void Shift(int from,int to){target.Layers.RemoveAt(from);target.Layers.Insert(to,moved);}
        return history.ApplyMutation(animation,frame,"Move layer",()=>Shift(layer,destination),()=>Shift(destination,layer),true);
    }
}
