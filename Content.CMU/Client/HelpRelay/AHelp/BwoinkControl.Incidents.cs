using System.Linq;
using System.Numerics;
using Content.Client.UserInterface.Controls;
using Content.Shared.Administration;
using Content.Shared.CMU14.HelpRelay.AHelp;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;

// ReSharper disable once CheckNamespace
namespace Content.Client.Administration.UI.Bwoink;

public sealed partial class BwoinkControl
{
    private CMUTicketKey? _cmuModalKey;

    private (DefaultWindow Window, BoxContainer Body) CMUDialog(CMUTicketInfo ticket, string title, float height)
    {
        _cmuStaffWindow?.Close();
        _cmuModalKey = ticket.Key;
        var window = _cmuStaffWindow = new DefaultWindow
        {
            Title = $"{title} · #{ticket.Id} {ticket.PlayerName}",
            MinSize = new Vector2(510, height),
        };
        window.OnClose += () =>
        {
            _cmuStaffWindow = null;
            _cmuModalKey = null;
        };
        var body = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 7,
            HorizontalExpand = true,
        };
        window.Contents.AddChild(new ScrollContainer { HScrollEnabled = false, Children = { body } });
        return (window, body);
    }

    private static RichTextLabel CMUText(string value)
    {
        var label = new RichTextLabel { HorizontalExpand = true };
        label.SetMessage(value);
        return label;
    }

    private void CMUShowContext()
    {
        if (CMUSelectedTicket is not { Context: { } c } ticket || !_adminManager.HasFlag(AdminFlags.Logs))
            return;

        var (window, body) = CMUDialog(ticket, Loc.GetString("cmu-ahelp-review"), 370);
        body.AddChild(CMUText(Loc.GetString("cmu-ahelp-review-time",
            ("round", c.Round), ("event", c.IncidentTime.ToString(@"hh\:mm\:ss")), ("sent", c.RoundTime.ToString(@"hh\:mm\:ss")))));
        body.AddChild(CMUText(Loc.GetString("cmu-ahelp-review-body", ("character", c.Character),
            ("job", c.Job), ("team", c.Faction), ("squad", c.Squad), ("state", c.Condition), ("place", c.Location))));
        body.AddChild(CMUText(Loc.GetString("cmu-ahelp-review-damage")));
        body.AddChild(CMUText(c.Damage.Length == 0 ? "—" : string.Join("\n", c.Damage)));
        var logs = new Button { Text = Loc.GetString("cmu-ahelp-incident-logs") };
        logs.OnPressed += _ =>
        {
            _cmuTickets?.OpenLogs(ticket.Key);
            window.Close();
        };
        body.AddChild(logs);
        window.OpenCentered();
    }

    private static LineEdit CMUCreateNote(string label) => new()
    {
        HorizontalExpand = true,
        PlaceHolder = Loc.GetString(label),
        IsValid = text => text.Length <= CMUTicketLimits.MaxCloseReasonLength && !text.Any(char.IsControl),
    };

    private void CMUOpenHandoff()
    {
        if (_cmuTickets == null || CMUSelectedTicket is not { Status: not CMUTicketStatus.Closed } ticket)
            return;

        var (window, body) = CMUDialog(ticket, Loc.GetString("cmu-ahelp-delegate"), 220);
        body.AddChild(CMUText(Loc.GetString("cmu-ahelp-delegate-hint")));
        var target = new OptionButton { Filterable = true };
        target.AddItem(Loc.GetString("cmu-ahelp-choose-staff"), -1);
        var names = _cmuTickets.Admins.Where(name => name != _cmuPlayerManager.LocalSession?.Name
            && name != ticket.ClaimedByName).ToArray();
        for (var i = 0; i < names.Length; i++)
            target.AddItem(names[i], i);
        if (ticket.ClaimedBy == _cmuPlayerManager.LocalUser && ticket.ClaimedBy != null)
            target.AddItem(Loc.GetString("cmu-ahelp-return-queue"), names.Length);
        body.AddChild(target);

        var note = CMUCreateNote("cmu-ahelp-delegate-note");
        var send = new Button { Text = Loc.GetString("cmu-ahelp-delegate"), Disabled = true };
        void Refresh() => send.Disabled = target.SelectedId < 0 || string.IsNullOrWhiteSpace(note.Text);
        note.OnTextChanged += _ => Refresh();
        target.OnItemSelected += args =>
        {
            target.SelectId(args.Id);
            Refresh();
        };
        send.OnPressed += _ =>
        {
            var name = target.SelectedId == names.Length ? "" : names[target.SelectedId];
            _cmuTickets?.Handoff(ticket.Key, name, note.Text.Trim());
            window.Close();
        };
        body.AddChild(note);
        body.AddChild(send);
        window.OpenCentered();
    }

    private CMUTicketInfo[] CMUIncidentMembers(CMUTicketInfo ticket)
        => ticket.IncidentId == null || _cmuTickets == null ? [ticket] :
            _cmuTickets.Tickets.Where(t => t.Status != CMUTicketStatus.Closed && t.IncidentId == ticket.IncidentId)
                .OrderBy(t => t.Id).ToArray();

    private static string CMUIncidentRow(CMUTicketInfo ticket)
    {
        var label = $"#{ticket.Id} {ticket.PlayerName}";
        if (ticket.Context is { } context)
            label += $" · {context.IncidentTime:hh\\:mm\\:ss}";
        if (ticket.IncidentId is { } incident)
            label += " · " + Loc.GetString("cmu-ahelp-group-title", ("id", incident));
        return label;
    }

    private void CMUOpenIncident()
    {
        if (_cmuTickets == null || CMUSelectedTicket is not { Status: not CMUTicketStatus.Closed } ticket)
            return;

        var members = CMUIncidentMembers(ticket);
        var (window, body) = CMUDialog(ticket, CMUIncident.Text!, ticket.IncidentId == null ? 260 : 420);
        body.AddChild(CMUText(Loc.GetString("cmu-ahelp-group-help")));
        foreach (var member in members)
        {
            var jump = new Button
            {
                Text = CMUIncidentRow(member),
                ToolTip = member.Context?.Location,
                Disabled = member.Id == ticket.Id,
            };
            jump.OnPressed += _ =>
            {
                window.Close();
                SelectChannel(member.Player);
            };
            body.AddChild(jump);
        }

        var candidates = _cmuTickets.Tickets.Where(other => other.Status != CMUTicketStatus.Closed
                && other.Id != ticket.Id && (ticket.IncidentId == null || other.IncidentId != ticket.IncidentId))
            .OrderBy(t => t.Id).ToArray();
        if (candidates.Length > 0)
        {
            var source = new OptionButton { Filterable = true };
            source.AddItem(Loc.GetString("cmu-ahelp-group-choose"), -1);
            for (var i = 0; i < candidates.Length; i++)
                source.AddItem(CMUIncidentRow(candidates[i]), i);
            var link = new ConfirmButton { Text = Loc.GetString("cmu-ahelp-group-link"), Disabled = true };
            var preview = CMUText("");
            source.OnItemSelected += args =>
            {
                source.SelectId(args.Id);
                link.Disabled = args.Id < 0;
                var others = args.Id < 0 ? [] : CMUIncidentMembers(candidates[args.Id]);
                preview.SetMessage(others.Length == 0 ? "" :
                    Loc.GetString("cmu-ahelp-group-add", ("names", string.Join(", ", others.Select(t => t.PlayerName)))));
            };
            link.OnPressed += _ =>
            {
                _cmuTickets?.Link(ticket.Key, candidates[source.SelectedId].Key);
                window.Close();
            };
            body.AddChild(source);
            body.AddChild(preview);
            body.AddChild(link);
        }
        else
            body.AddChild(CMUText(Loc.GetString("cmu-ahelp-group-empty")));

        if (ticket.IncidentId != null)
        {
            var note = CMUCreateNote("cmu-ahelp-group-note");
            var add = new Button { Text = Loc.GetString("cmu-ahelp-group-save"), Disabled = true };
            note.OnTextChanged += _ => add.Disabled = string.IsNullOrWhiteSpace(note.Text);
            add.OnPressed += _ =>
            {
                _cmuTickets?.AddNote(ticket.Key, note.Text.Trim());
                window.Close();
            };
            body.AddChild(new BoxContainer { Children = { note, add } });

            var detach = new Button { Text = Loc.GetString("cmu-ahelp-group-unlink", ("id", ticket.Id)) };
            detach.OnPressed += _ =>
            {
                _cmuTickets?.Unlink(ticket.Key);
                window.Close();
            };
            body.AddChild(detach);
            if (members.Length > 1)
            {
                var resolve = new Button { Text = Loc.GetString("cmu-ahelp-group-decide") };
                resolve.OnPressed += _ =>
                {
                    window.Close();
                    CMUOpenCloseWindow(true);
                };
                body.AddChild(resolve);
            }
        }
        window.OpenCentered();
    }
}
