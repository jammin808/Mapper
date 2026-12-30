using PlayMap.App.Link;
using PlayMap.App.State;
using PlayMap.Core.Model;

namespace PlayMap.App.ViewModels.Export;

/// <summary>Outputs ▸ Export to a file, and the entry of an output's and a playlist's right-click that opens it on that object.</summary>
public sealed class ExportModule : DeskModule
{
    private readonly DeskSession _session;
    private readonly DrawerHostViewModel _drawers;
    private readonly Dictionary<(string Kind, string Id), DeskAction> _entries = [];

    public ExportModule(DeskSession session, DrawerHostViewModel drawers)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(drawers);
        _session = session;
        _drawers = drawers;
        Panel = new ExportPanelViewModel(session);
        drawers.Opened += _ => Shown();
        drawers.Outputs.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DrawerViewModel.Selected))
                Shown();
        };
    }

    public ExportPanelViewModel Panel { get; }

    private void Shown() => Panel.IsShown = _drawers.Open == _drawers.Outputs && ReferenceEquals(_drawers.Outputs.Selected?.Content, Panel);

    public override IEnumerable<DrawerTab> DrawerTabs() => [new DrawerTab("outputs", "export", "Export to a file", Panel, 50)];

    /// <summary>The entry names the line the panel would send, so it hides and greys as that line's button does; a node without the part that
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
        return [entry];
    }

    public override void OnState(StateSnapshot state) => Panel.OnState(state);

    public override void OnProject(Project project)
    {
        ArgumentNullException.ThrowIfNull(project);
        foreach (var gone in _entries.Keys.Where(k => k.Kind == "output" ? project.FindOutput(k.Id) is null : project.FindPlaylist(k.Id) is null).ToList())
            _entries.Remove(gone);
        Panel.OnProject(project);
    }

    public override void RefreshActions()
    {
        _entries.Values.RefreshAll();
        Panel.RefreshActions();
    }
}
