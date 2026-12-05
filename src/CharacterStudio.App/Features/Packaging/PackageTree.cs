using System.Collections.ObjectModel;
using CharacterRuntime.Pack;
using CharacterStudio.Core.Packaging;

namespace CharacterStudio.App;

/// <summary>What a node of the package contents tree shows.</summary>
public enum PackageNodeKind { Package, Characters, Scripts, Resources, Localization, Character, Script, Resource }

/// <summary>One node of the package contents tree (left panel): the package (metadata), the item groups, the localization table and
/// every item. Item nodes carry the item's key; their badge shows the worst current diagnostic.</summary>
public sealed class PackageTreeNode : ScriptObservable
{
    string title, detail;
    bool expanded = true, selected;
    PackSeverity? badge;

    public PackageTreeNode(PackageNodeKind kind, string title, Guid? item = null, string detail = "")
    { Kind = kind; this.title = title; Item = item; this.detail = detail; }

    public PackageNodeKind Kind { get; }
    public Guid? Item { get; }
    public string Title { get => title; set => Set(ref title, value); }
    /// <summary>Secondary text (type, language, size).</summary>
    public string Detail { get => detail; set => Set(ref detail, value); }
    public ObservableCollection<PackageTreeNode> Children { get; } = [];
    public bool IsExpanded { get => expanded; set => Set(ref expanded, value); }
    public bool IsSelected { get => selected; set => Set(ref selected, value); }
    /// <summary>The worst severity of the diagnostics of this item (or of the items of a group), or null.</summary>
    public PackSeverity? Badge { get => badge; set { if (Set(ref badge, value)) { Changed(nameof(HasError)); Changed(nameof(HasWarning)); } } }
    public bool HasError => badge == PackSeverity.Error;
    public bool HasWarning => badge == PackSeverity.Warning;
    /// <summary>Icon resource key of the node kind.</summary>
    public string Glyph => Kind switch
    {
        PackageNodeKind.Package => "▣",
        PackageNodeKind.Characters or PackageNodeKind.Character => "☺",
        PackageNodeKind.Scripts or PackageNodeKind.Script => "ƒ",
        PackageNodeKind.Resources or PackageNodeKind.Resource => "▤",
        _ => "🌐",
    };
    public override string ToString() => title;
}

/// <summary>A row of the package Diagnostics list.</summary>
public sealed record PackageDiagnosticRow(PackageDiagnostic Diagnostic, bool IsStale)
{
    public bool IsError => Diagnostic.IsError;
    public string Severity => Diagnostic.IsError ? "Error" : "Warning";
    public string Source => Diagnostic.Source.ToString();
    public string Code => Diagnostic.Detail is { Length: > 0 } d && Diagnostic.Code is PackCodes.ScriptInvalid ? $"{Diagnostic.Code} ({d})" : Diagnostic.Code;
    public string Item => Diagnostic.ItemKind is { } k ? $"{k} {Diagnostic.ItemId}" : "package";
    public string Location => Diagnostic.HasSourcePosition ? $"{Diagnostic.Location} {Diagnostic.Line}:{Diagnostic.Column}" : Diagnostic.Location;
    public string Message => Diagnostic.Message;
}
