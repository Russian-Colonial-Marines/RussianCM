using System.Linq;
using Content.Shared._RMC14.Rules;
using Content.Shared.CMU14.Lobby;
using Content.Shared.CMU14.Round.Roles;
using Content.Shared.CMU14.util;
using Content.Shared.Roles;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;

namespace Content.Client.CMU14.Lobby;

public sealed partial class CMUOperationEui
{
    private string[] _units = [], _planets = [], _govShips = [], _opShips = [];

    private string UnitLabel(string id) =>
        _prototypes.TryIndex<PlatoonPrototype>(id, out var unit) && _localization.TryGetString(unit.Name, out var name)
            ? id + "  ·  " + name : id;

    private string PlanetName(string id)
    {
        if (_prototypes.TryIndex<EntityPrototype>(id, out var prototype) &&
            prototype.TryComp(out RMCPlanetMapPrototypeComponent? map, _factory) && !string.IsNullOrWhiteSpace(map.VoteName))
            return map.VoteName;
        return Readable(id);
    }

    private void SetupForces()
    {
        _units = _prototypes.EnumeratePrototypes<PlatoonPrototype>().Select(p => p.ID).Order().Prepend("").ToArray();
        _planets = _prototypes.EnumeratePrototypes<EntityPrototype>()
            .Where(p => !p.Abstract && p.TryComp(out RMCPlanetMapPrototypeComponent? _, _factory))
            .Select(p => p.ID).OrderBy(PlanetName).ToArray();
        for (var i = 0; i < _planets.Length; i++)
            _ui.Planet.AddItem(Short(PlanetName(_planets[i]), 44), i);
        _ui.Gov.AddItem(Loc.GetString("cmu-pve-no-side"), 0);
        _ui.Op.AddItem(Loc.GetString("cmu-pve-no-side"), 0);
        _ui.UnitFilter.AddItem(Loc.GetString("cmu-op-any-unit"), 0);
        _ui.UnitFilter.SelectId(0);
        for (var i = 1; i < _units.Length; i++)
        {
            var name = Short(UnitLabel(_units[i]), 32);
            _ui.Gov.AddItem(name, i);
            _ui.Op.AddItem(name, i);
            _ui.UnitFilter.AddItem(name, i);
        }
        foreach (var picker in new[] { _ui.UnitFilter, _ui.Unit, _ui.Gov, _ui.Op, _ui.GovShip, _ui.OpShip, _ui.Planet })
            picker.OnItemSelected += e => picker.SelectId(e.Id);
        _ui.UnitFilter.OnItemSelected += _ => ShowJobs();
        _ui.Unit.OnItemSelected += _ =>
        {
            _kit?.Close();
            UpdateJob();
            PreviewGear();
        };
        _ui.Gov.OnItemSelected += _ => _govShips = Ships(_ui.Gov, _ui.GovShip, "");
        _ui.Op.OnItemSelected += _ => _opShips = Ships(_ui.Op, _ui.OpShip, "");
        foreach (var picker in new[] { _ui.Gov, _ui.Op, _ui.GovShip, _ui.OpShip, _ui.Planet })
            picker.OnItemSelected += _ => ForceHint();
        _ui.SetForces.OnPressed += _ => SendMessage(new CMUOperationMessage(CMUOperationAction.SetForces)
        {
            Planet = Selected(_ui.Planet, _planets),
            Govfor = Selected(_ui.Gov, _units),
            Opfor = Selected(_ui.Op, _units),
            GovforShip = Selected(_ui.GovShip, _govShips),
            OpforShip = Selected(_ui.OpShip, _opShips),
        });
        _ui.AddUnit.OnPressed += _ =>
        {
            var platoon = Selected(_ui.UnitFilter, _units);
            if (platoon.Length == 0)
                return;
            var added = 0;
            foreach (var item in _ui.Jobs)
            {
                if (item.Metadata is not string id || _draft.Any(role => role.Job == id) || _draft.Count >= 96)
                    continue;
                _draft.Add(new CMUOperationRole(id, -1, "", 0, 0, "", "", CMUDeployment.Default, 0, 0, "", platoon));
                added++;
            }
            if (added > 0)
            {
                Edit(_draft[^added]);
                Render();
            }
            _ui.Feedback.SetMessage(Loc.GetString("cmu-op-unit-added", ("count", added)));
        };
    }

    private string[] Ships(OptionButton unit, OptionButton picker, string selected)
    {
        var id = Selected(unit, _units);
        picker.Disabled = id.Length == 0;
        var values = picker.Disabled ? new[] { "" } :
            _prototypes.Index<PlatoonPrototype>(id).PossibleShips
                .Concat(_prototypes.EnumeratePrototypes<PlatoonPrototype>().SelectMany(p => p.PossibleShips).Order())
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Prepend("-").Prepend("").Distinct().ToArray();
        picker.Clear();
        picker.AddItem(Loc.GetString(picker.Disabled ? "cmu-pve-no-ship" : "cmu-op-ship-auto"), 0);
        for (var i = 1; i < values.Length; i++)
            picker.AddItem(i == 1 ? Loc.GetString("cmu-pve-ground") :
                Short(ShipName(values[i]), 28), i);
        picker.SelectId(Math.Max(0, Array.IndexOf(values, selected)));
        return values;
    }

    private void ForceHint()
    {
        var changed = Selected(_ui.Planet, _planets) != _state.Planet ||
            Selected(_ui.Gov, _units) != _state.Govfor || Selected(_ui.Op, _units) != _state.Opfor ||
            Selected(_ui.GovShip, _govShips) != _state.GovforShip || Selected(_ui.OpShip, _opShips) != _state.OpforShip;
        _ui.ForceHint.Text = Loc.GetString(changed ? "cmu-op-forces-pending" : "cmu-op-forces-live");
        _ui.SetForces.Disabled = !_state.Lobby || !changed;
        UpdateDraftActions();
        _ui.Fleet.Visible = _state.Pve && _state.Lobby;
        _ui.Fleet.Disabled = changed || _state.Govfor.Length == 0 && _state.Opfor.Length == 0;
    }

    private void ShowForces()
    {
        _ui.ManualSetup.Visible = _ui.FilterRow.Visible = _state.Pve;
        _ui.LegacySetup.Visible = !_state.Pve;
        if (!_state.Pve)
            return;
        var gov = Array.IndexOf(_units, _state.Govfor);
        var op = Array.IndexOf(_units, _state.Opfor);
        _ui.Gov.SelectId(Math.Max(0, gov));
        _ui.Op.SelectId(Math.Max(0, op));
        _govShips = Ships(_ui.Gov, _ui.GovShip, _state.GovforShip);
        _opShips = Ships(_ui.Op, _ui.OpShip, _state.OpforShip);
        if (_planets.Length > 0)
            _ui.Planet.SelectId(Math.Max(0, Array.IndexOf(_planets, _state.Planet)));
        ForceHint();
    }

    private string DefaultUnit(JobPrototype job) =>
        _state.Pve ? CMUOperationUnits.SidePlatoon(job, _state.Govfor, _state.Opfor) : "";

    private void ShowUnit(string selected)
    {
        var job = _prototypes.Index<JobPrototype>(_job);
        _ui.UnitRow.Visible = _state.Pve && CMUOperationUnits.Military(job);
        _ui.Unit.Clear();
        _ui.Unit.AddItem(Loc.GetString("cmu-op-follow", ("unit", DefaultUnit(job))), 0);
        for (var i = 1; i < _units.Length; i++)
            _ui.Unit.AddItem(Short(UnitLabel(_units[i]), 38), i);
        _ui.Unit.SelectId(Math.Max(0, Array.IndexOf(_units, selected)));
    }

    private string TitleFor(string id, string unit)
    {
        if (!_prototypes.TryIndex<JobPrototype>(id, out var job))
            return "";
        var resolved = unit.Length > 0 ? unit : DefaultUnit(job);
        var variant = CMUOperationUnits.Variant(_prototypes, job, resolved);
        var title = variant == job ? _catalog[id] : $"{UnitJobName(variant)} · {job.RoundSide}";
        return resolved.Length == 0 ? title : $"{resolved}  /  {title}";
    }

    private string UnitJobName(JobPrototype job) =>
        _localization.TryGetString(job.Name, out var name) ? name : job.Name;
}
