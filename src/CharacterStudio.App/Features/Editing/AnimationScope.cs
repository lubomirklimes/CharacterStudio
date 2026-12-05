using System.ComponentModel;
using CharacterRuntime.Core;

namespace CharacterStudio.App;

/// <summary>One animation in the multi-animation scope picker (checked = included).</summary>
public sealed class AnimationScopeItem(int index, string name, bool isChecked, Action changed) : INotifyPropertyChanged
{
    bool isChecked = isChecked;
    public event PropertyChangedEventHandler? PropertyChanged;
    public int Index { get; } = index;
    public string Name { get; } = name;
    public bool IsChecked { get => isChecked; set { if (isChecked == value) return; isChecked = value; PropertyChanged?.Invoke(this, new(nameof(IsChecked))); changed(); } }
    public override string ToString() => Name;
}

/// <summary>
/// Multi-animation scopes: the "Selected animations" scope of Transform and Repair uses the animations checked here (the shown
/// animation by default). Choosing them does not change the main navigation; "Entire character" uses every animation. The choice is
/// shared by both tabs and reset when another document opens.
/// </summary>
public sealed partial class CharacterEditorViewModel
{
    AnimationScopeItem[] animationScope = [];
    PreviewSource? animationScopeDocument;

    /// <summary>Animations offered for the "Selected animations" scope, in character order.</summary>
    public AnimationScopeItem[] AnimationScopeItems
    {
        get
        {
            var source = CanvasSource; int count = source?.AnimationCount ?? 0;
            if (!ReferenceEquals(animationScopeDocument, document) || animationScope.Length != count || animationScope.Where((a, i) => a.Name != source!.AnimationName(i)).Any())
            {
                var previous = animationScope.Where(a => a.IsChecked).Select(a => a.Name).ToHashSet(StringComparer.Ordinal);
                bool keep = ReferenceEquals(animationScopeDocument, document) && previous.Count > 0;
                animationScopeDocument = document;
                animationScope = Enumerable.Range(0, count).Select(i => new AnimationScopeItem(i, source!.AnimationName(i), keep ? previous.Contains(source.AnimationName(i)) : i == selectedIndex, AnimationScopeChanged)).ToArray();
            }
            return animationScope;
        }
    }

    public string AnimationScopeText
    {
        get
        {
            var chosen = AnimationScopeItems.Where(a => a.IsChecked).ToArray();
            return chosen.Length == 0 ? "No animations" : chosen.Length == 1 ? chosen[0].Name : chosen.Length == animationScope.Length ? $"All {chosen.Length} animations" : $"{chosen.Length} animations";
        }
    }

    void AnimationScopeChanged()
    {
        Changed(nameof(AnimationScopeText));
        if (transformActive && transformScope == TransformScope.SelectedAnimations) TransformChanged();
        if (repairScope == RepairScope.SelectedAnimations) InvalidateAnalysis();
        RefreshMultiFrameCommands();
    }

    /// <summary>Checks exactly these animations (by index) for the "Selected animations" scope.</summary>
    public void SetAnimationScope(IEnumerable<int> animations)
    {
        var set = animations.ToHashSet(); foreach (var item in AnimationScopeItems) item.IsChecked = set.Contains(item.Index);
    }

    void ResetAnimationScope() { animationScope = []; animationScopeDocument = null; Changed(nameof(AnimationScopeItems)); Changed(nameof(AnimationScopeText)); }

    /// <summary>Every frame of the checked animations (or of all animations), in character order.</summary>
    IEnumerable<(int Animation, int Frame)> ScopeAnimationFrames(bool all)
    {
        if (CanvasSource is not { } source) yield break;
        var items = AnimationScopeItems;
        for (int a = 0; a < source.AnimationCount; a++)
        {
            if (!all && !items[a].IsChecked) continue;
            for (int f = 0; f < source.FrameCount(a); f++) yield return (a, f);
        }
    }
}
