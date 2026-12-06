using System.Collections.ObjectModel;
using System.Windows;

namespace CharacterStudio.App;

/// <summary>One row of the Start window's recent documents.</summary>
public sealed class RecentDocumentItem(RecentDocument document, DateTime nowLocal)
{
    public RecentDocument Document { get; } = document;
    public string Path => Document.Path;
    public string Title => Document.Title;
    public string KindLabel => Document.KindLabel;
    public DocumentKind Kind => Document.Kind;
    public string WhenText { get; } = document.WhenText(nowLocal);
    /// <summary>When the row was built (the relative day of <see cref="WhenText"/> is recomputed on another day).</summary>
    internal DateTime Built { get; } = nowLocal;
    public bool Exists { get; } = document.Exists;
    public string ToolTip => Exists ? Document.Path : "This document no longer exists or cannot be accessed:\n" + Document.Path;
    public string AutomationName => $"{Title}, {KindLabel}, {WhenText}{(Exists ? "" : ", missing")}";
    /// <summary>UI Automation names an items-control entry by its item's text; without this a screen reader announces the type name.</summary>
    public override string ToString() => AutomationName;
}

/// <summary>
/// The Start window: the three editor cards, up to five recent documents of all editors, the quick actions (new documents and Open)
/// and the "Open the last project on startup" preference. Every action goes through the application shell, which opens the editors;
/// after an editor shows the requested document, the Start window closes (<see cref="CloseRequested"/>).
/// </summary>
public sealed class StartViewModel : ScriptObservable
{
    readonly AppShell shell;
    bool busy;

    public StartViewModel(AppShell shell)
    {
        this.shell = shell;
        OpenEditorCommand = new(kind => Launch(() => Task.FromResult(shell.ShowEditor(kind) is not null)), _ => !busy);
        NewDocumentCommand = new(kind => Launch(() => shell.NewDocumentAsync(kind, Owner)), _ => !busy);
        OpenCommand = new(() => Launch(() => shell.PickAndOpenAsync(Owner)), () => !busy);
        OpenRecentCommand = new(item => Launch(() => OpenRecentAsync(item)), item => !busy && item is { Exists: true });
        RemoveRecentCommand = new(item => shell.Recent.Remove(item.Path), item => item is not null);
        OpenDocumentationCommand = new(link =>
        {
            try { AppInfo.Open(link.Url); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            { shell.Dialogs.ShowError(Owner, "Documentation", $"The browser could not be started:\n{link.Url}\n\n{ex.Message}"); }
        }, link => link is not null);
        AboutCommand = new(() => shell.Dialogs.ShowAbout(Owner));
        CancelCommand = new(() => CloseRequested?.Invoke(), () => !busy);
        shell.Recent.Changed += Refresh;
        Refresh();
    }

    /// <summary>The window that owns dialogs started here (set by the Start window).</summary>
    public Window? Owner { get; set; }

    /// <summary>Raised after an action opened an editor; the Start window then closes.</summary>
    public event Action? CloseRequested;

    public ObservableCollection<RecentDocumentItem> RecentDocuments { get; } = [];
    public bool HasRecentDocuments => RecentDocuments.Count > 0;
    public IReadOnlyList<AppInfo.DocumentationLink> Documentation => AppInfo.Documentation;

    /// <summary>Reopen the most recent document instead of showing this window at startup (off by default).</summary>
    public bool OpenLastOnStartup
    {
        get => shell.Settings.Current.OpenLastOnStartup;
        set { if (value == OpenLastOnStartup) return; shell.Settings.Update(s => s with { OpenLastOnStartup = value }); Changed(); }
    }

    public bool IsBusy { get => busy; private set { if (Set(ref busy, value)) { OpenEditorCommand.Refresh(); NewDocumentCommand.Refresh(); OpenCommand.Refresh(); OpenRecentCommand.Refresh(); CancelCommand.Refresh(); } } }

    public RelayCommand<EditorKind> OpenEditorCommand { get; }
    public RelayCommand<EditorKind> NewDocumentCommand { get; }
    public RelayCommand OpenCommand { get; }
    public RelayCommand<RecentDocumentItem> OpenRecentCommand { get; }
    public RelayCommand<RecentDocumentItem> RemoveRecentCommand { get; }
    public RelayCommand<AppInfo.DocumentationLink> OpenDocumentationCommand { get; }
    public RelayCommand AboutCommand { get; }
    /// <summary>Cancel (and Escape): closes only the Start window; the application ends when no other window is open.</summary>
    public RelayCommand CancelCommand { get; }

    /// <summary>Rebuilds the recent list from the store (the five most recent documents of all editors).</summary>
    public void Refresh()
    {
        var now = DateTime.Now;
        var top = shell.Recent.Top(RecentDocumentsStore.StartListSize);
        // unchanged (same documents, same availability, same day): keep the rows, and with them the keyboard focus
        if (top.Count == RecentDocuments.Count && top.Zip(RecentDocuments).All(p => ReferenceEquals(p.First, p.Second.Document) && p.First.Exists == p.Second.Exists && p.Second.Built.Date == now.Date)) return;
        RecentDocuments.Clear();
        foreach (var document in top) RecentDocuments.Add(new RecentDocumentItem(document, now));
        Changed(nameof(HasRecentDocuments));
    }

    async Task<bool> OpenRecentAsync(RecentDocumentItem item)
    {
        if (!item.Exists) return false;
        return await shell.OpenDocumentAsync(item.Path);
    }

    /// <summary>The last action started from this window (tests wait for it).</summary>
    public Task Pending { get; private set; } = Task.CompletedTask;

    /// <summary>Runs one action at a time; a successful one closes the Start window.</summary>
    void Launch(Func<Task<bool>> action) { if (!busy) Pending = RunAsync(action); }

    async Task RunAsync(Func<Task<bool>> action)
    {
        IsBusy = true;
        bool opened;
        try { opened = await action(); }
        finally { IsBusy = false; }
        if (opened) CloseRequested?.Invoke();
        else Refresh();
    }

    /// <summary>Stops following the store (the window closed).</summary>
    public void Detach() => shell.Recent.Changed -= Refresh;
}
