using PlayMap.App.Link;
using PlayMap.App.State;
using PlayMap.Core.Model;

namespace PlayMap.App.ViewModels.Export;

/// <summary>Outputs ▸ Export to a file, and Outputs ▸ Backup files, with the entries of an output's and a playlist's right-click that open them on that
/// object.</summary>
public sealed class ExportModule : DeskModule
{
    private readonly DeskSession _session;
    private readonly DrawerHostViewModel _drawers;
    private readonly Dictionary<(string Kind, string Id), DeskAction> _entries = [];
    private readonly Dictionary<string, DeskAction> _backups = [];

    public ExportModule(DeskSession session, DrawerHostViewModel drawers)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(drawers);
        _session = session;
        _drawers = drawers;
        Panel = new ExportPanelViewModel(session, OpenBackup);
        Backup = new BackupPanelViewModel(session, Panel);
        drawers.Opened += _ => Shown();
        drawers.Outputs.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DrawerViewModel.Selected))
                Shown();
        };
    }

    public ExportPanelViewModel Panel { get; }

    public BackupPanelViewModel Backup { get; }

    private void OpenBackup(string list)
    {
        Backup.Choose(list);
        _drawers.Show("outputs", "backup");
    }

    private void Shown()
    {
        var shown = _drawers.Open == _drawers.Outputs ? _drawers.Outputs.Selected?.Content : null;
        Panel.IsShown = ReferenceEquals(shown, Panel);
        Backup.IsShown = ReferenceEquals(shown, Backup);
    }

    public override IEnumerable<DrawerTab> DrawerTabs() =>
        [new DrawerTab("outputs", "export", "Export to a file", Panel, 50), new DrawerTab("outputs", "backup", "Backup files", Backup, 51)];

    /// <summary>Each entry names the line its panel would send, so it hides and greys as that line's button does; a node without the part that
    /// makes files has none.</summary>
    public override IEnumerable<DeskAction> MenuExtras(IMenuTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var (kind, id) = (target.Kind, target.Id);
        if (kind is not ("output" or "playlist") || !Panel.Makes)
            return [];
        if (!_entries.TryGetValue((kind, id), out var entry))
        {
            _entries[(kind, id)] = entry = DeskAction.Run(_session, "export.open", "Export to a file…", _ =>
            {
                Panel.Choose(kind, id);
                _drawers.Show("outputs", "export");
                return Task.CompletedTask;
            }, () => Panel.LineFor(kind, id)).Look("media", separator: true);
        }
        if (kind != "playlist")
            return [entry];
        if (!_backups.TryGetValue(id, out var backup))
        {
            _backups[id] = backup = DeskAction.Run(_session, "export.backup", "Make backup files…", _ =>
            {
                OpenBackup(id);
                return Task.CompletedTask;
            }, () => BackupPanelViewModel.LineFor(id)).Look("media");
        }
        return [entry, backup];
    }

    public override void OnState(StateSnapshot state)
    {
        Panel.OnState(state);
        Backup.OnState(state);
    }

    public override void OnProject(Project project)
    {
        ArgumentNullException.ThrowIfNull(project);
        foreach (var gone in _entries.Keys.Where(k => k.Kind == "output" ? project.FindOutput(k.Id) is null : project.FindPlaylist(k.Id) is null).ToList())
            _entries.Remove(gone);
        foreach (var gone in _backups.Keys.Where(id => project.FindPlaylist(id) is null).ToList())
            _backups.Remove(gone);
        Panel.OnProject(project);
        Backup.OnProject(project);
    }

    public override void RefreshActions()
    {
        _entries.Values.RefreshAll();
        _backups.Values.RefreshAll();
        Panel.RefreshActions();
        Backup.RefreshActions();
    }
}
