using System.Globalization;
using System.Numerics;
using AmorRP.Contracts.Auth;
using AmorRP.Contracts.Inventory;
using AmorRP.Contracts.Roleplay;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;

namespace AmorRP.Plugin.Services.Game;

public sealed class SessionProximityReader(IObjectTable objects)
{
    public PlaySessionPresence? Read(PlaySessionView room, Character character)
    {
        if (objects.LocalPlayer is not IPlayerCharacter local
            || !string.Equals(local.Name.TextValue, character.DisplayName, StringComparison.OrdinalIgnoreCase)
            || local.HomeWorld.RowId.ToString(CultureInfo.InvariantCulture) != character.HomeWorldId) return null;

        var roster = room.Players.Where(player => !player.Invited && player.Id != character.Id)
            .ToLookup(player => (player.Name.ToUpperInvariant(), player.WorldId));
        var nearby = new List<PlaySessionDistance>();
        foreach (var actor in objects.OfType<IPlayerCharacter>())
        {
            if (actor.CurrentWorld.RowId != local.CurrentWorld.RowId || actor.EntityId == local.EntityId) continue;
            var key = (actor.Name.TextValue.ToUpperInvariant(), actor.HomeWorld.RowId.ToString(CultureInfo.InvariantCulture));
            var peer = roster[key].FirstOrDefault();
            if (peer == null) continue;
            var distance = Vector3.Distance(local.Position, actor.Position);
            if (float.IsFinite(distance) && distance <= StatusProximity.MaximumRadius)
                nearby.Add(new(peer.Id, distance));
        }
        return new(room.Id, nearby.DistinctBy(peer => peer.CharacterId).Take(PlaySessionPresence.MaximumParticipants).ToArray());
    }
}
