using Content.Server.Administration;
using Robust.Shared.Configuration;

namespace Content.Server._RuMC14.Nexus;

/// <summary>Register after prototypes and config presets have loaded, including when the Discord bot is disabled.</summary>
public sealed partial class NexusPortalSystem : EntitySystem
{
    [Dependency] private ServerApi _api = default!;
    [Dependency] private IConfigurationManager _config = default!;

    public override void Initialize()
    {
        base.Initialize();
        if (_api.RegisterPortal())
            _config.OnCVarValueChanged += _api.PortalValueChanged;
    }

    public override void Shutdown()
    {
        _config.OnCVarValueChanged -= _api.PortalValueChanged;
        base.Shutdown();
    }
}
