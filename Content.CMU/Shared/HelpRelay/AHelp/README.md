# AHelp tickets

AHelp uses the game's bwoink channels, permissions and rate limits. Each player has one
current ticket per round. Ticket numbers, assignments, incident groups, staff totals and
in-game history reset when the round restarts.

## Players

Open **Admin Help** for staff assistance. **Mentor Help** and **Bug Report** are separate
choices. When reporting an earlier event, select how many minutes ago it happened. Staff
with log access can use that time to open the player's logs.

The header shows the ticket number and whether the report is queued, in progress, waiting
for your reply or closed. Ordinary replies leave the game window alone and show an unread
notice. An urgent staff message can open AHelp. Reconnecting restores the current status
and the public lines still in the channel history.

After closure, check the outcome and explanation. Select **Follow up** before sending
within five minutes to reopen the same ticket. If the time expires while writing a
follow-up, Enter keeps the draft. Select **New ticket** to send it as a new report.
A normal message opens a new ticket.
Reopening returns just that report to the queue, outside its previous incident.

## Staff

- Search by `#number`, account, UUID, character, job or conversation text. Filters include
  unassigned, mine, unread, closed and the two directions of waiting.
- **Waiting for staff** starts at the first unanswered player message. Taking a ticket,
  acknowledging it or adding a private note keeps that timestamp. A public reply clears
  it. Requesting details marks **Waiting for player** until the player responds or staff
  send another public reply.
- Acknowledging or replying claims an unassigned ticket. Replying to another admin's
  ticket leaves the owner in place. Hand off with a private note or return it to the queue.
  Leaving or losing `Adminhelp` releases claims. In-game admins retain AHelp access.
- The context card requires `Logs`. Character, location, condition and recent damage are
  captured at submission. The player's time estimate adjusts the log search only.
- Linking two tickets joins both sets of active reports. Each keeps its owner and private
  conversation. Incident notes go to staff in all active member channels. Detach an
  unrelated report before sending a shared decision.
- To close, choose one of seven outcomes and review the editable explanation (up to 500
  characters). Closing the incident sends that result separately to each listed player.
  Keep names and private evidence out of the shared text. A new reply or change of
  recipients invalidates the previous confirmation.

## State and delivery

The server checks `Adminhelp` and ticket revisions for staff actions. Its history keeps
200 lines per player across tickets. Admin snapshots include the latest ticket for each
player and up to 100 channel histories, prioritizing active tickets. Players receive a
separate view that excludes internal notes, incident membership and staff-only context.

Nexus uses the same live tickets and wait times. Linked players can access their own
conversation from Discord. With persistent user data and `RUCM_NEXUS_AHELP_ARCHIVE_DAYS`
set to 1–365, Nexus can also read past rounds. Personal archives require separately
recorded public text. Older entries without it stay hidden. The live queue still resets.

The existing `discord.ahelp_webhook` relay is configured independently of Nexus.
`cmu.ahelp_ticket_show_claimer` defaults to true. Claim and acknowledgement notices respect
`CCVars.AdminAhelpOverrideClientName` and hide stealthed admins' names.

## In-game examples

These screenshots use local test accounts. The [staff queue](../../../../Docs/rucm/ahelp/queue.png)
shows a request for details. The [incident](../../../../Docs/rucm/ahelp/incident.png) links two
reports. The [second player's conversation](../../../../Docs/rucm/ahelp/follow-up.png)
shows the shared decision and a follow-up on that player's own ticket.

## Manual checks

Use two players and two staff accounts on a test server. Give only one staff account `Logs`.

1. Report an event three minutes ago. Check the log time and verify the other staff
   account cannot see the context. Acknowledge, request details, reply as the player and
   check both waiting filters. Compare silent, ordinary and urgent messages.
2. Hand off with a note. Disconnect the player, reply, then reconnect. Verify the reply
   is restored without the note. Disconnect the assignee and check the unassigned queue.
3. Link both reports, post an incident note and open a shared close form. Have another
   admin detach one report. Verify the old form cannot close both. Relink, close and
   check each player sees only their own conversation and the shared explanation.
4. Follow up on one report and send a normal message on the other. Check the first
   retains its number and the second gets a new one. Restart the round. Verify the
   queue clears and, with archiving configured, each linked account sees only its own
   public history in Nexus.

Related tests live in `Content.IntegrationTests/_CMU14/Administration/` and
`Content.IntegrationTests/_RuMC14/Campaign/NexusAHelpIncidentsTest.cs`.
See [HelpRelay](../README.md) for the other delivery paths.
