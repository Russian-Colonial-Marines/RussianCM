using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._RuMC14.Kaban;
using Content.Server._RuMC14.Nexus;
using Content.Server.GameTicking.Presets;
using Content.Shared.Administration;
using Content.Shared.CCVar;
using Robust.Shared.Configuration;

namespace Content.Server.Administration;

public sealed partial class ServerApi
{
    internal sealed record PortalChange(string Name, string Value, string Version);
    internal sealed record PortalChanges(PortalChange[] Changes, bool Persist);

    private Dictionary<string, NexusPortalVariable> _portalCatalog = [];
    private readonly ConcurrentDictionary<string, long> _portalVersions = new();
    private readonly Dictionary<string, string> _portalStartup = new(StringComparer.Ordinal);
    private Dictionary<string, string> _portalSaved = [];
    private string? _portalFile;
    private string? _portalDigest;
    private string[] _portalModes = [];
    private volatile bool _portalMaintenance;

    internal void ConfigurePortalVariables(string? path)
    {
        if (_portalStartup.Count != 0)
            return;

        _portalModes = _prototypeManager.EnumeratePrototypes<GamePresetPrototype>()
            .Where(p => p.ShowInVote).Select(p => p.ID).Order().ToArray();
        _portalCatalog = NexusPortalVariable.Create(_config, _portalModes);
        // Snapshot all approved keys together. Applying even one override may trigger other CVar callbacks.
        foreach (var name in _portalCatalog.Keys)
            _portalStartup.Add(name, NexusPortalVariable.Format(_config.GetCVar(name)));

        if (string.IsNullOrEmpty(path))
            return;

        try
        {
            if (!Path.IsPathFullyQualified(path) || !path.EndsWith(".json", StringComparison.Ordinal)
                || !Directory.Exists(Path.GetDirectoryName(path)))
                throw new InvalidDataException();

            var bytes = NexusPortalOverrides.Read(path);
            if (bytes != null)
            {
                var values = JsonSerializer.Deserialize<Dictionary<string, string>>(bytes, PortalJson)
                    ?? throw new InvalidDataException();
                var parsed = new Dictionary<string, object>();
                foreach (var (name, value) in values)
                {
                    if (!_portalCatalog.TryGetValue(name, out var item) || item.Parse(value, _portalModes) is not {} actual)
                        throw new InvalidDataException();
                    parsed.Add(name, actual);
                }

                foreach (var (name, value) in parsed)
                    _config.SetCVar(name, value);
                _portalSaved = values;
            }

            _portalDigest = NexusPortalOverrides.Hash(bytes);
            _portalFile = path;
        }
        catch (Exception e)
        {
            _sawmill.Warning($"Portal override file disabled ({e.GetType().Name})");
        }
    }

    internal void PortalValueChanged(CVarChangeInfo change)
    {
        if (change.Name == CCVars.WhitelistEnabled.Name)
            _portalMaintenance = false;
        if (_portalCatalog.ContainsKey(change.Name))
            BumpPortalVersion(change.Name);
    }

    private void BumpPortalVersion(string name) =>
        _portalVersions.AddOrUpdate(name, 1, static (_, previous) => previous + 1);

    internal string PortalVersion(string name) =>
        _nexusInstance.ToString("N") + "-" + _portalVersions.GetValueOrDefault(name).ToString(CultureInfo.InvariantCulture);

    private object[] PortalVariableSnapshot() => _portalCatalog.Values.Select(v =>
    {
        var name = v.Definition.Name;
        return (object) new
        {
            name,
            label = v.Label,
            description = v.Description,
            group = v.Group,
            type = v.Type,
            value = NexusPortalVariable.Format(_config.GetCVar(name)),
            defaultValue = NexusPortalVariable.Format(v.Definition.DefaultValue),
            startupValue = _portalStartup[name],
            saved = _portalSaved.GetValueOrDefault(name),
            version = PortalVersion(name),
            min = v.Min,
            max = v.Max,
            options = v.Options,
            apply = v.Apply,
        };
    }).ToArray();

    private bool ParsePortalChanges(PortalChanges? batch, out Dictionary<string, object> values)
    {
        values = [];
        if (batch?.Changes is not { Length: > 0 and <= 64 })
            return false;

        foreach (var change in batch.Changes)
        {
            if (change?.Name == null || !_portalCatalog.TryGetValue(change.Name, out var definition)
                || definition.Parse(change.Value, _portalModes) is not {} value || !values.TryAdd(change.Name, value))
                return false;
        }

        return true;
    }

    private async Task<NexusPortalOverrides?> PreparePortalOverrides(PortalCommand request, CancellationToken cancel)
    {
        if (request.Action != "cvar.set" || _portalFile == null
            || request.Data.Deserialize<PortalChanges>(PortalJson) is not { Persist: true } batch
            || !ParsePortalChanges(batch, out var values))
            return null;

        var saved = new Dictionary<string, string>(_portalSaved);
        foreach (var (name, value) in values)
            saved[name] = NexusPortalVariable.Format(value);
        var prepared = new NexusPortalOverrides(_portalFile, _portalDigest, saved);
        try
        {
            await prepared.Prepare(cancel);
            return prepared;
        }
        catch
        {
            prepared.Dispose();
            throw;
        }
    }

    internal PortalResponse ApplyPortalVariables(AdminData actor, PortalChanges? batch, NexusPortalOverrides? prepared)
    {
        if (!ParsePortalChanges(batch, out var values))
            return new(HttpStatusCode.BadRequest);

        foreach (var change in batch!.Changes)
        {
            if (change.Version != PortalVersion(change.Name))
                return new(HttpStatusCode.Conflict);

            if (change.Name == CCVars.GamemodeLockPreset.Name || change.Name == CCVars.GamemodeLockRounds.Name)
            {
                if (!actor.HasFlag(AdminFlags.Admin | AdminFlags.Round))
                    return new(HttpStatusCode.Forbidden);

                // LockPresets would replace a paid selection and restart voting. A config batch must not do that.
                if (_entityManager.System<KabanSystem>().HasPendingForcing)
                    return new(HttpStatusCode.Conflict);
            }
        }

        if (batch.Persist)
        {
            if (prepared == null || !prepared.Commit())
                return new(HttpStatusCode.Conflict);

            _portalSaved = prepared.Values;
            _portalDigest = prepared.Digest;
        }

        var versions = new Dictionary<string, string>();
        foreach (var (name, value) in values)
        {
            _config.SetCVar(name, value);
            // Equal-value portal writes also take ownership away from older temporary settings.
            BumpPortalVersion(name);
            versions.Add(name, PortalVersion(name));
        }
        return new(HttpStatusCode.OK, versions);
    }
}
