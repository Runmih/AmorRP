using System.Globalization;
using System.Numerics;
using AmorRP.Contracts.Auth;
using AmorRP.Contracts.Inventory;
using AmorRP.Contracts.Roleplay;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;

namespace AmorRP.Plugin.Services.Game;

public sealed class SessionProximityReader(IObjectTable objects, IClientState clientState)
{
    public PlaySessionPresence? Read(PlaySessionView? room, bool worldEnabled, Character character)
    {
        if (room?.ProximityEnabled != true && !worldEnabled) return null;
        if (objects.LocalPlayer is not IPlayerCharacter local
            || !string.Equals(local.Name.TextValue, character.DisplayName, StringComparison.OrdinalIgnoreCase)
            || local.HomeWorld.RowId.ToString(CultureInfo.InvariantCulture) != character.HomeWorldId) return null;

        var nearby = new List<WorldNearbyCharacter>();
        foreach (var actor in objects.OfType<IPlayerCharacter>())
        {
            if (actor.CurrentWorld.RowId != local.CurrentWorld.RowId || actor.EntityId == local.EntityId) continue;
            var distance = Vector3.Distance(local.Position, actor.Position);
            if (float.IsFinite(distance) && distance <= StatusProximity.MaximumRadius)
                nearby.Add(new(actor.Name.TextValue, actor.HomeWorld.RowId.ToString(CultureInfo.InvariantCulture), distance));
        }
        var closest = nearby.OrderBy(entry => entry.Distance).DistinctBy(entry => (entry.Name, entry.HomeWorldId)).ToArray();
        var session = Array.Empty<PlaySessionDistance>();
        if (room?.ProximityEnabled == true)
        {
            var roster = room.Players.Where(player => !player.Invited && player.Id != character.Id)
                .ToLookup(player => (player.Name.ToUpperInvariant(), player.WorldId));
            session = closest.SelectMany(entry => roster[(entry.Name.ToUpperInvariant(), entry.HomeWorldId)]
                    .Select(player => new PlaySessionDistance(player.Id, entry.Distance)))
                .DistinctBy(entry => entry.CharacterId).Take(PlaySessionPresence.MaximumParticipants).ToArray();
        }
        var world = worldEnabled ? new WorldProximityReport(local.CurrentWorld.RowId, clientState.TerritoryType,
            closest.Take(PlaySessionPresence.MaximumParticipants).ToArray()) : null;
        return new(room?.Id, session, world);
    }
}
