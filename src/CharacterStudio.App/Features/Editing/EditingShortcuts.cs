using System.Windows.Input;

namespace CharacterStudio.App;

/// <summary>
/// The keyboard shortcuts of the two graphical editors, kept in one place so equivalent operations use the same keys: the Edit workspace
/// of the character canvas (window-wide, never while typing in a text field or a combo box) and the indexed pixel editor. Plain letters
/// choose tools (Shift for the filled/alternate variant); Ctrl combinations are commands. Alt combinations are left to access keys.
/// </summary>
public static class EditingShortcuts
{
    /// <summary>Canvas tool for a plain or Shift letter, or null.</summary>
    public static CanvasTool? CanvasToolFor(Key key,ModifierKeys modifiers)=>(key,modifiers) switch
    {
        (Key.V,ModifierKeys.None)=>CanvasTool.MoveLayer,(Key.M,ModifierKeys.None)=>CanvasTool.Rectangle,(Key.P,ModifierKeys.None)=>CanvasTool.Pencil,
        (Key.B,ModifierKeys.None)=>CanvasTool.Brush,(Key.E,ModifierKeys.None)=>CanvasTool.Eraser,(Key.I,ModifierKeys.None)=>CanvasTool.Eyedropper,
        (Key.G,ModifierKeys.None)=>CanvasTool.Fill,(Key.L,ModifierKeys.None)=>CanvasTool.Line,(Key.U,ModifierKeys.None)=>CanvasTool.RectangleShape,
        (Key.U,ModifierKeys.Shift)=>CanvasTool.FilledRectangle,(Key.W,ModifierKeys.None)=>CanvasTool.SelectColor,(Key.W,ModifierKeys.Shift)=>CanvasTool.MagicWand,
        (Key.O,ModifierKeys.None)=>CanvasTool.Lasso,_=>null,
    };

    /// <summary>Pixel editor tool (its radio button Tag) for a plain or Shift letter, or null. The same letters as the canvas tools that do
    /// the same thing: P Pencil, E Eraser, G Fill, L Line, U / Shift+U Rectangle / Filled rectangle, M rectangle selection, V move.</summary>
    public static string? PixelToolFor(Key key,ModifierKeys modifiers)=>(key,modifiers) switch
    {
        (Key.P,ModifierKeys.None)=>"Pencil",(Key.E,ModifierKeys.None)=>"Eraser",(Key.G,ModifierKeys.None)=>"Fill",(Key.L,ModifierKeys.None)=>"Line",
        (Key.U,ModifierKeys.None)=>"Rectangle",(Key.U,ModifierKeys.Shift)=>"Filled",(Key.M,ModifierKeys.None)=>"Select",(Key.V,ModifierKeys.None)=>"Move",_=>null,
    };

    /// <summary>The canvas tool a pixel editor tool corresponds to (shares its shortcut).</summary>
    public static CanvasTool? CanvasEquivalent(string pixelTool)=>pixelTool switch
    {
        "Pencil"=>CanvasTool.Pencil,"Eraser"=>CanvasTool.Eraser,"Fill"=>CanvasTool.Fill,"Line"=>CanvasTool.Line,"Rectangle"=>CanvasTool.RectangleShape,
        "Filled"=>CanvasTool.FilledRectangle,"Select"=>CanvasTool.Rectangle,"Move"=>CanvasTool.MoveLayer,_=>null,
    };

    public static bool IsUndo(Key key,ModifierKeys modifiers)=>key==Key.Z&&modifiers==ModifierKeys.Control;
    /// <summary>Ctrl+Y, and Ctrl+Shift+Z as used by many graphics editors.</summary>
    public static bool IsRedo(Key key,ModifierKeys modifiers)=>key==Key.Y&&modifiers==ModifierKeys.Control||key==Key.Z&&modifiers==(ModifierKeys.Control|ModifierKeys.Shift);

    /// <summary>The pixel editor's shortcut help (the ? button).</summary>
    public const string PixelEditorHelp=
        "P Pencil · E Eraser · G Fill · L Line\nU Rectangle · Shift+U Filled rectangle · M Select · V Move\n"+
        "Ctrl+A Select all · Ctrl+Shift+A Deselect · Ctrl+C/X/V Copy/Cut/Paste · Delete Clear\n"+
        "Ctrl+Z Undo · Ctrl+Y or Ctrl+Shift+Z Redo (global) · Enter Apply · Escape Cancel/deselect\n"+
        "Arrow keys move a pending preview by one pixel.\nMiddle-drag pans. Copy/paste stays within this image.\n"+
        "Paste overwrites all indices, including transparency, and clips at edges.\n"+
        "The letters match the Edit tools of the character canvas.";
}
